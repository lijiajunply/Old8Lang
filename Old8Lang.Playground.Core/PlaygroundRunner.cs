using System.Diagnostics;
using System.Text;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.VM;
using Old8Lang.BytecodeBackend;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Semantic;

namespace Old8Lang.Playground.Core;

/// <summary>
/// Playground 的执行入口：解析、检查、编译并用 VM 执行一段单文件代码。
/// </summary>
public sealed class PlaygroundRunner
{
    /// <summary>代码长度上限（UTF-8 字节数）。</summary>
    public const int MaximumSourceBytes = 100 * 1024;

    private readonly StandardLibraryCatalog _catalog = PlaygroundModules.CreateCatalog();

    public PlaygroundRunner()
    {
        InterpreterBackend.Register();
        VirtualMachineBackend.Register();
    }

    /// <summary>运行一段代码。语言错误和平台错误都体现在返回值里，不抛出。</summary>
    /// <param name="source">源代码。</param>
    /// <param name="input">供 <c>Input()</c> 与 <c>ReadLine()</c> 逐行读取的文本。</param>
    /// <param name="onOutput">输出回调，可能被多次调用。</param>
    public PlaygroundResult Run(string source, string input, Action<string> onOutput)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(onOutput);

        var started = Stopwatch.GetTimestamp();
        List<PlaygroundDiagnostic> warnings = [];
        VirtualMachine? machine = null;
        try
        {
            if (Encoding.UTF8.GetByteCount(source) > MaximumSourceBytes)
            {
                return Finish(PlaygroundStatus.Rejected,
                [
                    new PlaygroundDiagnostic(PlaygroundSeverity.Error, PlaygroundErrorCodes.SourceTooLong,
                        $"代码超过 {MaximumSourceBytes / 1024} KB 上限", 0, 0),
                ]);
            }

            var interpreter = new LangInterpreter(_catalog);
            var ast = interpreter.Build(source);
            if (ImportPreflight.Scan(ast) is { Count: > 0 } importErrors)
                return Finish(PlaygroundStatus.Rejected, importErrors);

            var (blocked, typeDiagnostics) = CheckTypes(source);
            if (blocked) return Finish(PlaygroundStatus.Rejected, typeDiagnostics);
            warnings.AddRange(typeDiagnostics);

            var bytecode = new BytecodeCompiler(_catalog) { Interpreter = interpreter }.Compile(ast);
            if (BytecodePreflight.Scan(bytecode) is { Count: > 0 } unsupported)
                return Finish(PlaygroundStatus.Rejected, unsupported);

            machine = new VirtualMachine(bytecode, baseDirectory: null, _catalog);
            Execute(machine, input, onOutput);
            return Finish(PlaygroundStatus.Succeeded, warnings);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return Finish(
                machine is not null ? PlaygroundStatus.Failed : PlaygroundStatus.Rejected,
                [.. warnings, PlaygroundErrors.Convert(exception)]);
        }

        PlaygroundResult Finish(PlaygroundStatus status, IReadOnlyList<PlaygroundDiagnostic> diagnostics) =>
            new(status, diagnostics, Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                machine?.RecursionLimitReached == true);
    }

    private static void Execute(VirtualMachine machine, string input, Action<string> onOutput)
    {
        using var writer = new BatchingOutputWriter(onOutput);
        using var reader = new StringReader(input);
        using var outputScope = ExecutionOutput.PushOut(writer);
        using var errorScope = ExecutionOutput.PushError(writer);
        using var inputScope = ExecutionInput.Push(reader);
        try
        {
            machine.Execute();
        }
        finally
        {
            writer.Flush();
        }
    }

    // 默认级别不做检查，与命令行一致；只有文件头写了 #!typecheck 才付出分析成本。
    private static (bool Blocked, IReadOnlyList<PlaygroundDiagnostic> Diagnostics) CheckTypes(string source)
    {
        var requested = TypeCheckConfig.ParseHeaderDirectives(source).Any(directive =>
            directive.Name.Equals(TypeCheckConfig.HeaderDirectiveName, StringComparison.OrdinalIgnoreCase));
        if (!requested) return (false, []);

        var result = StaticSemanticAnalysis.AnalyzeText(source, mode: SemanticTargetMode.Vm);
        var blocked = result.TypeCheck.Level == TypeCheckLevel.Strict && result.HasErrors;
        return (blocked,
        [
            .. result.Diagnostics.Select(diagnostic => new PlaygroundDiagnostic(
                blocked && diagnostic.IsError ? PlaygroundSeverity.Error : PlaygroundSeverity.Warning,
                diagnostic.Code, diagnostic.Message, diagnostic.Line, diagnostic.Column)),
        ]);
    }
}
