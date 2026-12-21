using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.Modules.Official;
using Old8Lang.Tests.Shared.Processes;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 单模式执行适配器接口（真实后端与框架自测假适配器共用）。
/// </summary>
public interface IBackendAdapter
{
    ExecutionMode Mode { get; }
    ModeExecutionResult Execute(ConformanceCase caseDef);
}

/// <summary>
/// 语法预检接口（供 StagedGate 策略在进入解释/IL/VM 前执行语法门禁）。
/// </summary>
public interface ISyntaxGateChecker
{
    ObservedDiagnostic? CheckSyntax(ConformanceCase caseDef);
}

/// <summary>
/// 外部环境依赖探测器（可注入假实现以测试环境缺失分支）。
/// </summary>
public interface IEnvironmentProbe
{
    bool IsAvailable(string dependencyTag);
}

/// <summary>
/// 默认环境依赖探测器。
/// </summary>
[Trait("Category", "PerformanceSmoke")]
public sealed class DefaultEnvironmentProbe : IEnvironmentProbe
{
    public static DefaultEnvironmentProbe Instance { get; } = new();

    public bool IsAvailable(string dependencyTag) => dependencyTag switch
    {
        "temp_filesystem" => true,
        "loopback_network" => true,
        "sqlite_memory" => true,
        "python_runtime" => !string.IsNullOrWhiteSpace(System.Environment.GetEnvironmentVariable("PYTHONNET_PYDLL")) &&
                            File.Exists(System.Environment.GetEnvironmentVariable("PYTHONNET_PYDLL")),
        "js_runtime" => true,
        "native_c_abi" => OperatingSystem.IsMacOS() || OperatingSystem.IsLinux() || OperatingSystem.IsWindows(),
        "env_var" => true,
        "interactive_console" => true,
        "os_shell" => true,
        _ => false
    };
}

/// <summary>
/// 创建带官方模块组合根的隔离宿主，不调用 InstallAsDefault() 污染进程默认目录。
/// </summary>
public static class IsolatedHostFactory
{
    public static Old8Host CreateHost()
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        builder.UseGuiDesktop(new HeadlessGuiDesktop());
        builder.RegisterDsl(Tests.Shared.Dsl.EchoDslPluginFactory.Instance);
        builder.RegisterDsl(Tests.Shared.Dsl.StatsDslPluginFactory.Instance);
        builder.RegisterDsl(Tests.Shared.Dsl.DiagnosticsDslPluginFactory.Instance);
        return builder.Build();
    }
}

/// <summary>
/// 默认语法门禁检查器：使用独立宿主与解析器检查源码词法/语法合法性。
/// </summary>
public sealed class DefaultSyntaxGateChecker : ISyntaxGateChecker
{
    public static DefaultSyntaxGateChecker Instance { get; } = new();

    public ObservedDiagnostic? CheckSyntax(ConformanceCase caseDef)
    {
        var host = IsolatedHostFactory.CreateHost();
        var interpreter = host.CreateInterpreter();
        try
        {
            var preparedSource = caseDef.SourceCode.Replace(ConformanceCase.TempDirPlaceholder, "/tmp/syntax_check");
            _ = interpreter.Build(preparedSource, caseDef.FileName, new PreprocessorSymbols());
            return null;
        }
        catch (Exception ex)
        {
            var (status, diag) = ExceptionClassifier.Classify(ex, ExecutionStage.Parse);
            return diag with { Message = $"[{status}] {diag.Message}" };
        }
    }
}

