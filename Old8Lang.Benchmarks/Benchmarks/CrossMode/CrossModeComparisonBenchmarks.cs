using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;
using Old8Lang.Modules.Official;
using VmEngine = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Benchmarks.Benchmarks.CrossMode;

public sealed class CrossModeBenchmarkConfig : ManualConfig
{
    public CrossModeBenchmarkConfig()
    {
        Options |= ConfigOptions.DisableOptimizationsValidator;
    }
}

/// <summary>
/// 三端（解释器 / IL / VM）与 C# 原生热执行对照基准（BenchmarkDotNet）。
/// 通过 --cross-mode [--filter ...] 运行。
/// </summary>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 3, iterationCount: 10)]
[Config(typeof(CrossModeBenchmarkConfig))]
public class CrossModeComparisonBenchmarks
{
    private Old8Host _host = null!;
    private CrossModeScenario _scenario = null!;
    private BlockStatement _ast = null!;
    private BytecodeFile _bytecode = null!;
    private LangInterpreter _ilInterpreter = null!;
    private Action? _ilAction;
    private VmEngine _vmForHot = null!;

    [ParamsSource(nameof(ScenarioNames))]
    public string ScenarioName { get; set; } = string.Empty;

    public static IEnumerable<string> ScenarioNames
    {
        get
        {
            var all = CrossModeScenarioCatalog.GetCoreScenarios().Select(static s => s.Name);
            var envFilter = Environment.GetEnvironmentVariable("OLD8_BENCH_SCENARIOS");
            if (string.IsNullOrWhiteSpace(envFilter))
            {
                return all;
            }

            var allowed = envFilter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return all.Where(name => allowed.Contains(name));
        }
    }

    [GlobalSetup]
    public void Setup()
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        _host = builder.Build();
        _host.InstallAsDefault();

        _scenario = CrossModeScenarioCatalog.GetCoreScenarios().Single(s => s.Name == ScenarioName);

        var parserInterp = _host.CreateInterpreter();
        _ast = parserInterp.Build(_scenario.SourceCode);

        var bcCompiler = _host.CreateBytecodeCompiler();
        _bytecode = bcCompiler.Compile(_ast);

        _ilInterpreter = _host.CreateInterpreter();
        var ilAst = _ilInterpreter.Build(_scenario.SourceCode);
        Old8Lang.Compiler.Compiler.CurrentLogLevel = Old8Lang.Compiler.Compiler.LogLevel.Error;
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = false;
        _ilAction = Old8Lang.Compiler.Compiler.Compile(ilAst, $"{_scenario.Name}.old8", _ilInterpreter);

        // 首次正确性校验（同时验证重复执行 VM 实例不会因全局状态污染而改变结果）
        ValidateResult("CSharp", _scenario.CSharpBaseline());
        if (_scenario.CSharpDynamicBaseline is not null)
        {
            ValidateResult("CSharpDynamic", _scenario.CSharpDynamicBaseline());
        }
        ValidateResult("VM", RunVmOnce());
        _vmForHot = _host.CreateVirtualMachine(_bytecode);
        _vmForHot.Execute();
        ValidateResult("VM_Hot_Pass1", CrossModeScenarioCatalog.ConvertToInt64(_vmForHot.GetGlobalVariable(_scenario.ResultVariable)));
        _vmForHot.Execute();
        ValidateResult("VM_Hot_Pass2", CrossModeScenarioCatalog.ConvertToInt64(_vmForHot.GetGlobalVariable(_scenario.ResultVariable)));
        ValidateResult("IL", RunIlOnce());
        ValidateResult("Interpreter", RunInterpreterOnce());
    }

    [Benchmark(Baseline = true)]
    public long CSharp_Native()
    {
        var actual = _scenario.CSharpBaseline();
        ValidateResult("CSharp", actual);
        return actual;
    }

    [Benchmark]
    public long CSharp_Dynamic()
    {
        var actual = (_scenario.CSharpDynamicBaseline ?? _scenario.CSharpBaseline)();
        ValidateResult("CSharpDynamic", actual);
        return actual;
    }

    [Benchmark]
    public long Il_HotExecute()
    {
        var actual = RunIlOnce();
        ValidateResult("IL", actual);
        return actual;
    }

    [Benchmark]
    public long Vm_HotExecute()
    {
        _vmForHot.Execute();
        var actual = CrossModeScenarioCatalog.ConvertToInt64(_vmForHot.GetGlobalVariable(_scenario.ResultVariable));
        ValidateResult("VM_Hot", actual);
        return actual;
    }

    [Benchmark]
    public long Vm_ConstructAndExecute()
    {
        var actual = RunVmOnce();
        ValidateResult("VM_ConstructAndExec", actual);
        return actual;
    }

    [Benchmark]
    public long Interpreter_HotExecute()
    {
        var actual = RunInterpreterOnce();
        ValidateResult("Interpreter", actual);
        return actual;
    }

    private long RunVmOnce()
    {
        var vm = _host.CreateVirtualMachine(_bytecode);
        vm.Execute();
        return CrossModeScenarioCatalog.ConvertToInt64(vm.GetGlobalVariable(_scenario.ResultVariable));
    }

    private long RunIlOnce()
    {
        _ilAction!();
        var value = _ilInterpreter.Manager.GetValue(new LangId(_scenario.ResultVariable));
        return CrossModeScenarioCatalog.ConvertToInt64(value);
    }

    private long RunInterpreterOnce()
    {
        var interp = _host.CreateInterpreter();
        _ast.Run(interp.Manager);
        var value = interp.Manager.GetValue(new LangId(_scenario.ResultVariable));
        return CrossModeScenarioCatalog.ConvertToInt64(value);
    }

    private void ValidateResult(string backend, long actual)
    {
        if (actual != _scenario.ExpectedResult)
        {
            throw new InvalidOperationException(
                $"[{_scenario.Name}][{backend}] 结果校验失败: 期望 {_scenario.ExpectedResult}, 实际 {actual}");
        }
    }
}
