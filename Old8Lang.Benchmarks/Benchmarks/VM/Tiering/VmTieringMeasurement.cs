using System.Diagnostics;
using System.Runtime.InteropServices;
using Old8Lang.Benchmarks.Benchmarks.CrossMode;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Benchmarks.Benchmarks.VM.Tiering;

/// <summary>单个进程内一种策略、一个负载的原始样本（毫秒与字节）。</summary>
internal sealed record VmTieringSamples(
    string Scenario,
    bool Holdout,
    string Policy,
    int ProcessIndex,
    double[] M1FirstMs,
    long[] M1AllocatedBytes,
    double[] M2StableMs,
    long[] M2AllocatedBytes,
    double[] M2SequenceMs,
    double[] M3ExecuteMs,
    double[] M3ConstructAndExecuteMs,
    double CompileMs,
    string? Diagnostics,
    long Expected,
    long Result,
    int StableWarmupCalls,
    int StableBatch,
    VmTieringJitCounters[]? M1Jit,
    VmTieringJitCounters[]? M3Jit,
    VmTieringJitCounters[]? M3ConstructJit,
    VmTieringJitCounters? M2JitBefore,
    VmTieringJitCounters? M2JitAfter,
    string Runtime);

/// <summary>
/// 单个虚拟机累计的编译与委托执行次数，只在计时区间外读取。没有计数器的旧版程序整体为 null，不写 0。
/// </summary>
internal sealed record VmTieringJitCounters(string Mode, int Attempts, int Successes, long Delegates);

/// <summary>M1 首次、M2 同实例重入、M3 跨实例复用的进程内测量。</summary>
internal static class VmTieringMeasurement
{
    /// <summary>M2 晋级序列长度；覆盖默认入口阈值 32 前后各若干次。</summary>
    private const int SequenceLength = 40;

    /// <summary>短样本批量计时的目标下限，避免时钟分辨率主导结果。</summary>
    private const double MinimumBatchMs = 0.2;

    public static VmTieringSamples Measure(
        VmTieringScenario scenario, string policy, int processIndex, int warmup, int rounds, int fixedWarmupCalls = 0)
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        var host = builder.Build();
        var image = Serialize(host.CreateBytecodeCompiler().Compile(host.CreateInterpreter().Build(scenario.Source)));

        var first = new List<double>();
        var firstAllocated = new List<long>();
        var firstJit = new List<VmTieringJitCounters?>();
        for (var round = -warmup; round < rounds; round++)
        {
            var vm = VmTieringPolicies.Create(host, Deserialize(image), policy);
            var (elapsed, allocated) = Time(vm.Execute);
            Verify(scenario, vm.GetGlobalVariable("result"));
            if (round >= 0)
            {
                first.Add(elapsed);
                firstAllocated.Add(allocated);
                firstJit.Add(VmTieringPolicies.Counters(vm));
            }
        }

        var sequences = new List<double[]>();
        // 单次超过 2 ms 的负载减少重复，避免 40 次一组的序列主导总时长。
        var repeats = Math.Min(rounds, VmTieringStatistics.Median(first) > 2 ? 3 : 7);
        for (var round = 0; round < repeats; round++)
        {
            sequences.Add(MeasureSequence(scenario, host, image, policy));
        }

        var stable = MeasureStable(scenario, host, image, policy, warmup, rounds, fixedWarmupCalls);

        var shared = Deserialize(image);
        var execute = new List<double>();
        var construct = new List<double>();
        var executeJit = new List<VmTieringJitCounters?>();
        var constructJit = new List<VmTieringJitCounters?>();
        object? lastResult = null;
        for (var round = -warmup; round < rounds; round++)
        {
            var vm = VmTieringPolicies.Create(host, shared, policy);
            var (elapsed, _) = Time(vm.Execute);
            Verify(scenario, vm.GetGlobalVariable("result"));

            object? result = null;
            Old8Lang.Bytecode.VM.VirtualMachine? fresh = null;
            var (total, _) = Time(() =>
            {
                fresh = VmTieringPolicies.Create(host, shared, policy);
                fresh.Execute();
                result = fresh.GetGlobalVariable("result");
            });
            Verify(scenario, result);
            lastResult = result;
            if (round >= 0)
            {
                execute.Add(elapsed);
                construct.Add(total);
                executeJit.Add(VmTieringPolicies.Counters(vm));
                constructJit.Add(VmTieringPolicies.Counters(fresh!));
            }
        }