/// <summary>
/// 异常解包与分类器：仅解包已识别包装器，严禁把未识别宿主异常归为预期语言错误。
/// </summary>
public static class ExceptionClassifier
{
    public static (ExecutionStatus Status, ObservedDiagnostic Diagnostic) Classify(Exception raw, ExecutionStage stage)
    {
        var unwrapped = UnwrapKnownWrappers(raw);

        if (unwrapped is Old8Exception old8Ex)
        {
            return (
                ExecutionStatus.LanguageError,
                new ObservedDiagnostic
                {
                    Stage = stage,
                    ExceptionType = old8Ex.GetType().Name,
                    ErrorCode = old8Ex.ErrorCode,
                    Message = old8Ex.OriginalMessage,
                    Line = old8Ex.Position.Line > 0 ? old8Ex.Position.Line : null,
                    Column = old8Ex.Position.Column >= 0 ? old8Ex.Position.Column : null,
                    RawExceptionDetail = old8Ex.ToString()
                });
        }

        if (unwrapped is CompilerException compEx)
        {
            return (
                ExecutionStatus.LanguageError,
                new ObservedDiagnostic
                {
                    Stage = stage,
                    ExceptionType = compEx.GetType().Name,
                    ErrorCode = "COMPILER_ERROR",
                    Message = compEx.Message,
                    Line = compEx.Position.Line > 0 ? compEx.Position.Line : null,
                    Column = compEx.Position.Column >= 0 ? compEx.Position.Column : null,
                    RawExceptionDetail = compEx.ToString()
                });
        }

        // VmException 是虚拟机在 C# 异常机制中传递语言级异常值的包装器，属于预期语言错误。
        if (unwrapped is Old8Lang.Bytecode.VM.VmException vmEx)
        {
            return (
                ExecutionStatus.LanguageError,
                new ObservedDiagnostic
                {
                    Stage = stage,
                    ExceptionType = vmEx.GetType().Name,
                    ErrorCode = null,
                    Message = vmEx.Message,
                    Line = null,
                    Column = null,
                    RawExceptionDetail = vmEx.ToString()
                });
        }

        // 未识别的 CLR 异常（如 NRE / InvalidProgramException / BadImageFormatException）
        // 一律归为 HostException，绝不能冒充预期语言错误。
        return (
            ExecutionStatus.HostException,
            new ObservedDiagnostic
            {
                Stage = stage,
                ExceptionType = unwrapped.GetType().Name,
                ErrorCode = null,
                Message = unwrapped.Message,
                Line = null,
                Column = null,
                RawExceptionDetail = unwrapped.ToString()
            });
    }

    private static Exception UnwrapKnownWrappers(Exception ex)
    {
        var current = ex;
        for (var depth = 0; depth < 8; depth++)
        {
            if (current is TargetInvocationException { InnerException: { } tieInner })
            {
                current = tieInner;
                continue;
            }

            if (current is AggregateException agg)
            {
                var flattened = agg.Flatten();
                if (flattened.InnerExceptions.Count == 1)
                {
                    current = flattened.InnerExceptions[0];
                    continue;
                }
            }

            break;
        }

        return current;
    }
}

/// <summary>
/// 每次模式执行独立的临时工作区，负责写入支持文件、观察文件副作用并在释放时清理。
/// </summary>
internal sealed class IsolatedTempWorkspace : IDisposable
{
    public string DirectoryPath { get; }
    public string NormalizedDirectoryPath { get; }
    public bool CleanupSucceeded { get; private set; } = true;

