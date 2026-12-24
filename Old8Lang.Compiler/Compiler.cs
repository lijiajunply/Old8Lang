using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Runtime.Options;
using Old8Lang.Semantic;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler;

/// <summary>
/// Old8Lang 编译器入口：将 AST 转译为 C# 14 并由 Roslyn 编译执行。
/// </summary>
public static class Compiler
{
    /// <summary>调试输出开关，默认为关闭。</summary>
    public static bool DebugOutputEnabled
    {
        get => IlCompilerOptions.DebugOutputEnabled;
        set => IlCompilerOptions.DebugOutputEnabled = value;
    }

    /// <summary>IL 代码验证开关，默认为开启。</summary>
    public static bool IlVerificationEnabled
    {
        get => IlCompilerOptions.IlVerificationEnabled;
        set => IlCompilerOptions.IlVerificationEnabled = value;
    }

    /// <summary>启用异步状态机 await 编译。</summary>
    public static bool EnableAsyncStateMachineAwait
    {
        get => IlCompilerOptions.EnableAsyncStateMachineAwait;
        set => IlCompilerOptions.EnableAsyncStateMachineAwait = value;
    }

    /// <summary>日志级别枚举。</summary>
    public enum LogLevel
    {
        Error,
        Warning,
        Info,
        Debug
    }

    private static readonly AsyncLocal<int?> CurrentLogLevelState = new();
    private static readonly AsyncLocal<CompilationOptions?> ActiveOptions = new();

    public static LogLevel CurrentLogLevel
    {
        get => (LogLevel)(CurrentLogLevelState.Value ?? (int)LogLevel.Error);
        set => CurrentLogLevelState.Value = (int)value;
    }

    private static bool EffectiveDebugOutput => ActiveOptions.Value?.DebugOutput ?? DebugOutputEnabled;

    internal static bool EffectiveIlVerification => ActiveOptions.Value?.VerifyIl ?? IlVerificationEnabled;

    internal static LogLevel EffectiveLogLevel => ActiveOptions.Value is { } options
        ? options.LogLevel switch
        {
            CompilerLogLevel.Warning => LogLevel.Warning,
            CompilerLogLevel.Info => LogLevel.Info,
            CompilerLogLevel.Debug => LogLevel.Debug,
            _ => LogLevel.Error
        }
        : CurrentLogLevel;

    private static IDisposable PushCompilationOptions(CompilationOptions options)
    {
        var previous = ActiveOptions.Value;
        var previousTypedLowering = IlCompilerOptions.TypedLoweringEnabled;
        ActiveOptions.Value = options;
        IlCompilerOptions.TypedLoweringEnabled = previousTypedLowering && options.EnableTypedLowering;
        return new CompilationOptionsScope(() =>
        {
            ActiveOptions.Value = previous;
            IlCompilerOptions.TypedLoweringEnabled = previousTypedLowering;
        });
    }

