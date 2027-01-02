namespace Old8Lang.Playground.Core;

/// <summary>一次运行的最终状态。</summary>
public enum PlaygroundStatus
{
    /// <summary>程序正常结束。</summary>
    Succeeded,

    /// <summary>程序未通过执行前检查，一行都没有执行。</summary>
    Rejected,

    /// <summary>程序已开始执行，中途因错误结束。</summary>
    Failed,
}

/// <summary>诊断的严重程度。</summary>
public enum PlaygroundSeverity
{
    Error,
    Warning,
}

/// <summary>
/// 一条面向使用者的诊断，不含终端颜色码。
/// </summary>
/// <param name="Severity">严重程度。</param>
/// <param name="Code">错误码。</param>
/// <param name="Message">说明。</param>
/// <param name="Line">行号，从 1 开始；0 表示位置未知。</param>
/// <param name="Column">列号，相对行首从 0 开始，与 <see cref="SourcePosition"/> 一致。</param>
/// <param name="Suggestion">修改建议。</param>
public sealed record PlaygroundDiagnostic(
    PlaygroundSeverity Severity,
    string Code,
    string Message,
    int Line,
    int Column,
    string? Suggestion = null);

/// <summary>
/// 一次运行的结果。程序输出通过运行时的回调交付，不在这里重复。
/// </summary>
/// <param name="Status">最终状态。</param>
/// <param name="Diagnostics">按源码位置排列的诊断。</param>
/// <param name="ElapsedMilliseconds">从解析到结束的总耗时。</param>
/// <param name="RecursionLimitReached">运行结束后是否因触发递归保护而需要重建 Worker。</param>
public sealed record PlaygroundResult(
    PlaygroundStatus Status,
    IReadOnlyList<PlaygroundDiagnostic> Diagnostics,
    double ElapsedMilliseconds,
    bool RecursionLimitReached = false);

/// <summary>Playground 自身产生的错误码。</summary>
public static class PlaygroundErrorCodes
{
    /// <summary>使用了浏览器中不支持的能力。</summary>
    public const string Unsupported = "PLAYGROUND_UNSUPPORTED";

    /// <summary>代码超过长度上限。</summary>
    public const string SourceTooLong = "PLAYGROUND_SOURCE_TOO_LONG";

    /// <summary>非语言错误导致的失败。</summary>
    public const string Internal = "PLAYGROUND_INTERNAL_ERROR";

    /// <summary>.o8c 字节码文件无效、损坏或超过安全上限。</summary>
    public const string InvalidBytecode = "INVALID_BYTECODE";
}
