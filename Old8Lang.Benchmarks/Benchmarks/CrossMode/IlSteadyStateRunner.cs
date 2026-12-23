using System.Diagnostics;
using System.Globalization;
using System.Text;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Benchmarks.Benchmarks.CrossMode;

/// <summary>
/// IL 稳态基准：固定预热到 CLR 分层编译完成后，在同一进程内交替测量 C#、IL（特化/动态形态）与 VM，
/// 只用同次运行的倍数与分配量判断，不跨报告比较绝对值。
/// </summary>
public static class IlSteadyStateRunner
{
    public const string CommandSwitch = "--il-steady";

    private const int WarmupRounds = 2;
    private const int WarmupIterations = 60;
    private const int TierUpDelayMs = 250;
    private const int MeasureIterations = 31;

    private sealed record Contender(string Name, Action Run)
    {
        public List<double> Samples { get; } = [];
        public long Allocated { get; set; }
        public double Median => Samples.Order().ElementAt(Samples.Count / 2);
    }

    /// <summary>运行稳态基准；参数为可选的场景名过滤与 <c>--out 文件</c>。</summary>
    public static int Run(string[] args)
    {
        string? output = null;
        string? filter = null;
        for (var index = 0; index < args.Length; index++)
        {
            if (args[index] == "--out" && index + 1 < args.Length) output = args[++index];
            else filter = args[index];
        }

        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        var host = builder.Build();
        host.InstallAsDefault();

        var report = new StringBuilder();
        report.AppendLine("| 场景 | C# (ms) | IL 特化 (ms) | IL/C# | IL 分配 (B) | IL 动态 (ms) | 动态分配 (B) | VM (ms) | C# object 列表 (ms) | C# object 分配 (B) |");
        report.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var scenario in CrossModeScenarioCatalog.GetCoreScenarios())
        {
            if (filter is not null && !scenario.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            report.AppendLine(MeasureScenario(host, scenario));
        }

        Console.WriteLine(report);
        if (output is not null) File.WriteAllText(output, report.ToString(), Encoding.UTF8);
        return 0;
    }

    private static string MeasureScenario(Old8Host host, CrossModeScenario scenario)
    {
        var bytecode = host.CreateBytecodeCompiler().Compile(host.CreateInterpreter().Build(scenario.SourceCode));
        List<Contender> contenders =
        [
            new("csharp", () => Check(scenario, scenario.CSharpBaseline())),
            new("typed", CreateIl(host, scenario, typedLowering: true)),
            new("dynamic", CreateIl(host, scenario, typedLowering: false)),
            new("vm", () =>
            {
                var vm = host.CreateVirtualMachine(bytecode);
                vm.Execute();
                Check(scenario, CrossModeScenarioCatalog.ConvertToInt64(vm.GetGlobalVariable(scenario.ResultVariable)));
            })
        ];
        if (scenario.CSharpDynamicBaseline is { } dynamicBaseline)
            contenders.Add(new("csharp-object", () => Check(scenario, dynamicBaseline())));

        for (var round = 0; round < WarmupRounds; round++)
        {
            foreach (var contender in contenders)
            {
                for (var index = 0; index < WarmupIterations; index++) contender.Run();
            }

            Thread.Sleep(TierUpDelayMs);
        }

        GC.Collect();
        for (var index = 0; index < MeasureIterations; index++)
        {
            foreach (var contender in contenders)
            {
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                contender.Run();
                contender.Samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                contender.Allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            }
        }

        var byName = contenders.ToDictionary(static contender => contender.Name);
        var csharp = byName["csharp"];
        var typed = byName["typed"];
        var dynamic = byName["dynamic"];
        var csharpObject = byName.GetValueOrDefault("csharp-object");
        return string.Create(CultureInfo.InvariantCulture,
            $"| {scenario.Name} | {csharp.Median:F4} | {typed.Median:F4} | {typed.Median / csharp.Median:F2} | {typed.Allocated:N0} | {dynamic.Median:F4} | {dynamic.Allocated:N0} | {byName["vm"].Median:F4} | {(csharpObject is null ? "—" : csharpObject.Median.ToString("F4", CultureInfo.InvariantCulture))} | {(csharpObject is null ? "—" : csharpObject.Allocated.ToString("N0", CultureInfo.InvariantCulture))} |");
    }

    private static Action CreateIl(Old8Host host, CrossModeScenario scenario, bool typedLowering)
    {
        var interpreter = host.CreateInterpreter();
        var execute = Compiler.Compiler.Compile(
            interpreter.Build(scenario.SourceCode), $"{scenario.Name}.old8", interpreter,
            new CompilationOptions(UseCache: false, UseDiskCache: false, EnableTypedLowering: typedLowering));
        var result = new LangId(scenario.ResultVariable);
        return () =>
        {
            execute();
            Check(scenario, CrossModeScenarioCatalog.ConvertToInt64(interpreter.Manager.GetValue(result)));
        };
    }

    private static void Check(CrossModeScenario scenario, long actual)
    {
        if (actual != scenario.ExpectedResult)
            throw new InvalidOperationException($"{scenario.Name} 结果错误：期望 {scenario.ExpectedResult}，实际 {actual}");
    }
}