        return new VmTieringSamples(
            scenario.Name, scenario.Holdout, policy, processIndex,
            [.. first], [.. firstAllocated], stable.Ms, stable.Allocated, MedianByPosition(sequences),
            [.. execute], [.. construct], stable.CompileMs, stable.Diagnostics,
            scenario.Expected, CrossModeScenarioCatalog.ConvertToInt64(lastResult), stable.WarmupCalls, stable.Batch,
            Complete(firstJit), Complete(executeJit), Complete(constructJit), stable.JitBefore, stable.JitAfter,
            RuntimeInformation.FrameworkDescription);
    }

    /// <summary>稳定段样本；计数取自首个与末个计时轮次的外侧，用于证明稳定段内没有再次编译。</summary>
    private sealed record StableSamples(
        double[] Ms, long[] Allocated, double CompileMs, string? Diagnostics, int WarmupCalls, int Batch,
        VmTieringJitCounters? JitBefore, VmTieringJitCounters? JitAfter);

    private static VmTieringJitCounters[]? Complete(List<VmTieringJitCounters?> counters) =>
        counters.Exists(static item => item is null) ? null : [.. counters.OfType<VmTieringJitCounters>()];

    private static double[] MeasureSequence(
        VmTieringScenario scenario, Old8Host host, byte[] image, string policy)
    {
        // 只执行顶层声明之外的首次调用不可行（顶层即调用一次），因此序列第 1 项对应目标函数的第 2 次进入。
        var (invoke, _) = Prepare(scenario, host, image, policy);
        var samples = new double[SequenceLength];
        for (var call = 0; call < samples.Length; call++)
        {
            object? result = null;
            samples[call] = Time(() => result = invoke()).ElapsedMs;
            Verify(scenario, result);
        }

        return samples;
    }

    private static StableSamples MeasureStable(
        VmTieringScenario scenario, Old8Host host, byte[] image, string policy, int warmup, int rounds,
        int fixedWarmupCalls)
    {
        var (invoke, vm) = Prepare(scenario, host, image, policy);

        // 稳定段前至少执行 64 次；短负载继续预热到 1500 次，使各候选入口阈值与 CLR 自身分层都已越过。
        // 归因对照改用固定次数：按时限预热时，较快的版本会多跑几轮。
        var warmupCalls = 0;
        var warmupStarted = Stopwatch.GetTimestamp();
        while (fixedWarmupCalls > 0
                   ? warmupCalls < fixedWarmupCalls
                   : warmupCalls < 64 + warmup ||
                     (warmupCalls < 1_500 && Stopwatch.GetElapsedTime(warmupStarted).TotalMilliseconds < 200))
        {
            Verify(scenario, invoke());
            warmupCalls++;
        }

        var batch = 1;
        while (batch < 4_096 && TimeBatch(invoke, batch).ElapsedMs < MinimumBatchMs)
        {
            batch *= 2;
        }

        var before = VmTieringPolicies.Counters(vm);
        var samples = new double[rounds];
        var allocated = new long[rounds];
        for (var round = 0; round < rounds; round++)
        {
            var (elapsed, bytes) = TimeBatch(invoke, batch);
            samples[round] = elapsed / batch;
            allocated[round] = bytes / batch;
            Verify(scenario, invoke());
        }

        return new StableSamples(
            samples, allocated, VmTieringPolicies.CompileMilliseconds(vm), VmTieringPolicies.Describe(vm),
            warmupCalls, batch, before, VmTieringPolicies.Counters(vm));
    }

    private static (Func<object?> Invoke, Old8Lang.Bytecode.VM.VirtualMachine Vm) Prepare(
        VmTieringScenario scenario, Old8Host host, byte[] image, string policy)
    {
        var bytecode = Deserialize(image);
        var vm = VmTieringPolicies.Create(host, bytecode, policy);
        vm.Execute();
        Verify(scenario, vm.GetGlobalVariable("result"));
        FunctionMetadata entry = bytecode.Functions.Single(function => function.Name == scenario.Entry);
        object?[] arguments = [scenario.Argument];
        return (() => vm.CallFunctionObject(entry, arguments), vm);
    }

    private static (double ElapsedMs, long Allocated) TimeBatch(Func<object?> invoke, int batch) => Time(() =>
    {
        for (var i = 0; i < batch; i++)
        {
            invoke();
        }
    });

    private static (double ElapsedMs, long Allocated) Time(Action action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        action();
        var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return (elapsed, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static double[] MedianByPosition(List<double[]> sequences)
    {
        var result = new double[SequenceLength];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = VmTieringStatistics.Median([.. sequences.Select(sequence => sequence[i])]);
        }

        return result;
    }

    internal static byte[] Serialize(BytecodeFile file)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
        {
            file.WriteTo(writer);
        }

        return stream.ToArray();
    }

    internal static BytecodeFile Deserialize(byte[] image)
    {
        using var reader = new BinaryReader(new MemoryStream(image));
        return BytecodeFile.ReadFrom(reader);
    }

    internal static void Verify(VmTieringScenario scenario, object? value)
    {
        var actual = CrossModeScenarioCatalog.ConvertToInt64(value);
        if (actual != scenario.Expected)
        {
            throw new InvalidOperationException(
                $"负载 {scenario.Name} 结果错误：期望 {scenario.Expected}，实际 {actual}。");
        }
    }
}
