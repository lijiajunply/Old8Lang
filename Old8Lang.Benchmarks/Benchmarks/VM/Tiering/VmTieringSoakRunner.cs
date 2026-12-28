using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Old8Lang.Bytecode;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Benchmarks.Benchmarks.VM.Tiering;

/// <summary>
/// M5 长时验证：反复创建、预热并丢弃虚拟机，周期记录分配、自然堆、强制 GC 存活量、虚拟机与宿主的回收情况。
/// fixed 复用同一份字节码，rotating 每轮重新反序列化。
/// </summary>
/// <remarks>
/// 宿主：每个采样段用新宿主承载全部虚拟机，段末由另一个新宿主编译并执行一轮，随后强制 GC。
/// 这一轮用来顶掉只保留最近一次的单槽引用：共享字节码上的指令缓存，以及类型检查器按线程保存的变量管理器
/// （解析后一直指向该宿主的目录，直到同一线程再次解析）。
/// 除最后创建的顶替宿主仍可被它们保留外，此前所有宿主都必须已回收。
/// 逐次分配：区间是一次 <c>CallFunctionObject</c> 的进入到返回，只统计当前线程，包含虚拟机入口包装、
/// 被调函数内部的全部嵌套调用和返回值装箱；不包含每个虚拟机只创建一次的实参数组与实参装箱、结果校验和快照。
/// 区间内的分配不区分来源，也不扣除任何一项。每次调用的字节数按它在虚拟机内的序号无损计数，
/// 是否相对 Eager 新增由 gates.py 用同模式的 Eager 长测逐序号判定，本程序的退出码不含该结论。
/// </remarks>
internal static class VmTieringSoakRunner
{
    private const int SampleCount = 60;
    private const int CallsPerVm = 40;

    /// <summary>每个虚拟机前多少次调用算预热；其余为热调用，期间不得再有编译。预热调用同样记录，但不参与新增分配判定。</summary>
    private const int WarmCallsPerVm = 20;

    private sealed record Sample(
        double Seconds, long Iterations, long AllocatedBytes, long NaturalHeapBytes, long SurvivingBytes,
        long WorkingSetBytes, int AliveVms, int MaxTrackedFunctions, int HostsCreated, HostSurvivors Hosts);

    private readonly record struct HostSurvivors(int Checked, int Hosts, int Catalogs, int DslDirectories)
    {
        public bool Any => Hosts + Catalogs + DslDirectories > 0;
    }

    /// <summary>
    /// 只用弱引用登记宿主。虚拟机持有的是模块目录与 DSL 目录而非宿主对象本身，因此三者分别跟踪。
    /// </summary>
    private sealed class HostLedger
    {
        private readonly List<(WeakReference Host, WeakReference Catalog, WeakReference Dsl)> _entries = [];

        public int Created => _entries.Count;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public Old8Host Create()
        {
            var builder = new Old8HostBuilder();
            OfficialModules.RegisterAll(builder);
            var host = builder.Build();
            _entries.Add((new WeakReference(host), new WeakReference(host.StandardLibraries), new WeakReference(host.DslPlugins)));
            return host;
        }

        /// <summary>统计除最后一个以外仍存活的宿主；只能在强制 GC 之后调用。</summary>
        public HostSurvivors CountSurvivors()
        {
            var settled = _entries[..^1];
            return new HostSurvivors(
                settled.Count,
                settled.Count(static entry => entry.Host.IsAlive),
                settled.Count(static entry => entry.Catalog.IsAlive),
                settled.Count(static entry => entry.Dsl.IsAlive));
        }
    }

    /// <summary>单个采样段内一个负载的调用证据。</summary>
    private sealed class ScenarioTally
    {
        /// <summary>下标为虚拟机内的调用序号（从 0 起），值为单次分配字节数到出现次数的映射，不丢弃任何一次调用。</summary>
        public SortedDictionary<long, long>[] Calls { get; } =
            [.. Enumerable.Range(0, CallsPerVm).Select(static _ => new SortedDictionary<long, long>())];

        public string Mode { get; set; } = "";

