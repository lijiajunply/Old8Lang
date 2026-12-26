using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Compiler;

/// <summary>IL 编译器日志级别。</summary>
public enum CompilerLogLevel
{
    Error,
    Warning,
    Info,
    Debug
}

/// <summary>
/// 不可变编译配置：默认静默（不向标准输出混入 [编译信息]），并允许宿主绑定诊断输出。
/// </summary>
public sealed record CompilationOptions(
    bool VerifyIl = true,
    bool DebugOutput = false,
    CompilerLogLevel LogLevel = CompilerLogLevel.Error,
    TextWriter? DiagnosticWriter = null,
    IlEngineKind? Engine = null,
    bool UseCache = true,
    bool UseDiskCache = true,
    bool EnableTypedLowering = true);