    private sealed class CompilationOptionsScope(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    /// <summary>获取或设置类型推断配置。</summary>
    public static TypeInferenceConfig TypeInferenceConfig => TypeInferenceConfig.Instance;

    /// <summary>启用或禁用渐进式类型推断（默认：true）。</summary>
    public static bool EnableTypeInference
    {
        get => TypeInferenceConfig.EnableTypeInference;
        set => TypeInferenceConfig.EnableTypeInference = value;
    }

    /// <summary>启用或禁用类型推断调试输出（默认：禁用）。</summary>
    public static bool TypeInferenceDebugOutput
    {
        get => TypeInferenceConfig.DebugOutput;
        set => TypeInferenceConfig.DebugOutput = value;
    }

    /// <summary>条件输出调试信息。</summary>
    internal static void Log(string message, LogLevel level = LogLevel.Info)
    {
        if (!EffectiveDebugOutput && level > LogLevel.Info)
            return;
        if (level > EffectiveLogLevel)
            return;

        var levelPrefix = level switch
        {
            LogLevel.Error => "[编译错误]",
            LogLevel.Warning => "[编译警告]",
            LogLevel.Info => "[编译信息]",
            LogLevel.Debug => "[编译调试]",
            _ => "[编译日志]"
        };

        if (level == LogLevel.Error)
            ExecutionOutput.ErrorWriteLine($"{levelPrefix} {message}");
        else
            ExecutionOutput.WriteLine($"{levelPrefix} {message}");
    }

    /// <summary>条件输出格式化调试信息。</summary>
    internal static void LogFormat(string format, LogLevel level = LogLevel.Info, params object[] args)
    {
        if (!EffectiveDebugOutput && level > LogLevel.Info)
            return;
        if (level > EffectiveLogLevel)
            return;

        var levelPrefix = level switch
        {
            LogLevel.Error => "[编译错误]",
            LogLevel.Warning => "[编译警告]",
            LogLevel.Info => "[编译信息]",
            LogLevel.Debug => "[编译调试]",
            _ => "[编译日志]"
        };

        var message = string.Format(format, args);
        if (level == LogLevel.Error)
            ExecutionOutput.ErrorWriteLine($"{levelPrefix} {message}");
        else
            ExecutionOutput.WriteLine($"{levelPrefix} {message}");
    }

    /// <summary>将抽象语法树编译为可执行的委托。</summary>
    public static Action Compile(BlockStatement statement, string path, ILangInterpreter i)
    {
        return Compile(statement, path, i, new CompilationOptions(), debugMap: null);
    }

    /// <summary>按实例级配置编译 AST（默认静默，不污染 stdout）。</summary>
    public static Action Compile(BlockStatement statement, string path, ILangInterpreter i, CompilationOptions options)
    {
        return Compile(statement, path, i, options, debugMap: null);
    }

    /// <summary>按实例级配置编译 AST，并记录可选语句位置映射。</summary>
    public static Action Compile(
        BlockStatement statement,
        string path,
        ILangInterpreter i,
        CompilationOptions options,
        IlDebugMap? debugMap)
    {
        ArgumentNullException.ThrowIfNull(options);
        using var writerScope = options.DiagnosticWriter is null
            ? null
            : ExecutionOutput.PushOut(options.DiagnosticWriter);
        using var errorScope = options.DiagnosticWriter is null
            ? null
            : ExecutionOutput.PushError(options.DiagnosticWriter);
        using var optionScope = PushCompilationOptions(options);
        return Compile(statement, path, i, debugMap);
    }

    /// <summary>将抽象语法树编译为可执行的委托，并记录语句级位置映射。</summary>
    public static Action Compile(BlockStatement statement, string path, ILangInterpreter i, IlDebugMap? debugMap)
    {
        var previousMap = IlDebugMap.SetCurrent(debugMap);
        var previousSourceProvider = Old8Exception.CurrentSourceContextProvider;
        if (i is ISourceContextProvider sourceContextProvider)
        {
            Old8Exception.CurrentSourceContextProvider = sourceContextProvider;
        }

        try
        {
            Runtime.Contracts.ContractProgramValidator.ValidateProgram(statement, path);
            var effectiveOptions = ActiveOptions.Value ?? new CompilationOptions();
            try
            {
                return RoslynIlCompiler.CompileInMemory(statement, path, i, effectiveOptions, debugMap);
            }
            catch (Exception ex)
            {
                LogCompilationFailure(ex, path);
                throw;
            }
        }
        finally
        {
            Old8Exception.CurrentSourceContextProvider = previousSourceProvider;
            IlDebugMap.SetCurrent(previousMap);
        }
    }

    /// <summary>解析当前应使用的 IL 后端引擎（唯一引擎为 RoslynCSharp）。</summary>
    public static IlEngineKind ResolveIlEngine(CompilationOptions? options = null)
    {
        _ = options;
        _ = Environment.GetEnvironmentVariable("O8_IL_ENGINE");
        return IlEngineKind.RoslynCSharp;
    }

    /// <summary>默认 IL 引擎（RoslynCSharp）。</summary>
    public static IlEngineKind DefaultIlEngine { get; set; } = IlEngineKind.RoslynCSharp;

    /// <summary>编译整个源文件路径对应的程序入口。</summary>
    public static Action Compile(string path, ILangInterpreter i)
    {
        LogFormat("开始编译文件: {0}", LogLevel.Debug, path);
        try
        {
            Log("解析代码", LogLevel.Debug);
            var statement = i.Build(Apis.FromFile(path), path);
            Log("解析完成", LogLevel.Debug);
            return Compile(statement, path, i);
        }
        catch (Exception ex)
        {
            LogCompilationFailure(ex, path);
            throw;
        }
    }

    internal static void LogCompilationFailure(Exception ex, string path)
    {
        LogFormat("\n{0}", LogLevel.Error, path);
        LogFormat("错误类型: {0}", LogLevel.Error, ex.GetType().Name);
        LogFormat("错误信息: {0}", LogLevel.Error, ex.Message);
        if (EffectiveLogLevel >= LogLevel.Debug && ex.StackTrace is not null)
        {
            LogFormat("堆栈跟踪: {0}", LogLevel.Error, ex.StackTrace);
        }
    }

    /// <summary>应用文件头指令到 IL 编译选项。</summary>
    public static void ApplyHeaderDirectives(FileHeaderDirectives directives)
    {
        IlCompilerOptions.ApplyHeaderDirectives(directives);
        if (directives.HasDirective("optimize"))
        {
            var optimizeLevel = directives.GetIntDirective("optimize");
            LogFormat("优化级别设置为: {0}", LogLevel.Info, optimizeLevel);
        }
    }
}