        public string PolicyMarker { get; set; } = "";

        public int Vms { get; set; }

        public long HotCompiles { get; set; }

        public long HotDelegates { get; set; }
    }

    public static int Run(string mode, string policy, int seconds, string output)
    {
        if (mode is not ("fixed" or "rotating"))
        {
            throw new ArgumentException($"未知长时模式 '{mode}'。", nameof(mode));
        }

        VmTieringScenario[] scenarios =
        [
            .. VmTieringScenarioCatalog.All.Where(static scenario =>
                scenario.Name is "SmallCalls_10" or "ArithmeticLoop_10" or "ExceptionDense_1k" or "ReceiverPhases_9k")
        ];
        var hosts = new HostLedger();
        var images = CompileInitialImages(hosts, scenarios);
        string[] specs = [.. scenarios.Zip(images, DescribeSpec)];
        BytecodeFile[] shared = [.. images.Select(VmTieringMeasurement.Deserialize)];
        var expectedMarker = VmTieringPolicies.ExpectedPolicyMarker(policy);

        // 逐点落盘：中断或超时后仍能看到已完成的采样点，判定工具据此识别时长不足。
        Directory.CreateDirectory(output);
        var prefix = Path.Combine(output, $"soak-{policy}-{mode}");
        using var csv = new StreamWriter($"{prefix}.csv", append: false, new UTF8Encoding(false));
        csv.AutoFlush = true;
        csv.WriteLine(
            "seconds,iterations,allocated,natural_heap,surviving,working_set,alive_vms,max_tracked," +
            "hosts_created,hosts_checked,alive_hosts,alive_catalogs,alive_dsl");
        using var segments = new StreamWriter($"{prefix}-segments.csv", append: false, new UTF8Encoding(false));
        segments.AutoFlush = true;
        segments.WriteLine("sample,scenario,spec,jit_mode,vms,hot_compiles,hot_delegates");
        using var calls = new StreamWriter($"{prefix}-calls.csv", append: false, new UTF8Encoding(false));
        calls.WriteLine("sample,scenario,call,bytes,count");

        var samples = new List<Sample>();
        var weakVms = new List<WeakReference>();
        var maxTracked = 0;
        long iterations = 0;
        long hotCompiles = 0;
        var clock = Stopwatch.StartNew();
        for (var index = 1; index <= SampleCount; index++)
        {
            var deadline = TimeSpan.FromSeconds((double)seconds * index / SampleCount);
            weakVms.Clear();
            ScenarioTally[] tallies = [.. scenarios.Select(static _ => new ScenarioTally())];
            RunPeriod();

            // 单槽缓存与线程静态状态允许保留最近一轮，再编译并执行一轮后统计更早的实例。
            DisplaceCaches(hosts, shared, scenarios, policy, expectedMarker, tallies);

            var natural = GC.GetTotalMemory(forceFullCollection: false);
            for (var pass = 0; pass < 3; pass++)
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
            }

            var sample = new Sample(
                clock.Elapsed.TotalSeconds, iterations, GC.GetTotalAllocatedBytes(), natural, GC.GetTotalMemory(true),
                Environment.WorkingSet, weakVms.Count(static vm => vm.IsAlive), maxTracked,
                hosts.Created, hosts.CountSurvivors());
            samples.Add(sample);
            csv.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{sample.Seconds:0.0},{sample.Iterations},{sample.AllocatedBytes},{sample.NaturalHeapBytes},{sample.SurvivingBytes},{sample.WorkingSetBytes},{sample.AliveVms},{sample.MaxTrackedFunctions},{sample.HostsCreated},{sample.Hosts.Checked},{sample.Hosts.Hosts},{sample.Hosts.Catalogs},{sample.Hosts.DslDirectories}"));
            for (var pick = 0; pick < scenarios.Length; pick++)
            {
                var tally = tallies[pick];
                segments.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{index},{scenarios[pick].Name},{specs[pick]},{tally.Mode},{tally.Vms},{tally.HotCompiles},{tally.HotDelegates}"));
                for (var call = 0; call < CallsPerVm; call++)
                {
                    foreach (var (bytes, count) in tally.Calls[call])
                    {
                        calls.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"{index},{scenarios[pick].Name},{call + 1},{bytes},{count}"));
                    }
                }