    public IsolatedTempWorkspace(string caseId, ExecutionMode mode, IReadOnlyDictionary<string, string> supportFiles)
    {
        var safePrefix = new string(caseId.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').Take(24).ToArray());
        DirectoryPath = Path.Combine(Path.GetTempPath(), $"old8_conf_{safePrefix}_{mode}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(DirectoryPath);
        NormalizedDirectoryPath = DirectoryPath.Replace('\\', '/');

        foreach (var (relativePath, content) in supportFiles)
        {
            var fullPath = Path.Combine(DirectoryPath, relativePath);
            var parentDir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            var preparedContent = content.Replace(ConformanceCase.TempDirPlaceholder, NormalizedDirectoryPath);
            File.WriteAllText(fullPath, preparedContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
    }

    public string PrepareSource(string sourceCode) =>
        sourceCode.Replace(ConformanceCase.TempDirPlaceholder, NormalizedDirectoryPath);

    public Dictionary<string, string?> SnapshotFiles(IReadOnlyList<string> relativePaths)
    {
        Dictionary<string, string?> snapshot = new(StringComparer.Ordinal);
        foreach (var relativePath in relativePaths)
        {
            var fullPath = Path.Combine(DirectoryPath, relativePath);
            snapshot[relativePath] = File.Exists(fullPath)
                ? NormalizeLineEndings(File.ReadAllText(fullPath))
                : null;
        }

        return snapshot;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(DirectoryPath))
            {
                Directory.Delete(DirectoryPath, recursive: true);
            }
        }
        catch
        {
            CleanupSucceeded = false;
        }
    }

    internal static string NormalizeLineEndings(string text) => text.Replace("\r\n", "\n");
}

/// <summary>
/// 进程级控制台、Culture 与编译器调试开关的互斥捕获作用域。
/// </summary>
internal sealed class ConsoleCaptureScope : IDisposable
{
    private static readonly Lock CaptureLock = new();
    private static readonly AsyncLocal<StringWriter?> CurrentOut = new();
    private static readonly AsyncLocal<StringWriter?> CurrentErr = new();
    private static readonly RoutingTextWriter OutRouter = new(isError: false);
    private static readonly RoutingTextWriter ErrRouter = new(isError: true);

    /// <summary>
    /// 把捕获写出定向到当前异步/线程上下文所属的用例；未捕获的并行线程写回基础 Console，
    /// 避免不同用例的输出串流。
    /// </summary>
    private sealed class RoutingTextWriter(bool isError) : TextWriter
    {
        public TextWriter? BaseWriter { get; set; }

        public override Encoding Encoding => Encoding.UTF8;

        private TextWriter ResolveWriter()
        {
            var capture = isError ? CurrentErr.Value : CurrentOut.Value;
            return capture ?? BaseWriter ?? TextWriter.Null;
        }

        private static void Synchronized(TextWriter writer, Action<TextWriter> write)
        {
            if (writer is StringWriter)
            {
                lock (writer)
                {
                    write(writer);
                }

                return;
            }

            write(writer);
        }

        public override void Write(char value) =>
            Synchronized(ResolveWriter(), w => w.Write(value));

        public override void Write(string? value) =>
            Synchronized(ResolveWriter(), w => w.Write(value));

        public override void Write(char[] buffer, int index, int count) =>
            Synchronized(ResolveWriter(), w => w.Write(buffer, index, count));

        public override void WriteLine() =>
            Synchronized(ResolveWriter(), w => w.WriteLine());

        public override void WriteLine(string? value) =>
            Synchronized(ResolveWriter(), w => w.WriteLine(value));

        public override void Flush() => ResolveWriter().Flush();
    }

    private readonly TextWriter _originalOut;
    private readonly TextWriter _originalErr;
    private readonly TextReader _originalIn;
    private readonly CultureInfo _originalCulture;
    private readonly CultureInfo _originalUiCulture;
    private readonly bool _originalDebugOutput;
    private readonly bool _originalTypeInferenceDebug;
    private readonly bool _originalIlVerification;
    private readonly Old8Lang.Compiler.Compiler.LogLevel _originalLogLevel;

    private readonly StringWriter _outWriter = new();
    private readonly StringWriter _errWriter = new();

    public ConsoleCaptureScope(string? standardInput)
    {
        CaptureLock.Enter();
        _originalOut = TestOutput.Out;
        _originalErr = TestOutput.Error;
        _originalIn = Console.In;
        _originalCulture = CultureInfo.CurrentCulture;
        _originalUiCulture = CultureInfo.CurrentUICulture;
        _originalDebugOutput = Old8Lang.Compiler.Compiler.DebugOutputEnabled;
        _originalTypeInferenceDebug = Old8Lang.Compiler.Compiler.TypeInferenceDebugOutput;
        _originalIlVerification = Old8Lang.Compiler.Compiler.IlVerificationEnabled;
        _originalLogLevel = Old8Lang.Compiler.Compiler.CurrentLogLevel;

        OutRouter.BaseWriter = _originalOut;
        ErrRouter.BaseWriter = _originalErr;
        TestOutput.SetOut(OutRouter);
        TestOutput.SetError(ErrRouter);
        CurrentOut.Value = _outWriter;
        CurrentErr.Value = _errWriter;
        if (standardInput is not null)
        {
            Console.SetIn(new StringReader(standardInput));
        }

        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        Old8Lang.Compiler.Compiler.DebugOutputEnabled = false;
        Old8Lang.Compiler.Compiler.TypeInferenceDebugOutput = false;
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;
        Old8Lang.Compiler.Compiler.CurrentLogLevel = Old8Lang.Compiler.Compiler.LogLevel.Error;
    }

    public string GetStdout()
    {
        lock (_outWriter)
        {
            return IsolatedTempWorkspace.NormalizeLineEndings(_outWriter.ToString());
        }
    }

    public string GetStderr()
    {
        lock (_errWriter)
        {
            return _errWriter.ToString();
        }
    }

    public void Dispose()
    {
        try
        {
            if (ReferenceEquals(CurrentOut.Value, _outWriter))
            {
                CurrentOut.Value = null;
            }
            if (ReferenceEquals(CurrentErr.Value, _errWriter))
            {
                CurrentErr.Value = null;
            }
            TestOutput.SetOut(_originalOut);
            TestOutput.SetError(_originalErr);
            Console.SetIn(_originalIn);
            OutRouter.BaseWriter = null;
            ErrRouter.BaseWriter = null;
            CultureInfo.CurrentCulture = _originalCulture;
            CultureInfo.CurrentUICulture = _originalUiCulture;
            Old8Lang.Compiler.Compiler.DebugOutputEnabled = _originalDebugOutput;
            Old8Lang.Compiler.Compiler.TypeInferenceDebugOutput = _originalTypeInferenceDebug;
            Old8Lang.Compiler.Compiler.IlVerificationEnabled = _originalIlVerification;
            Old8Lang.Compiler.Compiler.CurrentLogLevel = _originalLogLevel;
            _outWriter.Dispose();
            _errWriter.Dispose();
        }
        finally
        {
            CaptureLock.Exit();
        }
    }
}

/// <summary>
/// 进程内后端适配器基类：提供独立宿主、独立临时目录、阶段追踪与超时保护。
/// </summary>
public abstract class InProcessBackendAdapter : IBackendAdapter
{
    public abstract ExecutionMode Mode { get; }

    public ModeExecutionResult Execute(ConformanceCase caseDef)
    {
        if (caseDef.IsolationLevel == IsolationLevel.OutOfProcess)
        {
            return OutOfProcessCliAdapter.Execute(caseDef, Mode);
        }

        var stopwatch = Stopwatch.StartNew();
        using var workspace = new IsolatedTempWorkspace(caseDef.CaseId, Mode, caseDef.SupportFiles);
        var preparedSource = workspace.PrepareSource(caseDef.SourceCode);
        var virtualFilePath = Path.Combine(workspace.DirectoryPath, caseDef.FileName);

        ModeExecutionResult? capturedResult = null;

        using (var capture = new ConsoleCaptureScope(caseDef.StandardInput))
        {
            var completed = ExecuteWithTimeout(caseDef.Timeout, () =>
            {
                capturedResult = ExecuteCore(caseDef, preparedSource, virtualFilePath, workspace, capture, stopwatch);
            });

            if (!completed)
            {
                stopwatch.Stop();
                capturedResult = new ModeExecutionResult
                {
                    CaseId = caseDef.CaseId,
                    Mode = Mode,
                    Status = ExecutionStatus.Timeout,
                    ActualStage = ExecutionStage.Execute,
                    Stdout = capture.GetStdout(),
                    Stderr = capture.GetStderr(),
                    Duration = stopwatch.Elapsed,
                    Diagnostic = new ObservedDiagnostic
                    {
                        Stage = ExecutionStage.Execute,
                        ExceptionType = nameof(TimeoutException),
                        ErrorCode = "TIMEOUT",
                        Message = $"模式 {Mode} 执行超过超时限制 {caseDef.Timeout.TotalMilliseconds:F0}ms。"
                    },
                    TempDirectoryPath = workspace.DirectoryPath
                };
            }
        }

        workspace.Dispose();
        return capturedResult! with
        {
            CleanupSucceeded = workspace.CleanupSucceeded,
            TempDirectoryPath = workspace.DirectoryPath
        };
    }

    private static bool ExecuteWithTimeout(TimeSpan timeout, Action action)
    {
        Exception? unhandled = null;
        using var done = new ManualResetEventSlim(false);
        var worker = new Thread(() =>
        {
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
                action();
            }
            catch (Exception ex)
            {
                unhandled = ex;
            }
            finally
            {
                done.Set();
            }
        })
        {
            IsBackground = true,
            Name = "Old8Lang.ConformanceWorker"
        };

        worker.Start();
        if (!done.Wait(timeout))
        {
            return false;
        }

        if (unhandled is not null)
        {
            throw unhandled;
        }

        return true;
    }

    private ModeExecutionResult ExecuteCore(
        ConformanceCase caseDef,
        string preparedSource,
        string virtualFilePath,
        IsolatedTempWorkspace workspace,
        ConsoleCaptureScope capture,
        Stopwatch stopwatch)
    {
        var currentStage = ExecutionStage.Prepare;
        try
        {
            var host = IsolatedHostFactory.CreateHost();

            currentStage = ExecutionStage.Parse;
            var interpreter = host.CreateInterpreter();
            var ast = interpreter.Build(preparedSource, virtualFilePath, new PreprocessorSymbols());

            var globals = RunBackend(
                host,
                interpreter,
                ast,
                preparedSource,
                caseDef.CaseId,
                virtualFilePath,
                workspace.DirectoryPath,
                caseDef.ObservedGlobals,
                stage => currentStage = stage);

            currentStage = ExecutionStage.Observe;
            var fileSnapshots = workspace.SnapshotFiles(caseDef.ObservedFiles);
            stopwatch.Stop();

            return new ModeExecutionResult
            {
                CaseId = caseDef.CaseId,
                Mode = Mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                Stdout = capture.GetStdout(),
                Stderr = capture.GetStderr(),
                ObservedGlobals = globals,
                ObservedFiles = fileSnapshots,
                Duration = stopwatch.Elapsed
            };
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            var (status, diagnostic) = ExceptionClassifier.Classify(ex, currentStage);
            var fileSnapshots = workspace.SnapshotFiles(caseDef.ObservedFiles);

            return new ModeExecutionResult
            {
                CaseId = caseDef.CaseId,
                Mode = Mode,
                Status = status,
                ActualStage = currentStage,
                Stdout = capture.GetStdout(),
                Stderr = capture.GetStderr(),
                ObservedFiles = fileSnapshots,
                Diagnostic = diagnostic,
                Duration = stopwatch.Elapsed
            };
        }
    }

    protected abstract Dictionary<string, ObservedValue> RunBackend(
        Old8Host host,
        LangInterpreter interpreter,
        BlockStatement ast,
        string sourceCode,
        string caseId,
        string virtualFilePath,
        string workspaceDirectory,
        IReadOnlyList<string> observedGlobals,
        Action<ExecutionStage> setStage);

    protected static Dictionary<string, ObservedValue> ReadInterpreterGlobals(
        LangInterpreter interpreter,
        IReadOnlyList<string> observedGlobals)
    {
        Dictionary<string, ObservedValue> result = new(StringComparer.Ordinal);
        foreach (var name in observedGlobals)
        {
            var langVal = interpreter.Manager.GetValue(new LangId(name));
            if (langVal is not null)
            {
                result[name] = ObservedValueConverter.FromLangValue(langVal);
            }
        }

        return result;
    }
}

/// <summary>解释器模式 (-f) 适配器。</summary>
public sealed class InterpreterAdapter : InProcessBackendAdapter
{
    public override ExecutionMode Mode => ExecutionMode.Interpreter;

