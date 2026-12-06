using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;

namespace Old8Lang.Benchmarks.Tools;

/// <summary>
/// 第五轮重复编译生命周期（Compile Churn）独立进程基准执行器。
/// 分开统计总分配、Full GC 后托管存活、工作集、动态程序集加载/存活、静态注册表计数与弱引用卸载率。
/// </summary>
public static class CompileChurnRunner
{
    private const string SameLambdaCode = """
        func makeAdder(n:int) -> function {
            return (x:int) -> {
                return x + n
            }
        }
        f <- makeAdder(40)
        result:int <- f(2)
        """;

    private const string NoLambdaCode = """
        func add(a:int, b:int) -> int {
            return a + b
        }
        result:int <- add(40, 2)
        """;

    public sealed record CheckpointSample(
        int Iteration,
        double CumulativeWorkMs,
        double AvgWorkMs,
        long TotalAllocatedBytes,
        long ManagedBytesAfterGc,
        long WorkingSetBytes,
        long PrivateMemoryBytes,
        long AssemblyLoadsDelta,
        int LiveCollectibleDynamicAssemblies,
        int StaticDelegatesCount,
        int StaticFunctionValuesCount,
        int StaticClosureTemplatesCount,
        int WeakAssembliesTracked,
        int WeakAssembliesAliveAfterGc,
        bool RetainedClosuresValid);

    public sealed record ChurnReport(
        string Group,
        string Label,
        DateTime GeneratedAtUtc,
        string RuntimeVersion,
        int WarmupIterations,
        int[] RequestedCheckpoints,
        int CompletedIterations,
        bool StoppedEarly,
        string? StopReason,
        long BaselineManagedBytesAfterGc,
        long BaselineWorkingSetBytes,
        long BaselineAssemblyLoads,
        bool FinalRetainedClosuresValid,
        List<CheckpointSample> Checkpoints);