                hotCompiles += tally.HotCompiles;
            }

            calls.Flush();

            // 宿主只存在于本方法的栈帧，返回后不留强引用。
            [MethodImpl(MethodImplOptions.NoInlining)]
            void RunPeriod()
            {
                var host = hosts.Create();
                do
                {
                    var pick = (int)(iterations % scenarios.Length);
                    var file = mode == "fixed" ? shared[pick] : VmTieringMeasurement.Deserialize(images[pick]);
                    var (vm, tracked) = RunOnce(host, file, scenarios[pick], policy, expectedMarker, tallies[pick]);
                    maxTracked = Math.Max(maxTracked, tracked);
                    if (weakVms.Count < 256)
                    {
                        weakVms.Add(vm);
                    }

                    iterations++;
                } while (clock.Elapsed < deadline);
            }
        }

        csv.Dispose();
        segments.Dispose();
        calls.Dispose();
        WriteManifest(prefix, policy, mode, expectedMarker);

        // 前 10% 视为预热，其余样本对半比较强制 GC 后的存活量。
        double[] steady = [.. samples.Skip(SampleCount / 10).Select(static sample => (double)sample.SurvivingBytes)];
        var early = VmTieringStatistics.Median(steady[..(steady.Length / 2)]);
        var late = VmTieringStatistics.Median(steady[(steady.Length / 2)..]);
        var allowed = Math.Max(5 * 1024 * 1024, early * 0.1);
        var aliveVms = samples.Max(static sample => sample.AliveVms);
        var hostLeak = samples.Exists(static sample => sample.Hosts.Any);
        var passed = late - early <= allowed && aliveVms == 0 && !hostLeak && hotCompiles == 0;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"M5 {policy}/{mode}: {clock.Elapsed.TotalMinutes:0.0} min, VM {iterations}, 存活前半 {early / 1024:0} KiB, " +
            $"后半 {late / 1024:0} KiB, 差 {(late - early) / 1024:0} KiB, 滞留 VM {aliveVms}, 单 VM 最多跟踪函数 {maxTracked}, " +
            $"滞留宿主/模块目录/DSL 目录 {samples.Max(static sample => sample.Hosts.Hosts)}/{samples.Max(static sample => sample.Hosts.Catalogs)}/{samples.Max(static sample => sample.Hosts.DslDirectories)}, " +
            $"热窗口编译 {hotCompiles} => 生命周期{(passed ? "通过" : "失败")}；逐次新增分配须由 gates.py 对照 Eager 判定"));
        return passed ? 0 : 1;
    }

    /// <summary>负载与调用规格的摘要；两次长测的摘要相同，才是同一工作量、同一输入、同一测量边界。</summary>
    private static string DescribeSpec(VmTieringScenario scenario, byte[] image) => Hash(Encoding.UTF8.GetBytes(string.Join('\n',
        "CallFunctionObject 进入到返回/当前线程/复用实参数组",
        string.Create(CultureInfo.InvariantCulture, $"{CallsPerVm}/{WarmCallsPerVm}/{scenario.Argument}/{scenario.Expected}"),
        scenario.Name, scenario.Entry, Hash(image), scenario.Source)));

    /// <summary>
    /// 全部采样完成后才写清单：关联运行登记，记录实际加载目录的程序集、机器与运行时，以及证据文件摘要。
    /// 没有清单即视为未完成。
    /// </summary>
    private static void WriteManifest(string prefix, string policy, string mode, string policyMarker)
    {
        var registration = Path.Combine(Path.GetDirectoryName(prefix)!, "run.json");
        string? runId = null;
        if (File.Exists(registration))
        {
            using var run = JsonDocument.Parse(File.ReadAllText(registration));
            runId = run.RootElement.GetProperty("id").GetString();
        }

        string[] evidence = [$"{prefix}.csv", $"{prefix}-segments.csv", $"{prefix}-calls.csv"];
        File.WriteAllText($"{prefix}-manifest.json", JsonSerializer.Serialize(new
        {
            RunId = runId,
            Policy = policy,
            Mode = mode,
            PolicyMarker = policyMarker,
            Machine = MachineDigest(),
            Runtime = RuntimeInformation.FrameworkDescription,
            Assemblies = HashFiles(Directory.GetFiles(AppContext.BaseDirectory, "Old8Lang*.dll")),
            Files = HashFiles(evidence)
        }));
    }

    private static Dictionary<string, string> HashFiles(string[] paths) =>
        paths.ToDictionary(static path => Path.GetFileName(path), static path => Hash(File.ReadAllBytes(path)));

    private static string Hash(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>硬件标识只以摘要形式落盘；取不到时为空，由判定工具拒绝。</summary>
    private static string MachineDigest()
    {
        if (OperatingSystem.IsMacOS())
        {
            var id = new byte[16];
            long[] timeout = [5, 0];
            return GetHostUuid(id, timeout) == 0 ? Hash(id) : "";
        }

        return File.Exists("/etc/machine-id") ? Hash(File.ReadAllBytes("/etc/machine-id")) : "";
    }

    [DllImport("libc", EntryPoint = "gethostuuid")]
    private static extern int GetHostUuid(byte[] id, long[] timeout);

    /// <summary>宿主只在本方法的栈帧内创建；若由 <see cref="Run"/> 创建，其栈槽会让宿主存活到长测结束。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[][] CompileInitialImages(HostLedger hosts, VmTieringScenario[] scenarios) =>
        CompileImages(hosts.Create(), scenarios);

    private static byte[][] CompileImages(Old8Host host, VmTieringScenario[] scenarios) =>
    [
        .. scenarios.Select(scenario => VmTieringMeasurement.Serialize(
            host.CreateBytecodeCompiler().Compile(host.CreateInterpreter().Build(scenario.Source))))
    ];

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DisplaceCaches(
        HostLedger hosts, BytecodeFile[] shared, VmTieringScenario[] scenarios, string policy, string expectedMarker,
        ScenarioTally[] tallies)
    {
        var host = hosts.Create();
        CompileImages(host, scenarios);
        for (var pick = 0; pick < scenarios.Length; pick++)
        {
            RunOnce(host, shared[pick], scenarios[pick], policy, expectedMarker, tallies[pick]);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Vm, int Tracked) RunOnce(
        Old8Host host, BytecodeFile file, VmTieringScenario scenario, string policy, string expectedMarker,
        ScenarioTally tally)
    {
        var vm = VmTieringPolicies.Create(host, file, policy);
        vm.Execute();
        var entry = file.Functions.Single(function => function.Name == scenario.Entry);
        object?[] arguments = [scenario.Argument];
        RunCalls(0, WarmCallsPerVm);
        var before = vm.GetJitSnapshot();
        RunCalls(WarmCallsPerVm, CallsPerVm);
        var after = vm.GetJitSnapshot();
        var actualMarker = VmTieringPolicies.PolicyMarker(vm);
        if (actualMarker != expectedMarker)
        {
            throw new InvalidOperationException($"实际策略 {actualMarker} 与请求策略 {policy} 的标识 {expectedMarker} 不符。");
        }

        tally.Vms++;
        tally.Mode = actualMarker;
        tally.PolicyMarker = actualMarker;
        tally.HotCompiles += after.CompileAttempts - before.CompileAttempts;
        tally.HotDelegates += after.DelegateExecutions - before.DelegateExecutions;
        return (new WeakReference(vm), after.Functions.Count);

        void RunCalls(int first, int end)
        {
            for (var call = first; call < end; call++)
            {
                var start = GC.GetAllocatedBytesForCurrentThread();
                var value = vm.CallFunctionObject(entry, arguments);
                var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                var counts = tally.Calls[call];
                counts[bytes] = counts.GetValueOrDefault(bytes) + 1;
                VmTieringMeasurement.Verify(scenario, value);
            }
        }
    }
}