    protected override Dictionary<string, ObservedValue> RunBackend(
        Old8Host host,
        LangInterpreter interpreter,
        BlockStatement ast,
        string sourceCode,
        string caseId,
        string virtualFilePath,
        string workspaceDirectory,
        IReadOnlyList<string> observedGlobals,
        Action<ExecutionStage> setStage)
    {
        setStage(ExecutionStage.Execute);
        ast.Run(interpreter.Manager);
        return ReadInterpreterGlobals(interpreter, observedGlobals);
    }
}

/// <summary>IL 编译模式 (-il) 适配器。</summary>
public sealed class IlAdapter : InProcessBackendAdapter
{
    public override ExecutionMode Mode => ExecutionMode.Il;

    protected override Dictionary<string, ObservedValue> RunBackend(
        Old8Host host,
        LangInterpreter interpreter,
        BlockStatement ast,
        string sourceCode,
        string caseId,
        string virtualFilePath,
        string workspaceDirectory,
        IReadOnlyList<string> observedGlobals,
        Action<ExecutionStage> setStage)
    {
        setStage(ExecutionStage.Compile);
        var compiled = Old8Lang.Compiler.Compiler.Compile(ast, virtualFilePath, interpreter);

        setStage(ExecutionStage.Execute);
        compiled();
        var globals = ReadInterpreterGlobals(interpreter, observedGlobals);

        // 每条可持久化编译的 IL 契约用例执行后都走 ECMA-335 全方法校验（含未执行分支、
        // 类方法、闭包与状态机）；已登记的持久化编译器缺口按精确 CaseId 跳过。
        if (!PersistedIlVerificationGaps.ShouldSkip(caseId))
        {
            var verifyHost = IsolatedHostFactory.CreateHost();
            var verification = Old8Lang.Compiler.Verification.EcmaIlVerificationService.Verify(
                verifyHost.CreateInterpreter(), sourceCode, virtualFilePath);
            if (!verification.IsValid)
            {
                throw new CompilerException(
                    $"IL_VERIFICATION_FAILED: {verification.ErrorSummary}",
                    new Old8Lang.SourcePosition(1, 1));
            }
        }

        return globals;
    }
}

/// <summary>虚拟机直接执行模式 (-vm) 适配器。</summary>
public sealed class VmAdapter : InProcessBackendAdapter
{
    private readonly bool _roundTripBytecode;

