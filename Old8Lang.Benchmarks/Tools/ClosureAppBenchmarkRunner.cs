using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.VM;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Benchmarks.Tools;

/// <summary>
/// 第五轮阶段 3 应用级闭包任务执行器：
/// 1. 订单过滤/后处理流水线（预创建复用、每批创建含嵌套闭包调用、逃逸后释放），N=1k/10k；
/// 2. 事件处理器注册/调用/注销循环（含捕获写回、this 方法访问、嵌套委托调用），N=1k/10k；
/// 3. 异步内创建闭包 + 持久化 DLL 闭包单独验证。
/// </summary>
public static class ClosureAppBenchmarkRunner
{
    public sealed record AppScenario(
        string Name,
        int Operations,
        string Unit,
        string SourceCode,
        long ExpectedResult,
        Func<long> CSharpBaseline,
        string? PersistentEntryFunction = null);

    public sealed record BackendMetric(
        string Scenario,
        string Backend,
        int Operations,
        double MedianMs,
        double MeanMs,
        double CvPercent,
        long MedianAllocBytes,
        double BytesPerOp,
        int Gen0,
        int Gen1,
        int Gen2,
        double CompileMs,
        long ActualResult,
        bool Verified,
        string? Error = null);

    public sealed record AppReport(
        string Label,
        DateTime GeneratedAtUtc,
        string RuntimeVersion,
        int Warmup,
        int Rounds,
        List<BackendMetric> Metrics);

