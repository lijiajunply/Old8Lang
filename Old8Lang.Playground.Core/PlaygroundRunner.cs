using System.Diagnostics;
using System.Text;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.VM;
using Old8Lang.BytecodeBackend;
using Old8Lang.Execution;
using Old8Lang.Frontend;
using Old8Lang.GuiLib;
using Old8Lang.GuiLib.Web;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Semantic;

namespace Old8Lang.Playground.Core;

/// <summary>
/// Playground 的执行入口：解析、检查、编译并用 VM 执行源码或经安全校验的 .o8c 字节码。
/// </summary>
public sealed class PlaygroundRunner
{
    /// <summary>代码长度上限（UTF-8 字节数）。</summary>
    public const int MaximumSourceBytes = 100 * 1024;

    private readonly StandardLibraryCatalog _catalog;
    private readonly WasmWebGuiDesktop? _guiDesktop;

    /// <summary>创建不带浏览器 GUI 帧通道的执行器（桌面测试与既有同步入口）。</summary>
    public PlaygroundRunner() : this(null)
    {
    }

    /// <summary>
    /// 创建带浏览器 GUI 帧通道的执行器：注册 <see cref="WasmWebGuiDesktop"/>，
    /// 宿主脚本中的 <c>Gui.Run</c> 通过该通道挂起并接收交互事件。
    /// </summary>
    /// <param name="guiFrameSink">把出站 <see cref="GuiWebProtocol"/> v1 帧 JSON 发送到主线程的回调。</param>
    public PlaygroundRunner(Action<string>? guiFrameSink)
    {
        _catalog = PlaygroundModules.CreateCatalog();
        if (guiFrameSink is not null)
        {
            _guiDesktop = new WasmWebGuiDesktop(guiFrameSink);
            GuiDesktopRegistry.Register(_catalog, _guiDesktop);
        }

        VirtualMachineBackend.Register();
    }

    /// <summary>把主线程发回的 GUI 入站协议帧 JSON 交给当前托管桌面。</summary>
    public bool DeliverGuiEvent(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return _guiDesktop?.DeliverEvent(json) ?? false;
    }

    /// <summary>同步运行一段源码（桌面测试与既有兼容入口）。</summary>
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
            var compiled = CompileSource(source, warnings);
            if (compiled.Rejected is { } rejected)
                return Finish(PlaygroundStatus.Rejected, rejected);

            machine = new VirtualMachine(compiled.Bytecode!, baseDirectory: null, _catalog);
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