    public VmAdapter(bool roundTripBytecode = false)
    {
        _roundTripBytecode = roundTripBytecode;
    }

    public override ExecutionMode Mode => _roundTripBytecode ? ExecutionMode.VmRoundTrip : ExecutionMode.Vm;

    protected override Dictionary<string, ObservedValue> RunBackend(
        Old8Host host,
        LangInterpreter interpreter,
        BlockStatement ast,
        string sourceCode,
        string caseId,
        string virtualFilePath,
        string workspaceDirectory,
        IReadOnlyList<string> observedGlobals,
        Action<ExecutionStage> setStage)
    {
        setStage(ExecutionStage.Compile);
        var compiler = host.CreateBytecodeCompiler();
        compiler.SourceFilePath = virtualFilePath;
        compiler.Interpreter = interpreter;
        var bytecode = compiler.Compile(ast);

        if (_roundTripBytecode)
        {
            using var ms = new MemoryStream();
            using (var writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
            {
                bytecode.WriteTo(writer);
            }

            ms.Position = 0;
            using var reader = new BinaryReader(ms, Encoding.UTF8, leaveOpen: false);
            bytecode = BytecodeFile.ReadFrom(reader);
        }

        setStage(ExecutionStage.Execute);
        var vm = host.CreateVirtualMachine(bytecode, workspaceDirectory);
        vm.Execute();

        Dictionary<string, ObservedValue> result = new(StringComparer.Ordinal);
        foreach (var name in observedGlobals)
        {
            var allGlobals = vm.GetGlobalVariables();
            if (allGlobals.TryGetValue(name, out var val))
            {
                result[name] = ObservedValueConverter.FromVmObject(val);
            }
        }

        return result;
    }
}

/// <summary>
/// 独立子进程 CLI 执行器：用于死循环、栈溢出等崩溃风险用例，超时强制杀死整棵进程树。
/// </summary>
public static class OutOfProcessCliAdapter
{
    public static ModeExecutionResult Execute(ConformanceCase caseDef, ExecutionMode mode)
    {
        var stopwatch = Stopwatch.StartNew();
        using var workspace = new IsolatedTempWorkspace(caseDef.CaseId, mode, caseDef.SupportFiles);
        var preparedSource = workspace.PrepareSource(caseDef.SourceCode);
        var entryPath = Path.Combine(workspace.DirectoryPath, caseDef.FileName);
        var entryDirectory = Path.GetDirectoryName(entryPath);
        if (!string.IsNullOrEmpty(entryDirectory))
        {
            Directory.CreateDirectory(entryDirectory);
        }

        File.WriteAllText(entryPath, preparedSource, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var appDll = LocateAppAssembly();
        var modeFlag = mode switch
        {
            ExecutionMode.Interpreter => "-f",
            ExecutionMode.Il => "-il",
            ExecutionMode.Vm or ExecutionMode.VmRoundTrip => "-vm",
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };

        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"\"{appDll}\" {modeFlag} \"{entryPath}\"",
            WorkingDirectory = workspace.DirectoryPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = caseDef.StandardInput is not null,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = startInfo };
        var stdoutBuilder = new StringBuilder();
        var stderrBuilder = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) stdoutBuilder.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderrBuilder.AppendLine(e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        if (caseDef.StandardInput is not null)
        {
            process.StandardInput.Write(caseDef.StandardInput);
            process.StandardInput.Close();
        }

        var exited = process.WaitForExit((int)Math.Ceiling(caseDef.Timeout.TotalMilliseconds));
        if (!exited)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // 进程可能恰好退出
            }