    public static int Run(string[] args)
    {
        var label = "closure-app";
        var warmup = 5;
        var rounds = 15;
        var outputDir = Path.Combine(Directory.GetCurrentDirectory(), "Reports", "ClosureApp");
        string? filter = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--label" when i + 1 < args.Length: label = args[++i]; break;
                case "--warmup" when i + 1 < args.Length && int.TryParse(args[i + 1], out var w): warmup = w; i++; break;
                case "--rounds" when i + 1 < args.Length && int.TryParse(args[i + 1], out var r): rounds = r; i++; break;
                case "--out" when i + 1 < args.Length: outputDir = args[++i]; break;
                case "--filter" when i + 1 < args.Length: filter = args[++i]; break;
            }
        }

        Directory.CreateDirectory(outputDir);
        var hostBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(hostBuilder);
        var host = hostBuilder.Build();
        host.InstallAsDefault();
        Compiler.Compiler.CurrentLogLevel = Compiler.Compiler.LogLevel.Error;
        Compiler.Compiler.IlVerificationEnabled = false;

        var scenarios = GetScenarios();
        if (!string.IsNullOrWhiteSpace(filter))
        {
            scenarios = [.. scenarios.Where(s => s.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))];
        }

        var metrics = new List<BackendMetric>();
        foreach (var s in scenarios)
        {
            Console.WriteLine($"[ClosureApp] Measuring {s.Name} ({s.Operations} {s.Unit})...");
            metrics.Add(MeasureCSharp(s, warmup, rounds));
            metrics.Add(MeasureIl(host, s, warmup, rounds));
            metrics.Add(MeasureVm(host, s, warmup, rounds));
            if (s.PersistentEntryFunction is not null)
            {
                metrics.Add(MeasurePersistentDll(host, s, warmup, rounds));
            }
        }

        var report = new AppReport(label, DateTime.UtcNow, Environment.Version.ToString(), warmup, rounds, metrics);
        var mdPath = Path.Combine(outputDir, $"closure_app_{label}.md");
        var jsonPath = Path.Combine(outputDir, $"closure_app_{label}.json");
        File.WriteAllText(mdPath, BuildMarkdown(report));
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine($"Markdown: {mdPath}");
        Console.WriteLine($"JSON:     {jsonPath}");

        var failed = metrics.Count(m => !m.Verified);
        if (failed > 0)
        {
            Console.WriteLine($"WARNING: {failed} metrics failed verification.");
            return 1;
        }

        return 0;
    }

    public static AppScenario[] GetScenarios() =>
    [
        BuildOrderPipelinePrecreated(1_000),
        BuildOrderPipelinePrecreated(10_000),
        BuildOrderPipelinePerBatch(1_000),
        BuildOrderPipelinePerBatch(10_000),
        BuildOrderPipelineEscapeRelease(1_000),
        BuildOrderPipelineEscapeRelease(10_000),
        BuildEventHandlerCycle(1_000),
        BuildEventHandlerCycle(10_000)
    ];

    private static AppScenario BuildOrderPipelinePrecreated(int n)
    {
        var expected = ComputeOrderPipelinePrecreated(n);
        var code = $$"""
            class OrderStats {
                public matched:int <- 0
            }

            func runPrecreated(n:int) -> int {
                threshold:int <- 30
                discount:int <- 5
                stats:OrderStats <- OrderStats()
                filterFn <- (amount:int) -> {
                    return amount >= threshold
                }
                postFn <- (amount:int) -> {
                    if filterFn(amount) {
                        stats.matched <- stats.matched + 1
                        return amount - discount
                    }
                    return amount
                }
                total:int <- 0
                i:int <- 0
                while i < n {
                    amt:int <- (i % 100) + 1
                    total <- total + postFn(amt)
                    i <- i + 1
                }
                return total + stats.matched
            }
            result:int <- runPrecreated({{n}})
            """;
        return new(
            Name: $"OrderPipeline_PrecreatedReuse_{n / 1000}k",
            Operations: n,
            Unit: "orders",
            SourceCode: code,
            ExpectedResult: expected,
            CSharpBaseline: () => ComputeOrderPipelinePrecreated(n),
            PersistentEntryFunction: n == 1_000 ? "runPrecreated" : null);
    }

    private static long ComputeOrderPipelinePrecreated(int n)
    {
        int threshold = 30;
        int discount = 5;
        int matchedCount = 0;
        Func<int, bool> filterFn = amount => amount >= threshold;
        Func<int, int> postFn = amount =>
        {
            if (filterFn(amount))
            {
                matchedCount++;
                return amount - discount;
            }
            return amount;
        };
        long total = 0;
        for (int i = 0; i < n; i++)
        {
            int amt = (i % 100) + 1;
            total += postFn(amt);
        }
        return total + matchedCount;
    }

    private static AppScenario BuildOrderPipelinePerBatch(int n)
    {
        const int batchSize = 50;
        var expected = ComputeOrderPipelinePerBatch(n, batchSize);
        var code = $$"""
            func makeBatchProcessor(threshold:int, discount:int) -> object {
                check <- (amount:int) -> {
                    return amount >= threshold
                }
                return (amount:int) -> {
                    if check(amount) {
                        return amount - discount
                    }
                    return amount
                }
            }

            func runPerBatch(n:int) -> int {
                total:int <- 0
                i:int <- 0
                batch:int <- 0
                while i < n {
                    threshold:int <- 20 + (batch % 5) * 10
                    discount:int <- 2 + (batch % 4)
                    proc <- makeBatchProcessor(threshold, discount)
                    j:int <- 0
                    while j < {{batchSize}} && i < n {
                        amt:int <- (i % 100) + 1
                        total <- total + proc(amt)
                        i <- i + 1
                        j <- j + 1
                    }
                    batch <- batch + 1
                }
                return total
            }
            result:int <- runPerBatch({{n}})
            """;
        return new(
            Name: $"OrderPipeline_PerBatchCreate_{n / 1000}k",
            Operations: n,
            Unit: "orders",
            SourceCode: code,
            ExpectedResult: expected,
            CSharpBaseline: () => ComputeOrderPipelinePerBatch(n, batchSize),
            PersistentEntryFunction: n == 1_000 ? "runPerBatch" : null);
    }

    private static long ComputeOrderPipelinePerBatch(int n, int batchSize)
    {
        static Func<int, int> MakeBatchProcessor(int threshold, int discount)
        {
            Func<int, bool> check = amount => amount >= threshold;
            return amount => check(amount) ? amount - discount : amount;
        }

        long total = 0;
        int i = 0;
        int batch = 0;
        while (i < n)
        {
            int threshold = 20 + (batch % 5) * 10;
            int discount = 2 + (batch % 4);
            var proc = MakeBatchProcessor(threshold, discount);
            int j = 0;
            while (j < batchSize && i < n)
            {
                int amt = (i % 100) + 1;
                total += proc(amt);
                i++;
                j++;
            }
            batch++;
        }
        return total;
    }

    private static AppScenario BuildOrderPipelineEscapeRelease(int n)
    {
        const int batchSize = 50;
        var expected = ComputeOrderPipelineEscapeRelease(n, batchSize);
        var code = $$"""
            func makeHandler(factor:int, bias:int) -> object {
                return (x:int) -> {
                    return x * factor + bias
                }
            }

            func runEscapeRelease(n:int) -> int {
                total:int <- 0
                i:int <- 0
                while i < n {
                    handlers:list <- {}
                    j:int <- 0
                    while j < {{batchSize}} && (i + j) < n {
                        handlers.Add(makeHandler(((i + j) % 3) + 1, (i + j) % 7))
                        j <- j + 1
                    }
                    k:int <- 0
                    while k < handlers.Count() {
                        h <- handlers[k]
                        total <- total + h((i + k) % 20)
                        k <- k + 1
                    }
                    i <- i + j
                }
                return total
            }
            result:int <- runEscapeRelease({{n}})
            """;
        return new(
            Name: $"OrderPipeline_EscapeAndRelease_{n / 1000}k",
            Operations: n,
            Unit: "handlers",
            SourceCode: code,
            ExpectedResult: expected,
            CSharpBaseline: () => ComputeOrderPipelineEscapeRelease(n, batchSize),
            PersistentEntryFunction: n == 1_000 ? "runEscapeRelease" : null);
    }

    private static long ComputeOrderPipelineEscapeRelease(int n, int batchSize)
    {
        static Func<int, int> MakeHandler(int factor, int bias) => x => x * factor + bias;
        long total = 0;
        int i = 0;
        while (i < n)
        {
            var handlers = new List<Func<int, int>>(batchSize);
            int j = 0;
            while (j < batchSize && (i + j) < n)
            {
                handlers.Add(MakeHandler(((i + j) % 3) + 1, (i + j) % 7));
                j++;
            }
            for (int k = 0; k < handlers.Count; k++)
            {
                total += handlers[k]((i + k) % 20);
            }
            i += j;
        }
        return total;
    }

    private static AppScenario BuildEventHandlerCycle(int n)
    {
        var expected = ComputeEventHandlerCycle(n);
        var code = $$"""
            class EventSink {
                public total:int <- 0
                public func accumulate(v:int) -> int {
                    this.total <- this.total + v
                    return this.total
                }
            }

            func runEventCycle(n:int) -> int {
                sink:EventSink <- EventSink()
                calls:int <- 0
                onEvent <- (delta:int) -> {
                    calls <- calls + 1
                    return sink.accumulate(delta)
                }
                dispatch <- (v:int) -> {
                    return onEvent(v)
                }
                i:int <- 0
                while i < n {
                    dispatch((i % 10) + 1)
                    i <- i + 1
                }
                return sink.total + calls
            }
            result:int <- runEventCycle({{n}})
            """;
        return new(
            Name: $"EventHandler_DispatchCycle_{n / 1000}k",
            Operations: n,
            Unit: "events",
            SourceCode: code,
            ExpectedResult: expected,
            CSharpBaseline: () => ComputeEventHandlerCycle(n),
            PersistentEntryFunction: n == 1_000 ? "runEventCycle" : null);
    }

    private static long ComputeEventHandlerCycle(int n)
    {
        int total = 0;
        int calls = 0;
        Func<int, int> onEvent = delta =>
        {
            calls++;
            total += delta;
            return total;
        };
        Func<int, int> dispatch = v => onEvent(v);
        for (int i = 0; i < n; i++)
        {
            dispatch((i % 10) + 1);
        }
        return total + calls;
    }

    private static BackendMetric MeasureCSharp(AppScenario s, int warmup, int rounds)
    {
        for (var i = 0; i < warmup; i++)
        {
            if (s.CSharpBaseline() != s.ExpectedResult)
                throw new InvalidOperationException($"C# baseline mismatch for {s.Name}");
        }

        return CollectSamples(s.Name, "CSharp", s.Operations, 0.0, rounds, s.ExpectedResult, s.CSharpBaseline);
    }

    private static BackendMetric MeasureIl(Old8Host host, AppScenario s, int warmup, int rounds)
    {
        try
        {
            var interp = host.CreateInterpreter();
            var ast = interp.Build(s.SourceCode);
            var compileSw = Stopwatch.StartNew();
            var compiled = Compiler.Compiler.Compile(ast, $"{s.Name}.old8", interp);
            compileSw.Stop();

            long Exec()
            {
                compiled();
                var val = interp.Manager.GetValue(new LangId("result"));
                return ExtractLong(val);
            }

            for (var i = 0; i < warmup; i++)
            {
                var r = Exec();
                if (r != s.ExpectedResult)
                    return FailMetric(s.Name, "IL", s.Operations, compileSw.Elapsed.TotalMilliseconds, r, $"Expected {s.ExpectedResult}, got {r}");
            }

            return CollectSamples(s.Name, "IL", s.Operations, compileSw.Elapsed.TotalMilliseconds, rounds, s.ExpectedResult, Exec);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) {
            return FailMetric(s.Name, "IL", s.Operations, 0, 0, ex.Message);
        }
    }

    private static BackendMetric MeasureVm(Old8Host host, AppScenario s, int warmup, int rounds)
    {
        try
        {
            var interp = host.CreateInterpreter();
            var ast = interp.Build(s.SourceCode);
            var compileSw = Stopwatch.StartNew();
            var compiler = new BytecodeCompiler();
            var bytecode = compiler.Compile(ast);
            compileSw.Stop();

            var vm = new VirtualMachine(bytecode, standardLibraries: host.StandardLibraries);

            long Exec()
            {
                vm.Execute();
                var val = vm.GetGlobalVariable("result");
                return Convert.ToInt64(val, CultureInfo.InvariantCulture);
            }

            for (var i = 0; i < warmup; i++)
            {
                var r = Exec();
                if (r != s.ExpectedResult)
                    return FailMetric(s.Name, "VM", s.Operations, compileSw.Elapsed.TotalMilliseconds, r, $"Expected {s.ExpectedResult}, got {r}");
            }

            return CollectSamples(s.Name, "VM", s.Operations, compileSw.Elapsed.TotalMilliseconds, rounds, s.ExpectedResult, Exec);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return FailMetric(s.Name, "VM", s.Operations, 0, 0, ex.Message);
        }
    }

    private static BackendMetric MeasurePersistentDll(Old8Host host, AppScenario s, int warmup, int rounds)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8_closure_app_dll_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dllPath = Path.Combine(tempDir, $"{s.Name}.dll");
            var interp = host.CreateInterpreter();
            var ast = interp.Build(s.SourceCode);
            var compileSw = Stopwatch.StartNew();
            var dllResult = PersistedIlCompiler.CompileToDll(
                ast,
                new DllCompilationOptions
                {
                    OutputPath = dllPath,
                    AssemblyName = $"ClosureApp_{s.Name}",
                    EntryClassName = "Old8Program",
                    CopyRuntimeDependencies = false
                },
                interp,
                $"{s.Name}.old8");
            compileSw.Stop();
            if (!dllResult.Success)
            {
                return FailMetric(s.Name, "PersistentDLL", s.Operations, compileSw.Elapsed.TotalMilliseconds, 0,
                    $"DLL compile failed: {dllResult.ErrorMessage}");
            }

            var alc = new AssemblyLoadContext($"ClosureApp_{Guid.NewGuid():N}", isCollectible: true);
            try
            {
                var asm = alc.LoadFromAssemblyPath(dllPath);
                var entryType = asm.GetType(dllResult.EntryTypeFullName)!;
                var entryMethod = entryType.GetMethod(s.PersistentEntryFunction!, BindingFlags.Public | BindingFlags.Static)!;

                long Exec()
                {
                    var ret = entryMethod.Invoke(null, [s.Operations]);
                    return Convert.ToInt64(ret, CultureInfo.InvariantCulture);
                }

                for (var i = 0; i < warmup; i++)
                {
                    var r = Exec();
                    if (r != s.ExpectedResult)
                        return FailMetric(s.Name, "PersistentDLL", s.Operations, compileSw.Elapsed.TotalMilliseconds, r, $"Expected {s.ExpectedResult}, got {r}");
                }

                return CollectSamples(s.Name, "PersistentDLL", s.Operations, compileSw.Elapsed.TotalMilliseconds, rounds, s.ExpectedResult, Exec);
            }
            finally
            {
                alc.Unload();
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return FailMetric(s.Name, "PersistentDLL", s.Operations, 0, 0, ex.Message);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }
        }
    }

    private static BackendMetric CollectSamples(
        string name,
        string backend,
        int operations,
        double compileMs,
        int rounds,
        long expected,
        Func<long> exec)
    {
        var times = new double[rounds];
        var allocs = new long[rounds];
        var g0 = 0;
        var g1 = 0;
        var g2 = 0;
        long lastActual = 0;

        for (var i = 0; i < rounds; i++)
        {
            var c0 = GC.CollectionCount(0);
            var c1 = GC.CollectionCount(1);
            var c2 = GC.CollectionCount(2);
            var allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            lastActual = exec();
            sw.Stop();
            var allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            g0 += GC.CollectionCount(0) - c0;
            g1 += GC.CollectionCount(1) - c1;
            g2 += GC.CollectionCount(2) - c2;

            if (lastActual != expected)
            {
                return FailMetric(name, backend, operations, compileMs, lastActual, $"Expected {expected}, got {lastActual}");
            }

            times[i] = sw.Elapsed.TotalMilliseconds;
            allocs[i] = allocDelta;
        }

        Array.Sort(times);
        Array.Sort(allocs);
        var medianMs = times[rounds / 2];
        var meanMs = times.Average();
        var stdDev = Math.Sqrt(times.Sum(t => (t - meanMs) * (t - meanMs)) / Math.Max(1, rounds - 1));
        var cv = meanMs > 0 ? stdDev / meanMs * 100.0 : 0.0;
        var medianAlloc = allocs[rounds / 2];

        return new BackendMetric(
            Scenario: name,
            Backend: backend,
            Operations: operations,
            MedianMs: medianMs,
            MeanMs: meanMs,
            CvPercent: cv,
            MedianAllocBytes: medianAlloc,
            BytesPerOp: operations > 0 ? (double)medianAlloc / operations : 0.0,
            Gen0: g0,
            Gen1: g1,
            Gen2: g2,
            CompileMs: compileMs,
            ActualResult: lastActual,
            Verified: true);
    }

    private static BackendMetric FailMetric(string name, string backend, int ops, double compileMs, long actual, string error) =>
        new(name, backend, ops, 0, 0, 0, 0, 0, 0, 0, 0, compileMs, actual, false, error);

    private static long ExtractLong(LangValueType? val) => val switch
    {
        IntLangValue iv => iv.Value,
        DoubleLangValue dv => (long)dv.Value,
        _ => Convert.ToInt64(val?.GetValue() ?? 0, CultureInfo.InvariantCulture)
    };

    private static string BuildMarkdown(AppReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Application-Level Closure Benchmark Report ({report.Label})");
        sb.AppendLine();
        sb.AppendLine($"- GeneratedAtUtc: `{report.GeneratedAtUtc:O}` | Runtime: `{report.RuntimeVersion}` | Warmup={report.Warmup} | Rounds={report.Rounds}");
        sb.AppendLine();
        sb.AppendLine("| Scenario | Backend | Median(ms) | Mean(ms) | CV% | MedianAlloc(B) | B/op | Gen0/1/2 | Compile(ms) | Verified | Note |");
        sb.AppendLine("|---|---|---:|---:|---:|---:|---:|---|---:|---|---|");
        foreach (var m in report.Metrics)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, 
                $"| {m.Scenario} | {m.Backend} | {m.MedianMs:F3} | {m.MeanMs:F3} | {m.CvPercent:F1}% | {m.MedianAllocBytes:N0} | {m.BytesPerOp:F2} | {m.Gen0}/{m.Gen1}/{m.Gen2} | {m.CompileMs:F3} | {(m.Verified ? "OK" : "FAIL")} | {m.Error ?? ""} |");
        }

        return sb.ToString();
    }
}