    /// <summary>真异步运行一段源码；await 期间让出线程/事件循环。</summary>
    public async Task<PlaygroundResult> RunAsync(string source, string input, Action<string> onOutput,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(onOutput);

        var started = Stopwatch.GetTimestamp();
        List<PlaygroundDiagnostic> warnings = [];
        VirtualMachine? machine = null;
        try
        {
            var compiled = CompileSource(source, warnings);
            if (compiled.Rejected is { } rejected)
                return Finish(PlaygroundStatus.Rejected, rejected);

            machine = new VirtualMachine(compiled.Bytecode!, baseDirectory: null, _catalog)
            {
                AsyncTaskScheduler = CooperativeAsyncTaskScheduler.Instance
            };
            await ExecuteAsync(machine, input, onOutput, cancellationToken).ConfigureAwait(false);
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

    /// <summary>
    /// 安全加载并运行预编译 .o8c 字节码：反序列化限额、结构校验、依赖白名单与全函数预检全部通过后才执行。
    /// </summary>
    public async Task<PlaygroundResult> RunBytecodeAsync(ReadOnlyMemory<byte> o8cBytes, string input,
        Action<string> onOutput, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(onOutput);

        var started = Stopwatch.GetTimestamp();
        List<PlaygroundDiagnostic> warnings = [];
        VirtualMachine? machine = null;
        try
        {
            var options = BytecodeReadOptions.BrowserStrict;
            if (o8cBytes.Length == 0 || o8cBytes.Length > options.MaxFileBytes)
            {
                return Finish(PlaygroundStatus.Rejected,
                [
                    new PlaygroundDiagnostic(PlaygroundSeverity.Error, PlaygroundErrorCodes.InvalidBytecode,
                        $"字节码文件大小无效或超过 {options.MaxFileBytes / (1024 * 1024)} MB 上限", 0, 0),
                ]);
            }

            BytecodeFile bytecode;
            try
            {
                using var stream = new MemoryStream(o8cBytes.ToArray(), writable: false);
                using var reader = new BinaryReader(stream);
                bytecode = BytecodeFile.ReadFrom(reader, options);
                if (stream.Position != stream.Length)
                    throw new InvalidDataException("字节码文件末尾存在未解析数据");
            }
            catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                return Finish(PlaygroundStatus.Rejected,
                [
                    new PlaygroundDiagnostic(PlaygroundSeverity.Error, PlaygroundErrorCodes.InvalidBytecode,
                        PlaygroundErrors.InvalidBytecodeMessage(exception), 0, 0),
                ]);
            }

            if (BytecodeDependencyPreflight.Scan(bytecode) is { Count: > 0 } dependencyErrors)
                return Finish(PlaygroundStatus.Rejected, dependencyErrors);
            if (BytecodePreflight.Scan(bytecode) is { Count: > 0 } unsupported)
                return Finish(PlaygroundStatus.Rejected, unsupported);

            machine = new VirtualMachine(bytecode, baseDirectory: null, _catalog)
            {
                AsyncTaskScheduler = CooperativeAsyncTaskScheduler.Instance
            };
            await ExecuteAsync(machine, input, onOutput, cancellationToken).ConfigureAwait(false);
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

    private (BytecodeFile? Bytecode, IReadOnlyList<PlaygroundDiagnostic>? Rejected) CompileSource(string source,
        List<PlaygroundDiagnostic> warnings)
    {
        if (Encoding.UTF8.GetByteCount(source) > MaximumSourceBytes)
        {
            return (null,
            [
                new PlaygroundDiagnostic(PlaygroundSeverity.Error, PlaygroundErrorCodes.SourceTooLong,
                    $"代码超过 {MaximumSourceBytes / 1024} KB 上限", 0, 0),
            ]);
        }

        var ast = SourceParser.Parse(source);
        if (ImportPreflight.Scan(ast) is { Count: > 0 } importErrors)
            return (null, importErrors);

        var (blocked, typeDiagnostics) = CheckTypes(source);
        if (blocked) return (null, typeDiagnostics);
        warnings.AddRange(typeDiagnostics);

        var bytecode = new BytecodeCompiler(_catalog).Compile(ast);
        if (BytecodeDependencyPreflight.Scan(bytecode) is { Count: > 0 } dependencyErrors)
            return (null, dependencyErrors);
        if (BytecodePreflight.Scan(bytecode) is { Count: > 0 } unsupported)
            return (null, unsupported);
        return (bytecode, null);
    }

    private static void Execute(VirtualMachine machine, string input, Action<string> onOutput)
    {
        using var writer = new BatchingOutputWriter(onOutput);
        using var reader = new StringReader(input);
        using var outputScope = ExecutionOutput.PushOut(writer);
        using var errorScope = ExecutionOutput.PushError(TextWriter.Null);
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

    private static async Task ExecuteAsync(VirtualMachine machine, string input, Action<string> onOutput,
        CancellationToken cancellationToken)
    {
        using var writer = new BatchingOutputWriter(onOutput);
        using var reader = new StringReader(input);
        using var outputScope = ExecutionOutput.PushOut(writer);
        using var errorScope = ExecutionOutput.PushError(TextWriter.Null);
        using var inputScope = ExecutionInput.Push(reader);
        try
        {
            await machine.ExecuteAsync(cancellationToken).ConfigureAwait(false);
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