            stopwatch.Stop();
            var filesOnTimeout = workspace.SnapshotFiles(caseDef.ObservedFiles);
            workspace.Dispose();

            return new ModeExecutionResult
            {
                CaseId = caseDef.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Timeout,
                ActualStage = ExecutionStage.Execute,
                Stdout = NormalizeCliStdout(stdoutBuilder.ToString()),
                Stderr = stderrBuilder.ToString(),
                ObservedFiles = filesOnTimeout,
                Duration = stopwatch.Elapsed,
                Diagnostic = new ObservedDiagnostic
                {
                    Stage = ExecutionStage.Execute,
                    ExceptionType = nameof(TimeoutException),
                    ErrorCode = "TIMEOUT",
                    Message = $"子进程执行超时（>{caseDef.Timeout.TotalMilliseconds:F0}ms），已强制终止进程树。"
                },
                CleanupSucceeded = workspace.CleanupSucceeded,
                TempDirectoryPath = workspace.DirectoryPath
            };
        }

        // 确保异步 stdout/stderr 缓冲刷新完成
        process.WaitForExit();
        stopwatch.Stop();

        var stdout = NormalizeCliStdout(stdoutBuilder.ToString());
        var stderr = stderrBuilder.ToString();
        var fileSnapshots = workspace.SnapshotFiles(caseDef.ObservedFiles);
        workspace.Dispose();