    public static int Run(string[] args)
    {
        var group = "same-lambda";
        var label = "churn";
        var warmup = 50;
        var checkpoints = new[] { 100, 500, 1000, 5000 };
        var maxGrowthMb = 512;
        var maxMinutes = 10;
        var outputDir = Path.Combine(Directory.GetCurrentDirectory(), "Reports", "CompileChurn");

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--group" when i + 1 < args.Length:
                    group = args[++i];
                    break;
                case "--label" when i + 1 < args.Length:
                    label = args[++i];
                    break;
                case "--warmup" when i + 1 < args.Length && int.TryParse(args[i + 1], out var w):
                    warmup = w;
                    i++;
                    break;
                case "--checkpoints" when i + 1 < args.Length:
                    checkpoints = args[++i]
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(int.Parse)
                        .OrderBy(x => x)
                        .Distinct()
                        .ToArray();
                    break;
                case "--max-mb" when i + 1 < args.Length && int.TryParse(args[i + 1], out var mb):
                    maxGrowthMb = mb;
                    i++;
                    break;
                case "--max-minutes" when i + 1 < args.Length && int.TryParse(args[i + 1], out var min):
                    maxMinutes = min;
                    i++;
                    break;
                case "--out" when i + 1 < args.Length:
                    outputDir = args[++i];
                    break;
            }
        }

        Directory.CreateDirectory(outputDir);
        var report = ExecuteGroup(group, label, warmup, checkpoints, maxGrowthMb, maxMinutes);

        var safeGroup = group.Replace('/', '_');
        var mdPath = Path.Combine(outputDir, $"compile_churn_{label}_{safeGroup}.md");
        var jsonPath = Path.Combine(outputDir, $"compile_churn_{label}_{safeGroup}.json");

        File.WriteAllText(mdPath, BuildMarkdown(report));
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine($"Compile churn group={group} completed={report.CompletedIterations} stoppedEarly={report.StoppedEarly}");
        Console.WriteLine($"Markdown: {mdPath}");
        Console.WriteLine($"JSON:     {jsonPath}");

        return report.FinalRetainedClosuresValid ? 0 : 1;
    }

    private static ChurnReport ExecuteGroup(
        string group,
        string label,
        int warmup,
        int[] checkpoints,
        int maxGrowthMb,
        int maxMinutes)
    {
        long assemblyLoadCount = 0;
        AssemblyLoadEventHandler onAssemblyLoad = (_, _) => Interlocked.Increment(ref assemblyLoadCount);
        AppDomain.CurrentDomain.AssemblyLoad += onAssemblyLoad;

        try
        {
            var maxTarget = checkpoints.Length > 0 ? checkpoints[^1] : 1000;
            var checkpointSet = new HashSet<int>(checkpoints);
            var weakAssemblyRefs = new List<WeakReference>(capacity: Math.Min(maxTarget, 5000));
            var retainedClosures = new List<(Delegate Closure, int ExpectedOffset)>();

            Old8Host? sharedHost = group is "reuse-host-lambda" or "control-parse-same" or "control-parse-diff"
                ? new Old8HostBuilder().Build()
                : null;

            Action? precompiledAction = null;
            LangInterpreter? precompiledInterp = null;
            if (group == "control-exec")
            {
                var host = new Old8HostBuilder().Build();
                precompiledInterp = host.CreateInterpreter();
                var ast = precompiledInterp.Build(SameLambdaCode);
                precompiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "control_exec.old8", precompiledInterp);
            }

            if (group == "retain-closures")
            {
                for (var r = 0; r < 5; r++)
                {
                    var offset = 100 + r * 10;
                    retainedClosures.Add((ExtractClosure(offset), offset));
                }
            }

            // Warmup
            if (group is "concurrent-2" or "concurrent-4")
            {
                var warmupWorkers = group == "concurrent-4" ? 4 : 2;
                RunConcurrentBatch(warmupWorkers, 0, warmup);
            }
            else
            {
                for (var i = 0; i < warmup; i++)
                {
                    ExecuteSingleStep(group, i, sharedHost, precompiledAction, precompiledInterp, recordWeakRef: false);
                }
            }

            // 清理线程静态最新上下文，避免最后一次编译的解释器滞留
            ClearLastContext();
            ForceFullGc();

            var baselineManaged = GC.GetTotalMemory(forceFullCollection: true);
            var baselineWorkingSet = GetWorkingSetBytes();
            var baselineAssemblyLoads = Interlocked.Read(ref assemblyLoadCount);
            var allocatedStart = GC.GetTotalAllocatedBytes(precise: true);

            var samples = new List<CheckpointSample>(checkpoints.Length);
            var workSw = new Stopwatch();
            var wallSw = Stopwatch.StartNew();
            var maxGrowthBytes = maxGrowthMb * 1024L * 1024L;
            var maxDuration = TimeSpan.FromMinutes(maxMinutes);

            var completed = 0;
            var stoppedEarly = false;
            string? stopReason = null;

            if (group is "concurrent-2" or "concurrent-4")
            {
                var workers = group == "concurrent-4" ? 4 : 2;
                var nextCheckpointIdx = 0;
                while (completed < maxTarget && !stoppedEarly)
                {
                    var target = checkpoints[nextCheckpointIdx];
                    var batch = target - completed;
                    workSw.Start();
                    RunConcurrentBatch(workers, completed, batch);
                    workSw.Stop();
                    completed = target;
                    nextCheckpointIdx++;

                    ClearLastContext();
                    ForceFullGc();
                    var sample = CaptureSample(
                        completed,
                        workSw.Elapsed.TotalMilliseconds,
                        allocatedStart,
                        baselineAssemblyLoads,
                        ref assemblyLoadCount,
                        weakAssemblyRefs,
                        retainedClosures);
                    samples.Add(sample);

                    (stoppedEarly, stopReason) = CheckSafetyBudget(
                        sample, baselineManaged, baselineWorkingSet, maxGrowthBytes, wallSw.Elapsed, maxDuration);
                }
            }
            else
            {
                for (var i = 1; i <= maxTarget; i++)
                {
                    workSw.Start();
                    var weakRef = ExecuteSingleStep(group, i, sharedHost, precompiledAction, precompiledInterp, recordWeakRef: true);
                    workSw.Stop();

                    if (weakRef is not null)
                    {
                        weakAssemblyRefs.Add(weakRef);
                    }

                    completed = i;
                    if (checkpointSet.Contains(i))
                    {
                        ClearLastContext();
                        ForceFullGc();
                        var sample = CaptureSample(
                            i,
                            workSw.Elapsed.TotalMilliseconds,
                            allocatedStart,
                            baselineAssemblyLoads,
                            ref assemblyLoadCount,
                            weakAssemblyRefs,
                            retainedClosures);
                        samples.Add(sample);

                        (stoppedEarly, stopReason) = CheckSafetyBudget(
                            sample, baselineManaged, baselineWorkingSet, maxGrowthBytes, wallSw.Elapsed, maxDuration);
                        if (stoppedEarly)
                        {
                            break;
                        }
                    }
                }
            }

            var finalRetainedValid = VerifyRetainedClosures(retainedClosures);
            return new ChurnReport(
                Group: group,
                Label: label,
                GeneratedAtUtc: DateTime.UtcNow,
                RuntimeVersion: Environment.Version.ToString(),
                WarmupIterations: warmup,
                RequestedCheckpoints: checkpoints,
                CompletedIterations: completed,
                StoppedEarly: stoppedEarly,
                StopReason: stopReason,
                BaselineManagedBytesAfterGc: baselineManaged,
                BaselineWorkingSetBytes: baselineWorkingSet,
                BaselineAssemblyLoads: baselineAssemblyLoads,
                FinalRetainedClosuresValid: finalRetainedValid,
                Checkpoints: samples);
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyLoad -= onAssemblyLoad;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference? ExecuteSingleStep(
        string group,
        int index,
        Old8Host? sharedHost,
        Action? precompiledAction,
        LangInterpreter? precompiledInterp,
        bool recordWeakRef)
    {
        switch (group)
        {
            case "control-parse-same":
            {
                var interp = sharedHost!.CreateInterpreter();
                var ast = interp.Build(SameLambdaCode);
                if (ast.Count == 0) throw new InvalidOperationException("Empty AST");
                return null;
            }
            case "control-parse-diff":
            {
                var interp = sharedHost!.CreateInterpreter();
                var ast = interp.Build(BuildDiffLambdaCode(index));
                if (ast.Count == 0) throw new InvalidOperationException("Empty AST");
                return null;
            }
            case "control-exec":
            {
                precompiledAction!();
                var val = (IntLangValue)precompiledInterp!.Manager.GetValue(new LangId("result"))!;
                if (val.Value != 42) throw new InvalidOperationException($"Unexpected result: {val.Value}");
                return null;
            }
            case "no-lambda":
            {
                var host = new Old8HostBuilder().Build();
                var interp = host.CreateInterpreter();
                var ast = interp.Build(NoLambdaCode);
                var action = Old8Lang.Compiler.Compiler.Compile(ast, "no_lambda.old8", interp);
                action();
                var val = (IntLangValue)interp.Manager.GetValue(new LangId("result"))!;
                if (val.Value != 42) throw new InvalidOperationException($"Unexpected result: {val.Value}");
                return null;
            }
            case "same-lambda":
            case "retain-closures":
            {
                var host = new Old8HostBuilder().Build();
                var interp = host.CreateInterpreter();
                var ast = interp.Build(SameLambdaCode);
                var action = Old8Lang.Compiler.Compiler.Compile(ast, "same_lambda.old8", interp);
                action();
                var val = (IntLangValue)interp.Manager.GetValue(new LangId("result"))!;
                if (val.Value != 42) throw new InvalidOperationException($"Unexpected result: {val.Value}");
                return recordWeakRef ? GetClosureAssemblyWeakRef(interp) : null;
            }
            case "reuse-host-lambda":
            {
                var interp = sharedHost!.CreateInterpreter();
                var ast = interp.Build(SameLambdaCode);
                var action = Old8Lang.Compiler.Compiler.Compile(ast, "reuse_host_lambda.old8", interp);
                action();
                var val = (IntLangValue)interp.Manager.GetValue(new LangId("result"))!;
                if (val.Value != 42) throw new InvalidOperationException($"Unexpected result: {val.Value}");
                return recordWeakRef ? GetClosureAssemblyWeakRef(interp) : null;
            }
            case "diff-lambda":
            {
                var host = new Old8HostBuilder().Build();
                var interp = host.CreateInterpreter();
                var ast = interp.Build(BuildDiffLambdaCode(index));
                var action = Old8Lang.Compiler.Compiler.Compile(ast, $"diff_{index}.old8", interp);
                action();
                var val = (IntLangValue)interp.Manager.GetValue(new LangId("result"))!;
                if (val.Value != index + 2) throw new InvalidOperationException($"Unexpected result: {val.Value}");
                return recordWeakRef ? GetClosureAssemblyWeakRef(interp) : null;
            }
            default:
                throw new ArgumentException($"Unknown compile churn group: {group}");
        }
    }

    private static void RunConcurrentBatch(int workers, int startIndex, int count)
    {
        Parallel.For(startIndex, startIndex + count, new ParallelOptions { MaxDegreeOfParallelism = workers }, index =>
        {
            var host = new Old8HostBuilder().Build();
            var interp = host.CreateInterpreter();
            var ast = interp.Build(BuildDiffLambdaCode(index));
            var action = Old8Lang.Compiler.Compiler.Compile(ast, $"conc_{index}.old8", interp);
            action();
            var val = (IntLangValue)interp.Manager.GetValue(new LangId("result"))!;
            if (val.Value != index + 2)
            {
                throw new InvalidOperationException($"Unexpected concurrent result: {val.Value} != {index + 2}");
            }
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Delegate ExtractClosure(int offset)
    {
        var host = new Old8HostBuilder().Build();
        var interp = host.CreateInterpreter();
        var ast = interp.Build(BuildDiffLambdaCode(offset));
        var action = Old8Lang.Compiler.Compiler.Compile(ast, $"retain_{offset}.old8", interp);
        action();
        var wrapped = (NativeAnyLangValue)interp.Manager.GetValue(new LangId("f"))!;
        return (Delegate)wrapped.GetValue()!;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference? GetClosureAssemblyWeakRef(LangInterpreter interp)
    {
        if (interp.Manager.GetValue(new LangId("f")) is NativeAnyLangValue wrapped &&
            wrapped.GetValue() is Delegate del)
        {
            var asm = del.Target?.GetType().Assembly ?? del.Method.DeclaringType?.Assembly;
            if (asm is not null && asm.IsCollectible)
            {
                return new WeakReference(asm);
            }
        }

        return null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ClearLastContext()
    {
        var host = new Old8HostBuilder().Build();
        var interp = host.CreateInterpreter();
        var ast = interp.Build("result:int <- 1");
        var action = Old8Lang.Compiler.Compiler.Compile(ast, "clear.old8", interp);
        action();
    }

    private static string BuildDiffLambdaCode(int offset) => $$"""
        func makeAdder(n:int) -> function {
            return (x:int) -> {
                return x + n
            }
        }
        f <- makeAdder({{offset}})
        result:int <- f(2)
        """;

    private static bool VerifyRetainedClosures(List<(Delegate Closure, int ExpectedOffset)> retained)
    {
        foreach (var (closure, expectedOffset) in retained)
        {
            var actual = Convert.ToInt32(closure.DynamicInvoke(2), CultureInfo.InvariantCulture);
            if (actual != expectedOffset + 2)
            {
                return false;
            }
        }

        return true;
    }

    private static CheckpointSample CaptureSample(
        int iteration,
        double cumulativeWorkMs,
        long allocatedStart,
        long baselineAssemblyLoads,
        ref long assemblyLoadCount,
        List<WeakReference> weakAssemblyRefs,
        List<(Delegate Closure, int ExpectedOffset)> retainedClosures)
    {
        var managedAfterGc = GC.GetTotalMemory(forceFullCollection: true);
        var workingSet = GetWorkingSetBytes();
        var privateMem = GetPrivateMemoryBytes();
        var totalAlloc = GC.GetTotalAllocatedBytes(precise: true) - allocatedStart;
        var loadsDelta = Interlocked.Read(ref assemblyLoadCount) - baselineAssemblyLoads;
        var liveCollectible = AppDomain.CurrentDomain.GetAssemblies()
            .Count(a => a.IsCollectible && a.GetName().Name == "Old8LangDynamicAssembly");
        var weakAlive = weakAssemblyRefs.Count(w => w.IsAlive);
        var retainedOk = VerifyRetainedClosures(retainedClosures);

        return new CheckpointSample(
            Iteration: iteration,
            CumulativeWorkMs: cumulativeWorkMs,
            AvgWorkMs: iteration > 0 ? cumulativeWorkMs / iteration : 0,
            TotalAllocatedBytes: totalAlloc,
            ManagedBytesAfterGc: managedAfterGc,
            WorkingSetBytes: workingSet,
            PrivateMemoryBytes: privateMem,
            AssemblyLoadsDelta: loadsDelta,
            LiveCollectibleDynamicAssemblies: liveCollectible,
            StaticDelegatesCount: GetStaticRegistryCount("Delegates"),
            StaticFunctionValuesCount: GetStaticRegistryCount("FunctionValues"),
            StaticClosureTemplatesCount: GetStaticRegistryCount("ClosureTemplates"),
            WeakAssembliesTracked: weakAssemblyRefs.Count,
            WeakAssembliesAliveAfterGc: weakAlive,
            RetainedClosuresValid: retainedOk);
    }

    private static (bool Stopped, string? Reason) CheckSafetyBudget(
        CheckpointSample sample,
        long baselineManaged,
        long baselineWorkingSet,
        long maxGrowthBytes,
        TimeSpan elapsed,
        TimeSpan maxDuration)
    {
        if (sample.ManagedBytesAfterGc - baselineManaged > maxGrowthBytes)
        {
            return (true, $"ManagedAfterGC growth {(sample.ManagedBytesAfterGc - baselineManaged) / (1024.0 * 1024.0):F1} MiB exceeded limit");
        }

        if (sample.WorkingSetBytes - baselineWorkingSet > maxGrowthBytes)
        {
            return (true, $"WorkingSet growth {(sample.WorkingSetBytes - baselineWorkingSet) / (1024.0 * 1024.0):F1} MiB exceeded limit");
        }

        if (elapsed > maxDuration)
        {
            return (true, $"Elapsed {elapsed.TotalMinutes:F2} min exceeded limit {maxDuration.TotalMinutes:F1} min");
        }

        return (false, null);
    }

    private static int GetStaticRegistryCount(string fieldName)
    {
        var type = typeof(Old8Lang.Compiler.Compiler).Assembly.GetType("Old8Lang.Compiler.CompiledDelegateRegistry");
        var field = type?.GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Static);
        if (field?.GetValue(null) is ICollection collection)
        {
            return collection.Count;
        }

        return -1;
    }

    private static long GetWorkingSetBytes()
    {
        using var proc = Process.GetCurrentProcess();
        proc.Refresh();
        return proc.WorkingSet64;
    }

    private static long GetPrivateMemoryBytes()
    {
        using var proc = Process.GetCurrentProcess();
        proc.Refresh();
        return proc.PrivateMemorySize64;
    }

    private static void ForceFullGc()
    {
        for (var i = 0; i < 4; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
    }

    private static string BuildMarkdown(ChurnReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Compile Churn Report: `{report.Group}` ({report.Label})");
        sb.AppendLine();
        sb.AppendLine($"- GeneratedAtUtc: `{report.GeneratedAtUtc:O}`");
        sb.AppendLine($"- Runtime: `{report.RuntimeVersion}`");
        sb.AppendLine($"- Warmup: `{report.WarmupIterations}` | Completed: `{report.CompletedIterations}` | StoppedEarly: `{report.StoppedEarly}` ({report.StopReason ?? "none"})");
        sb.AppendLine($"- Baseline ManagedAfterGC: `{report.BaselineManagedBytesAfterGc / (1024.0 * 1024.0):F2} MiB` | Baseline WorkingSet: `{report.BaselineWorkingSetBytes / (1024.0 * 1024.0):F2} MiB`");
        sb.AppendLine($"- FinalRetainedClosuresValid: `{report.FinalRetainedClosuresValid}`");
        sb.AppendLine();
        sb.AppendLine("| Iter | CumMs | AvgMs | TotalAlloc(MiB) | ManagedAfterGC(MiB) | ΔManaged(MiB) | WorkingSet(MiB) | ΔWS(MiB) | AsmLoadsΔ | LiveDynAsm | Reg(D/F/T) | WeakAlive/Tracked | RetainedOK |");
        sb.AppendLine("|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|---:|---|");
        foreach (var s in report.Checkpoints)
        {
            var dManaged = (s.ManagedBytesAfterGc - report.BaselineManagedBytesAfterGc) / (1024.0 * 1024.0);
            var dWs = (s.WorkingSetBytes - report.BaselineWorkingSetBytes) / (1024.0 * 1024.0);
            sb.AppendLine(
                $"| {s.Iteration} | {s.CumulativeWorkMs:F1} | {s.AvgWorkMs:F3} | {s.TotalAllocatedBytes / (1024.0 * 1024.0):F2} | {s.ManagedBytesAfterGc / (1024.0 * 1024.0):F2} | {dManaged:+0.00;-0.00;0.00} | {s.WorkingSetBytes / (1024.0 * 1024.0):F2} | {dWs:+0.00;-0.00;0.00} | {s.AssemblyLoadsDelta} | {s.LiveCollectibleDynamicAssemblies} | {s.StaticDelegatesCount}/{s.StaticFunctionValuesCount}/{s.StaticClosureTemplatesCount} | {s.WeakAssembliesAliveAfterGc}/{s.WeakAssembliesTracked} | {s.RetainedClosuresValid} |");
        }

        return sb.ToString();
    }
}
