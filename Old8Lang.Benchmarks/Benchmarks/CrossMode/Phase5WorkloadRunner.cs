using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Old8Lang.AST.Expression;
using Old8Lang.Bytecode;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;
using Old8Lang.Modules.Official;

namespace Old8Lang.Benchmarks.Benchmarks.CrossMode;

/// <summary>
/// 阶段 5 专项测试执行器：
/// 1. 真实负载（JSON、对象密集聚合、字符串构建解析、集合变换）三端 + C# 对照；
/// 2. 并发扩展性（1/2/4/8 工作者 Strong/Weak Scaling，记录吞吐、逐次延迟分布、全进程分配与消息完整性）；
/// 3. 冷启动与预构建产物（CLI -f/-il/-vm、预编译 .o8b、持久化 IL .dll 编译摊销）；
/// 4. 长时稳定负载内存曲线（含预热窗口、托管存活量、工作集、GC 次数与积压检查）。
/// </summary>
public static class Phase5WorkloadRunner
{
    public static int Run(string[] args)
    {
        string mode = "all";
        string outputDir = Path.Combine(Directory.GetCurrentDirectory(), "changes", "2026-12-03-性能基线与热点优化", "artifacts");
        int soakMinutes = 30;
        int sampleIntervalSec = 60;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--realworld": mode = "realworld"; break;
                case "--concurrency": mode = "concurrency"; break;
                case "--startup": mode = "startup"; break;
                case "--soak": mode = "soak"; break;
                case "--out" when i + 1 < args.Length: outputDir = args[++i]; break;
                case "--minutes" when i + 1 < args.Length && int.TryParse(args[i + 1], out var m):
                    soakMinutes = m;
                    i++;
                    break;
                case "--interval-sec" when i + 1 < args.Length && int.TryParse(args[i + 1], out var s):
                    sampleIntervalSec = s;
                    i++;
                    break;
            }
        }

        Directory.CreateDirectory(outputDir);
        var hostBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(hostBuilder);
        var host = hostBuilder.Build();
        host.InstallAsDefault();
        Old8Lang.Compiler.Compiler.CurrentLogLevel = Old8Lang.Compiler.Compiler.LogLevel.Error;
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = false;

        bool success = true;
        switch (mode)
        {
            case "realworld":
                success = RunRealWorld(host, outputDir);
                break;
            case "concurrency":
                RunConcurrencyScaling(host, outputDir);
                break;
            case "startup":
                RunColdStartAndAmortization(host, outputDir);
                break;
            case "soak":
                RunLongMemorySoak(host, outputDir, soakMinutes, sampleIntervalSec);
                break;
            default:
                success = RunRealWorld(host, outputDir);
                RunConcurrencyScaling(host, outputDir);
                RunColdStartAndAmortization(host, outputDir);
                break;
        }

        return success ? 0 : 1;
    }

    private static bool RunRealWorld(Old8Host host, string outputDir)
    {
        Console.WriteLine("=== [阶段 5.1] 真实负载三端 + C# 对照 ===");

        var scenarios = new CrossModeScenario[]
        {
            new(
                Name: "RealWorld_JsonSerialize_1k",
                Category: "RealWorld",
                OperationsCount: 1_000,
                OperationUnit: "records",
                SourceCode: """
                    class OrderItem {
                        public id:int <- 0
                        public qty:int <- 0
                        public price:int <- 0
                        func init(oid:int, q:int, p:int) -> void {
                            this.id <- oid
                            this.qty <- q
                            this.price <- p
                        }
                    }

                    jsonResult:string <- ""
                    func runJson(n:int) -> int {
                        totalLen:int <- 0
                        i:int <- 0
                        while i < n {
                            item:OrderItem <- OrderItem(i, 3, 100)
                            s:string <- JsonSerialize(item)
                            jsonResult <- s
                            totalLen <- totalLen + s.Length()
                            i <- i + 1
                        }
                        return totalLen
                    }

                    result:int <- runJson(1000)
                    """,
                ResultVariable: "result",
                ExpectedResult: -1, // JSON 长度因后端格式不同；单独验证序列化内容。
                CSharpBaseline: static () =>
                {
                    int total = 0;
                    for (int i = 0; i < 1_000; i++)
                    {
                        var json = JsonSerializer.Serialize(new { id = i, qty = 3, price = 100 });
                        ValidateJson(json, i);
                        total += json.Length;
                    }
                    return total;
                }),

            new(
                Name: "RealWorld_ObjectAggregate_5k",
                Category: "RealWorld",
                OperationsCount: 5_000,
                OperationUnit: "orders",
                SourceCode: """
                    class Order {
                        public amount:int <- 0
                        public discount:int <- 0
                        func init(a:int, d:int) -> void {
                            this.amount <- a
                            this.discount <- d
                        }
                        public func net() -> int {
                            if this.amount > 50 {
                                return this.amount - this.discount
                            }
                            return this.amount
                        }
                    }

                    func runOrders(n:int) -> int {
                        orders:list <- {}
                        i:int <- 0
                        while i < n {
                            o:Order <- Order((i % 100) + 1, 5)
                            orders.Add(o)
                            i <- i + 1
                        }
                        total:int <- 0
                        j:int <- 0
                        while j < n {
                            cur:Order <- orders[j]
                            total <- total + cur.net()
                            j <- j + 1
                        }
                        return total
                    }

                    result:int <- runOrders(5000)
                    """,
                ResultVariable: "result",
                ExpectedResult: 240_000L,
                CSharpBaseline: static () =>
                {
                    var list = new List<CSharpOrder>(5_000);
                    for (int i = 0; i < 5_000; i++)
                    {
                        list.Add(new CSharpOrder((i % 100) + 1, 5));
                    }
                    int total = 0;
                    for (int j = 0; j < 5_000; j++)
                    {
                        total += list[j].Net();
                    }
                    return total;
                }),

            new(
                Name: "RealWorld_CollectionFilterSum_5k",
                Category: "RealWorld",
                OperationsCount: 5_000,
                OperationUnit: "elements",
                SourceCode: """
                    func runFilterSum(n:int) -> int {
                        src:list <- {}
                        i:int <- 0
                        while i < n {
                            src.Add(i)
                            i <- i + 1
                        }
                        filtered:list <- {}
                        j:int <- 0
                        while j < n {
                            v:int <- src[j]
                            if v % 3 == 0 {
                                filtered.Add(v * 2)
                            }
                            j <- j + 1
                        }
                        total:int <- 0
                        k:int <- 0
                        cnt:int <- filtered.Count()
                        while k < cnt {
                            total <- total + filtered[k]
                            k <- k + 1
                        }
                        return total
                    }

                    result:int <- runFilterSum(5000)
                    """,
                ResultVariable: "result",
                ExpectedResult: 8_331_666L,
                CSharpBaseline: static () =>
                {
                    var src = new List<int>(5_000);
                    for (int i = 0; i < 5_000; i++) src.Add(i);
                    var filtered = new List<int>();
                    for (int j = 0; j < 5_000; j++)
                    {
                        if (src[j] % 3 == 0) filtered.Add(src[j] * 2);
                    }
                    int total = 0;
                    for (int k = 0; k < filtered.Count; k++) total += filtered[k];
                    return total;
                }),

            new(
                Name: "RealWorld_StringFormatParse_2k",
                Category: "RealWorld",
                OperationsCount: 2_000,
                OperationUnit: "lines",
                SourceCode: """
                    func runStringWork(n:int) -> int {
                        totalLen:int <- 0
                        i:int <- 0
                        while i < n {
                            line:string <- "user_" + i.ToStr() + ":score=" + (i * 3).ToStr()
                            totalLen <- totalLen + line.Length()
                            i <- i + 1
                        }
                        return totalLen
                    }

                    result:int <- runStringWork(2000)
                    """,
                ResultVariable: "result",
                ExpectedResult: 38_518L,
                CSharpBaseline: static () =>
                {
                    int total = 0;
                    for (int i = 0; i < 2_000; i++)
                    {
                        string line = "user_" + i.ToString(CultureInfo.InvariantCulture) + ":score=" + (i * 3).ToString(CultureInfo.InvariantCulture);
                        total += line.Length;
                    }
                    return total;
                })
        };

        var sb = new StringBuilder();
        sb.AppendLine("# 阶段 5.1：真实负载三端与 C# 对照报告");
        sb.AppendLine();
        sb.AppendLine($"- 生成时间 (UTC): `{DateTime.UtcNow:O}`");
        sb.AppendLine("- 采样配置: Warmup=3, Iterations=5（交替轮次）");
        sb.AppendLine();
        sb.AppendLine("| Scenario | Backend | Median (ms) | Mean (ms) | StdDev (ms) | Median Alloc (B) | Result | Status |");
        sb.AppendLine("|---|---|---:|---:|---:|---:|---:|---|");

        bool success = true;
        foreach (var sc in scenarios)
        {
            Console.WriteLine($"  测量真实负载: {sc.Name}...");
            var ast = host.CreateInterpreter().Build(sc.SourceCode);
            var bc = host.CreateBytecodeCompiler().Compile(ast);

            LangInterpreter? ilInterp = null;
            Action? ilAction = null;
            string? ilErr = null;
            try
            {
                ilInterp = host.CreateInterpreter();
                var ilAst = ilInterp.Build(sc.SourceCode);
                ilAction = Old8Lang.Compiler.Compiler.Compile(ilAst, $"{sc.Name}.old8", ilInterp);
                ilAction();
            }
            catch (Exception ex)
            {
                ilErr = $"{ex.GetType().Name}: {ex.Message}";
                ilAction = null;
            }

            success &= MeasureRealWorldBackend(sb, sc, "CSharp", () => sc.CSharpBaseline());
            if (ilErr is null && ilAction is not null && ilInterp is not null)
            {
                success &= MeasureRealWorldBackend(sb, sc, "IL", () =>
                {
                    ilAction();
                    if (sc.Name == "RealWorld_JsonSerialize_1k") ValidateJson(JsonText(ilInterp.Manager.GetValue(new LangId("jsonResult"))), 999);
                    return CrossModeScenarioCatalog.ConvertToInt64(ilInterp.Manager.GetValue(new LangId(sc.ResultVariable)));
                });
            }
            else
            {
                success = false;
                sb.AppendLine($"| {sc.Name} | IL | - | - | - | - | - | UNSUPPORTED: {ilErr?.Replace("|", "/")} |");
            }

            success &= MeasureRealWorldBackend(sb, sc, "VM", () =>
            {
                var vm = host.CreateVirtualMachine(bc);
                vm.Execute();
                if (sc.Name == "RealWorld_JsonSerialize_1k") ValidateJson(vm.GetGlobalVariable("jsonResult")!.ToString()!, 999);
                return CrossModeScenarioCatalog.ConvertToInt64(vm.GetGlobalVariable(sc.ResultVariable));
            });

            success &= MeasureRealWorldBackend(sb, sc, "Interpreter", () =>
            {
                var interp = host.CreateInterpreter();
                ast.Run(interp.Manager);
                if (sc.Name == "RealWorld_JsonSerialize_1k") ValidateJson(JsonText(interp.Manager.GetValue(new LangId("jsonResult"))), 999);
                return CrossModeScenarioCatalog.ConvertToInt64(interp.Manager.GetValue(new LangId(sc.ResultVariable)));
            });
        }

        var path = Path.Combine(outputDir, $"phase5_realworld_{DateTime.Now:yyyyMMdd_HHmmss}.md");
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        Console.WriteLine($"真实负载报告: {path}");
        return success;
    }

    private static string JsonText(object? value) => value is LangValueType langValue
        ? (string?)langValue.GetValue() ?? string.Empty
        : (string?)value ?? string.Empty;

    private static void ValidateJson(string json, int expectedId)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.GetProperty("id").GetInt32() != expectedId ||
            root.GetProperty("qty").GetInt32() != 3 ||
            root.GetProperty("price").GetInt32() != 100)
            throw new InvalidOperationException("JSON 字段校验失败");
    }

    private static bool MeasureRealWorldBackend(StringBuilder sb, CrossModeScenario sc, string backend, Func<long> run)
    {
        try
        {
            long lastResult = 0;
            for (int w = 0; w < 3; w++) lastResult = run();

            if (sc.ExpectedResult >= 0 && lastResult != sc.ExpectedResult)
            {
                throw new InvalidOperationException($"期望 {sc.ExpectedResult}，实际 {lastResult}");
            }

            var times = new double[5];
            var allocs = new long[5];
            for (int i = 0; i < 5; i++)
            {
                var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                var sw = Stopwatch.StartNew();
                lastResult = run();
                sw.Stop();
                allocs[i] = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - allocBefore);
                times[i] = sw.Elapsed.TotalMilliseconds;
            }

            Array.Sort(times);
            Array.Sort(allocs);
            double mean = times.Average();
            double median = times[times.Length / 2];
            double stdDev = Math.Sqrt(times.Select(t => (t - mean) * (t - mean)).Sum() / (times.Length - 1));
            sb.AppendLine($"| {sc.Name} | {backend} | {median:F3} | {mean:F3} | {stdDev:F3} | {allocs[allocs.Length / 2]:N0} | {lastResult:N0} | OK |");
            return true;
        }
        catch (Exception ex)
        {
            sb.AppendLine($"| {sc.Name} | {backend} | - | - | - | - | - | FAIL: {ex.Message.Replace("|", "/")} |");
            return false;
        }
    }

    private static void RunConcurrencyScaling(Old8Host host, string outputDir)
    {
        Console.WriteLine("=== [阶段 5.2] 并发扩展性测试（1/2/4/8 Workers, Strong & Weak Scaling）===");

        var configs = new (string Mode, int Workers, int ItemsPerWorker)[]
        {
            // Strong Scaling: 固定总量 40,000 消息
            ("Strong_40k", 1, 40_000),
            ("Strong_40k", 2, 20_000),
            ("Strong_40k", 4, 10_000),
            ("Strong_40k", 8, 5_000),
            // Weak Scaling: 固定每工作者 10,000 消息
            ("Weak_10kPerWorker", 1, 10_000),
            ("Weak_10kPerWorker", 2, 10_000),
            ("Weak_10kPerWorker", 4, 10_000),
            ("Weak_10kPerWorker", 8, 10_000),
        };

        var sb = new StringBuilder();
        sb.AppendLine("# 阶段 5.2：VM 并发扩展性报告（Channel MPMC）");
        sb.AppendLine();
        sb.AppendLine($"- 生成时间 (UTC): `{DateTime.UtcNow:O}`");
        sb.AppendLine("- 分配统计口径：`GC.GetTotalAllocatedBytes(precise: true)`（覆盖全部生产者与消费者工作线程的全进程分配，非单线程计数）");
        sb.AppendLine("- 采样配置：每组预热 1 次 + 独立运行 7 轮，统计 P50/P95/P99 延迟（ms）、吞吐（msg/s）与消息完整性");
        sb.AppendLine();
        sb.AppendLine("| ScalingMode | Workers (P+C) | TotalMsgs | P50 (ms) | P95 (ms) | P99 (ms) | Throughput (msg/s) | Median Process Alloc (B) | B/msg | Integrity |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---|");

        foreach (var (mode, workers, itemsPerWorker) in configs)
        {
            long totalMsgs = (long)workers * itemsPerWorker;
            Console.WriteLine($"  测试并发: {mode} | {workers}P+{workers}C | {totalMsgs:N0} msgs...");
            var code = BuildChannelMpmcCode(workers, itemsPerWorker);
            var ast = host.CreateInterpreter().Build(code);
            var bc = host.CreateBytecodeCompiler().Compile(ast);

            // Warmup
            var warmVm = host.CreateVirtualMachine(bc);
            warmVm.Execute();
            long warmRes = CrossModeScenarioCatalog.ConvertToInt64(warmVm.GetGlobalVariable("result"));
            if (warmRes != totalMsgs)
            {
                throw new InvalidOperationException($"并发消息丢失: 期望 {totalMsgs}, 实际 {warmRes}");
            }

            const int rounds = 7;
            var latencies = new double[rounds];
            var totalAllocs = new long[rounds];

            for (int r = 0; r < rounds; r++)
            {
                var vm = host.CreateVirtualMachine(bc);
                long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
                var sw = Stopwatch.StartNew();
                vm.Execute();
                sw.Stop();
                long allocAfter = GC.GetTotalAllocatedBytes(precise: true);

                long res = CrossModeScenarioCatalog.ConvertToInt64(vm.GetGlobalVariable("result"));
                if (res != totalMsgs)
                {
                    throw new InvalidOperationException($"并发消息丢失: 期望 {totalMsgs}, 实际 {res}");
                }

                latencies[r] = sw.Elapsed.TotalMilliseconds;
                totalAllocs[r] = Math.Max(0, allocAfter - allocBefore);
            }

            Array.Sort(latencies);
            Array.Sort(totalAllocs);
            double p50 = Percentile(latencies, 0.50);
            double p95 = Percentile(latencies, 0.95);
            double p99 = Percentile(latencies, 0.99);
            long medAlloc = totalAllocs[rounds / 2];
            double throughput = totalMsgs / (p50 / 1000.0);

            sb.AppendLine($"| {mode} | {workers}P+{workers}C | {totalMsgs:N0} | {p50:F2} | {p95:F2} | {p99:F2} | {throughput:N0} | {medAlloc:N0} | {(double)medAlloc / totalMsgs:F1} | PASS ({totalMsgs}/{totalMsgs}) |");
        }

        var path = Path.Combine(outputDir, $"phase5_concurrency_{DateTime.Now:yyyyMMdd_HHmmss}.md");
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        Console.WriteLine($"并发扩展性报告: {path}");
    }

    private static void RunColdStartAndAmortization(Old8Host host, string outputDir)
    {
        Console.WriteLine("=== [阶段 5.3] 冷启动、预编译字节码(.o8b)与持久化 IL DLL 摊销测试 ===");

        var appDll = Path.Combine(Directory.GetCurrentDirectory(), "Old8Lang.App", "bin", "Release", "net10.0", "Old8Lang.App.dll");
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8_phase5_startup_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var scales = new (string Name, int N, long Expected)[]
            {
                ("Short_100", 100, 4_950L),
                ("Medium_5k", 5_000, 12_497_500L),
                ("Long_50k", 50_000, 1_249_975_000L)
            };

            var sb = new StringBuilder();
            sb.AppendLine("# 阶段 5.3：冷启动与预编译产物（.o8b / IL .dll）摊销报告");
            sb.AppendLine();
            sb.AppendLine($"- 生成时间 (UTC): `{DateTime.UtcNow:O}`");
            sb.AppendLine($"- 预构建 CLI 路径: `{appDll}`（直接 `dotnet Old8Lang.App.dll`，不含 `dotnet run` 构建开销）");
            sb.AppendLine("- 采样配置：每项独立测量 5 次取中位数");
            sb.AppendLine();
            sb.AppendLine("## 1. 独立子进程冷启动（CLI `-f` / `-il` / `-vm`）");
            sb.AppendLine();
            sb.AppendLine("| Scale | CLI `-f` (ms) | CLI `-il` (ms) | CLI `-vm` (ms) | Verified Output |");
            sb.AppendLine("|---|---:|---:|---:|---|");

            foreach (var (name, n, expected) in scales)
            {
                string scriptPath = Path.Combine(tempDir, $"{name}.old8");
                File.WriteAllText(scriptPath, BuildStartupScript(n, printResult: true));

                double fMs = MeasureCliProcessMedian(appDll, $"-f \"{scriptPath}\"", expected.ToString(CultureInfo.InvariantCulture));
                double ilMs = MeasureCliProcessMedian(appDll, $"-il \"{scriptPath}\"", expected.ToString(CultureInfo.InvariantCulture));
                double vmMs = MeasureCliProcessMedian(appDll, $"-vm \"{scriptPath}\"", expected.ToString(CultureInfo.InvariantCulture));

                sb.AppendLine($"| {name} | {fMs:F2} | {ilMs:F2} | {vmMs:F2} | OK ({expected}) |");
            }

            sb.AppendLine();
            sb.AppendLine("## 2. 进程内预编译产物加载与执行（`.o8b` 字节码 vs 持久化 IL `.dll`）");
            sb.AppendLine();
            sb.AppendLine("| Scale | `.o8b` Save (ms) | `.o8b` Load+Exec (ms) | `.o8b` Size (B) | IL `.dll` Compile (ms) | IL `.dll` Load+Exec (ms) | IL `.dll` HotExec (ms) | IL `.dll` Size (B) |");
            sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");

            foreach (var (name, n, expected) in scales)
            {
                string code = BuildStartupScript(n, printResult: false);
                var ast = host.CreateInterpreter().Build(code);

                // .o8b save + load + execute
                string o8bPath = Path.Combine(tempDir, $"{name}.o8b");
                var bc = host.CreateBytecodeCompiler().Compile(ast);
                var swSave = Stopwatch.StartNew();
                bc.SaveToFile(o8bPath);
                swSave.Stop();
                long o8bSize = new FileInfo(o8bPath).Length;

                var o8bLoadTimes = new double[5];
                for (int i = 0; i < 5; i++)
                {
                    var sw = Stopwatch.StartNew();
                    var loadedBc = BytecodeFile.LoadFromFile(o8bPath);
                    var vm = host.CreateVirtualMachine(loadedBc);
                    vm.Execute();
                    sw.Stop();
                    long actual = CrossModeScenarioCatalog.ConvertToInt64(vm.GetGlobalVariable("result"));
                    if (actual != expected) throw new InvalidOperationException($"o8b 校验失败: {actual} != {expected}");
                    o8bLoadTimes[i] = sw.Elapsed.TotalMilliseconds;
                }
                Array.Sort(o8bLoadTimes);

                // Persisted IL DLL compile + load + execute
                string dllPath = Path.Combine(tempDir, $"Old8Bench_{name}.dll");
                var swDllCompile = Stopwatch.StartNew();
                var dllInterp = host.CreateInterpreter();
                var dllAst = dllInterp.Build(code);
                var dllResult = PersistedIlCompiler.CompileToDll(
                    dllAst,
                    new DllCompilationOptions
                    {
                        OutputPath = dllPath,
                        AssemblyName = $"Old8Bench_{name}",
                        EntryClassName = "Old8Program",
                        CopyRuntimeDependencies = false
                    },
                    dllInterp,
                    $"{name}.old8");
                swDllCompile.Stop();
                if (!dllResult.Success)
                {
                    throw new InvalidOperationException($"持久化 DLL 编译失败: {dllResult.ErrorMessage}");
                }
                long dllSize = new FileInfo(dllPath).Length;

                var dllLoadExecTimes = new double[5];
                var dllHotExecTimes = new double[5];
                for (int i = 0; i < 5; i++)
                {
                    var sw = Stopwatch.StartNew();
                    var alc = new AssemblyLoadContext($"Old8BenchAlc_{name}_{i}", isCollectible: true);
                    try
                    {
                        var asm = alc.LoadFromAssemblyPath(dllPath);
                        var entryType = asm.GetType(dllResult.EntryTypeFullName)!;
                        var entryMethod = entryType.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)
                                          ?? entryType.GetMethod("Main", BindingFlags.Public | BindingFlags.Static)
                                          ?? asm.EntryPoint!;
                        Action invokeDelegate = entryMethod.GetParameters().Length == 0
                            ? (Action)entryMethod.CreateDelegate(typeof(Action))
                            : () => ((Action<string[]>)entryMethod.CreateDelegate(typeof(Action<string[]>)))(Array.Empty<string>());
                        invokeDelegate();
                        sw.Stop();
                        dllLoadExecTimes[i] = sw.Elapsed.TotalMilliseconds;

                        // Hot execute on already-loaded DLL delegate
                        invokeDelegate(); // warmup
                        var swHot = Stopwatch.StartNew();
                        invokeDelegate();
                        swHot.Stop();
                        dllHotExecTimes[i] = swHot.Elapsed.TotalMilliseconds;
                    }
                    finally
                    {
                        alc.Unload();
                    }
                }
                Array.Sort(dllLoadExecTimes);
                Array.Sort(dllHotExecTimes);

                sb.AppendLine($"| {name} | {swSave.Elapsed.TotalMilliseconds:F3} | {o8bLoadTimes[2]:F3} | {o8bSize:N0} | {swDllCompile.Elapsed.TotalMilliseconds:F2} | {dllLoadExecTimes[2]:F3} | {dllHotExecTimes[2]:F4} | {dllSize:N0} |");
            }

            var path = Path.Combine(outputDir, $"phase5_startup_{DateTime.Now:yyyyMMdd_HHmmss}.md");
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            Console.WriteLine($"冷启动与摊销报告: {path}");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }

    private static void RunLongMemorySoak(Old8Host host, string outputDir, int durationMinutes, int sampleIntervalSec)
    {
        Console.WriteLine($"=== [阶段 5.4] 长期稳定负载内存曲线测试（持续 {durationMinutes} 分钟，每 {sampleIntervalSec} 秒采样）===");

        const string soakScript = """
            class Item {
                public x:int <- 0
                public y:int <- 0
                func init(a:int, b:int) -> void {
                    this.x <- a
                    this.y <- b
                }
                public func calc(k:int) -> int {
                    this.x <- this.x + k
                    return this.x + this.y
                }
            }

            func runSoakUnit(n:int) -> int {
                sum:int <- 0
                i:int <- 0
                while i < n {
                    it:Item <- Item(i, 1)
                    sum <- sum + it.calc(2)
                    i <- i + 1
                }
                return sum
            }

            result:int <- runSoakUnit(200)
            """;

        var ast = host.CreateInterpreter().Build(soakScript);
        var bc = host.CreateBytecodeCompiler().Compile(ast);
        var mpmcCode = BuildChannelMpmcCode(2, 500);
        var mpmcBc = host.CreateBytecodeCompiler().Compile(host.CreateInterpreter().Build(mpmcCode));

        var ilInterp = host.CreateInterpreter();
        var ilAst = ilInterp.Build(soakScript);
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilAst, "soak.old8", ilInterp);

        // 预热
        host.CreateVirtualMachine(bc).Execute();
        host.CreateVirtualMachine(mpmcBc).Execute();
        ilAction();

        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var csvPath = Path.Combine(outputDir, $"phase5_soak_{durationMinutes}min_{timestamp}.csv");
        var mdPath = Path.Combine(outputDir, $"phase5_soak_{durationMinutes}min_{timestamp}.md");

        var csv = new StringBuilder();
        csv.AppendLine("ElapsedSec,Phase,VmIterations,IlIterations,MpmcBatches,ManagedHeapMB,ForcedLiveMB,WorkingSetMB,Gen0,Gen1,Gen2,TotalAllocMB");

        var md = new StringBuilder();
        md.AppendLine($"# 阶段 5.4：长期稳定负载内存曲线报告（{durationMinutes} 分钟）");
        md.AppendLine();
        md.AppendLine($"- 启动时间 (UTC): `{DateTime.UtcNow:O}`");
        md.AppendLine($"- 预热窗口：前 `{(durationMinutes >= 5 ? 120 : Math.Min(20, durationMinutes * 20))}` 秒标记为 `Warmup`，之后为 `Steady`");
        md.AppendLine("- 负载组合：每批次执行 20 次 VM 对象/方法脚本 + 20 次 IL 脚本 + 1 次 VM 2P2C 1,000 消息 Channel MPMC（全部校验结果）");
        md.AppendLine();
        md.AppendLine("| Elapsed (s) | Phase | VM Iters | IL Iters | MPMC Batches | Managed Heap (MB) | Forced Live (MB) | WorkingSet (MB) | Gen0/1/2 | TotalAlloc (MB) |");
        md.AppendLine("|---:|---|---:|---:|---:|---:|---:|---:|---|---:|");

        int warmupSeconds = durationMinutes >= 5 ? 120 : Math.Min(20, durationMinutes * 20);
        var totalSw = Stopwatch.StartNew();
        var sampleSw = Stopwatch.StartNew();
        long vmIters = 0, ilIters = 0, mpmcBatches = 0;
        long totalDurationSec = durationMinutes * 60L;
        int sampleCount = 0;

        // 初始采样（t=0）
        RecordSoakSample(0, "Warmup", vmIters, ilIters, mpmcBatches, forceFullGc: true, csv, md);

        while (totalSw.Elapsed.TotalSeconds < totalDurationSec)
        {
            for (int k = 0; k < 20; k++)
            {
                var vm = host.CreateVirtualMachine(bc);
                vm.Execute();
                long r = CrossModeScenarioCatalog.ConvertToInt64(vm.GetGlobalVariable("result"));
                if (r != 20_500L) throw new InvalidOperationException($"Soak VM 校验失败: {r}");
                vmIters++;

                ilAction();
                long ilR = CrossModeScenarioCatalog.ConvertToInt64(ilInterp.Manager.GetValue(new LangId("result")));
                if (ilR != 20_500L) throw new InvalidOperationException($"Soak IL 校验失败: {ilR}");
                ilIters++;
            }

            var mpmcVm = host.CreateVirtualMachine(mpmcBc);
            mpmcVm.Execute();
            long msgCount = CrossModeScenarioCatalog.ConvertToInt64(mpmcVm.GetGlobalVariable("result"));
            if (msgCount != 1_000L) throw new InvalidOperationException($"Soak MPMC 校验失败: {msgCount}");
            mpmcBatches++;

            if (sampleSw.Elapsed.TotalSeconds >= sampleIntervalSec)
            {
                sampleCount++;
                int elapsedSec = (int)Math.Round(totalSw.Elapsed.TotalSeconds);
                string phase = elapsedSec <= warmupSeconds ? "Warmup" : "Steady";
                bool doForcedGc = sampleCount % 5 == 0 || elapsedSec >= totalDurationSec - sampleIntervalSec;
                RecordSoakSample(elapsedSec, phase, vmIters, ilIters, mpmcBatches, doForcedGc, csv, md);
                File.WriteAllText(csvPath, csv.ToString(), Encoding.UTF8);
                File.WriteAllText(mdPath, md.ToString(), Encoding.UTF8);
                sampleSw.Restart();
            }
        }

        // 终态精确存活量采样
        RecordSoakSample((int)Math.Round(totalSw.Elapsed.TotalSeconds), "Final", vmIters, ilIters, mpmcBatches, forceFullGc: true, csv, md);
        File.WriteAllText(csvPath, csv.ToString(), Encoding.UTF8);
        File.WriteAllText(mdPath, md.ToString(), Encoding.UTF8);
        Console.WriteLine($"长时内存曲线报告: {mdPath}");
        Console.WriteLine($"长时内存 CSV 数据: {csvPath}");
    }

    private static void RecordSoakSample(
        int elapsedSec,
        string phase,
        long vmIters,
        long ilIters,
        long mpmcBatches,
        bool forceFullGc,
        StringBuilder csv,
        StringBuilder md)
    {
        double heapMb = GC.GetTotalMemory(forceFullCollection: false) / (1024.0 * 1024.0);
        double forcedLiveMb = forceFullGc
            ? GC.GetTotalMemory(forceFullCollection: true) / (1024.0 * 1024.0)
            : -1;
        using var proc = Process.GetCurrentProcess();
        proc.Refresh();
        double wsMb = proc.WorkingSet64 / (1024.0 * 1024.0);
        int g0 = GC.CollectionCount(0);
        int g1 = GC.CollectionCount(1);
        int g2 = GC.CollectionCount(2);
        double totalAllocMb = GC.GetTotalAllocatedBytes(precise: false) / (1024.0 * 1024.0);

        csv.AppendLine(FormattableString.Invariant(
            $"{elapsedSec},{phase},{vmIters},{ilIters},{mpmcBatches},{heapMb:F2},{(forcedLiveMb >= 0 ? forcedLiveMb.ToString("F2", CultureInfo.InvariantCulture) : "")},{wsMb:F2},{g0},{g1},{g2},{totalAllocMb:F1}"));
        md.AppendLine(
            $"| {elapsedSec} | {phase} | {vmIters:N0} | {ilIters:N0} | {mpmcBatches:N0} | {heapMb:F2} | {(forcedLiveMb >= 0 ? forcedLiveMb.ToString("F2", CultureInfo.InvariantCulture) : "-")} | {wsMb:F2} | {g0}/{g1}/{g2} | {totalAllocMb:F1} |");
        Console.WriteLine($"  [Soak t={elapsedSec}s {phase}] VM={vmIters:N0}, IL={ilIters:N0}, MPMC={mpmcBatches:N0}, Heap={heapMb:F2}MB, Live={(forcedLiveMb >= 0 ? $"{forcedLiveMb:F2}MB" : "-")}, WS={wsMb:F2}MB, GC={g0}/{g1}/{g2}");
    }

    private static double MeasureCliProcessMedian(string appDll, string args, string expectedStdout)
    {
        var samples = new double[5];
        for (int i = 0; i < 5; i++)
        {
            var sw = Stopwatch.StartNew();
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = $"\"{appDll}\" {args}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            })!;
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            sw.Stop();

            if (proc.ExitCode != 0 || !stdout.Contains(expectedStdout, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"CLI 执行失败 ({args}): exit={proc.ExitCode}, out='{stdout.Trim()}', err='{stderr.Trim()}'");
            }

            samples[i] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(samples);
        return samples[samples.Length / 2];
    }

    private static string BuildStartupScript(int n, bool printResult) => $$"""
        func sumLoop(n:int) -> int {
            sum:int <- 0
            i:int <- 0
            while i < n {
                sum <- sum + i
                i <- i + 1
            }
            return sum
        }

        result:int <- sumLoop({{n}})
        {{(printResult ? "PrintLine(result.ToStr())" : "")}}
        """;

    private static string BuildChannelMpmcCode(int workers, int itemsPerWorker)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ch <- ChannelCreateBounded(2048)");
        sb.AppendLine("producerDone <- AtomicIntCreate(0)");
        sb.AppendLine("consumed <- AtomicIntCreate(0)");
        sb.AppendLine("func producer(start:int, end:int) -> void {");
        sb.AppendLine("    for i <- start, i < end, i <- i + 1 {");
        sb.AppendLine("        ChannelSend(ch, i)");
        sb.AppendLine("    }");
        sb.AppendLine("    done <- AtomicIntIncrement(producerDone)");
        sb.AppendLine($"    if done == {workers} {{ ChannelClose(ch) }}");
        sb.AppendLine("}");
        sb.AppendLine("func consumer() -> void {");
        sb.AppendLine("    while true {");
        sb.AppendLine("        v <- null");
        sb.AppendLine("        try { v <- ChannelTryReceive(ch, 10) } catch { break }");
        sb.AppendLine("        if v != null { AtomicIntIncrement(consumed) }");
        sb.AppendLine($"        elif AtomicIntGet(producerDone) == {workers} {{ break }}");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        for (int i = 0; i < workers; i++)
            sb.AppendLine($"p{i} <- spawn(producer, {i * itemsPerWorker}, {(i + 1) * itemsPerWorker})");
        for (int i = 0; i < workers; i++)
            sb.AppendLine($"c{i} <- spawn(consumer)");
        for (int i = 0; i < workers; i++)
            sb.AppendLine($"p{i}.Start()");
        for (int i = 0; i < workers; i++)
            sb.AppendLine($"c{i}.Start()");
        for (int i = 0; i < workers; i++)
            sb.AppendLine($"p{i}.Join()");
        for (int i = 0; i < workers; i++)
            sb.AppendLine($"c{i}.Join()");
        sb.AppendLine("result <- AtomicIntGet(consumed)");
        sb.AppendLine("AtomicIntDispose(producerDone)");
        sb.AppendLine("AtomicIntDispose(consumed)");
        sb.AppendLine("ChannelDispose(ch)");
        return sb.ToString();
    }

    private static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0) return 0;
        double idx = p * (sorted.Length - 1);
        int lo = (int)Math.Floor(idx);
        int hi = (int)Math.Ceiling(idx);
        return lo == hi ? sorted[lo] : sorted[lo] + (sorted[hi] - sorted[lo]) * (idx - lo);
    }

    private sealed class CSharpOrder(int amount, int discount)
    {
        public int Net() => amount > 50 ? amount - discount : amount;
    }
}