        var exitCode = process.ExitCode;
        if (exitCode == 0)
        {
            return new ModeExecutionResult
            {
                CaseId = caseDef.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                Stdout = stdout,
                Stderr = stderr,
                ObservedFiles = fileSnapshots,
                Duration = stopwatch.Elapsed,
                CleanupSucceeded = workspace.CleanupSucceeded,
                TempDirectoryPath = workspace.DirectoryPath
            };
        }

        // 信号终止（Unix exitCode >= 128，如 SIGSEGV=139, SIGABRT=134）或负数退出码视为进程崩溃
        var isCrash = exitCode >= 128 || exitCode < 0 ||
                      stderr.Contains("Stack overflow", StringComparison.OrdinalIgnoreCase) ||
                      stderr.Contains("Fatal error", StringComparison.OrdinalIgnoreCase);

        return new ModeExecutionResult
        {
            CaseId = caseDef.CaseId,
            Mode = mode,
            Status = isCrash ? ExecutionStatus.Crashed : ExecutionStatus.LanguageError,
            ActualStage = ExecutionStage.Execute,
            Stdout = stdout,
            Stderr = stderr,
            ObservedFiles = fileSnapshots,
            Duration = stopwatch.Elapsed,
            Diagnostic = new ObservedDiagnostic
            {
                Stage = ExecutionStage.Execute,
                ExceptionType = isCrash ? "ProcessCrash" : "CliNonZeroExit",
                ErrorCode = isCrash ? $"EXIT_{exitCode}" : null,
                Message = string.IsNullOrWhiteSpace(stderr) ? stdout.Trim() : stderr.Trim()
            },
            CleanupSucceeded = workspace.CleanupSucceeded,
            TempDirectoryPath = workspace.DirectoryPath
        };
    }

    /// <summary>
    /// 与 TestFiles/Conformance/run_conformance_tests.py 的 normalize_stdout 保持同一契约：
    /// 去除 ANSI 颜色、[编译信息] 行与 “------/Parser Build Time” 起的构建横幅。
    /// </summary>
    internal static string NormalizeCliStdout(string raw)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(raw, "\x1b\\[[0-9;]*m", "");
        var lines = IsolatedTempWorkspace.NormalizeLineEndings(text).Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }
        var kept = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.StartsWith("[编译信息]", StringComparison.Ordinal))
            {
                continue;
            }

            if (System.Text.RegularExpressions.Regex.IsMatch(line, "^-{10,}\\s*$") &&
                i + 1 < lines.Count && lines[i + 1].StartsWith("Parser Build Time", StringComparison.Ordinal))
            {
                break;
            }

            kept.Add(line);
        }

        return string.Join("\n", kept) + (kept.Count > 0 ? "\n" : "");
    }

    private static string LocateAppAssembly() => BuildArtifactLocator.AppAssemblyPath;
}
