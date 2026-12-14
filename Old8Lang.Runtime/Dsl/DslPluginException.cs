namespace Old8Lang.Runtime.Dsl;

/// <summary>
/// 插件主动报告的失败：位置先相对正文（或导入文件）给出，由运行时映射到宿主源文件。
/// </summary>
public class DslPluginException : Exception
{
    /// <summary>错误码。</summary>
    public string Code { get; }

    /// <summary>正文内行号（1 起始）；为空时使用正文起始位置。</summary>
    public int? BodyLine { get; }

    /// <summary>正文内列号（0 起始，相对 <see cref="BodyLine"/> 行首）。</summary>
    public int? BodyColumn { get; }

    /// <summary>关联文件（例如插件读取的导入文件）。</summary>
    public string? RelatedFile { get; }

    /// <summary>关联文件内行号（1 起始）。</summary>
    public int? RelatedLine { get; }

    /// <summary>关联文件内列号（0 起始）。</summary>
    public int? RelatedColumn { get; }

    /// <summary>创建只带消息的插件异常。</summary>
    public DslPluginException(string code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>创建带正文位置与关联位置的插件异常。</summary>
    public DslPluginException(
        string code,
        string message,
        int? bodyLine,
        int? bodyColumn,
        string? relatedFile = null,
        int? relatedLine = null,
        int? relatedColumn = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
        BodyLine = bodyLine;
        BodyColumn = bodyColumn;
        RelatedFile = relatedFile;
        RelatedLine = relatedLine;
        RelatedColumn = relatedColumn;
    }
}

/// <summary>
/// 宿主层面的 DSL 错误：携带统一诊断并保留插件原始异常链。
/// </summary>
public sealed class DslError : Error.Old8Exception
{
    /// <summary>找不到 DSL 对应插件。</summary>
    public const string PluginNotFound = "DSL_PLUGIN_NOT_FOUND";

    /// <summary>插件执行失败。</summary>
    public const string ExecutionFailed = "DSL_EXECUTION_FAILED";

    /// <summary>宿主上下文缺失。</summary>
    public const string HostContextMissing = "DSL_HOST_CONTEXT_MISSING";

    /// <summary>插件返回值无效。</summary>
    public const string InvalidResult = "DSL_INVALID_RESULT";

    /// <summary>统一诊断。</summary>
    public DslDiagnostic Diagnostic { get; }

    /// <summary>创建 DSL 错误。</summary>
    public DslError(DslDiagnostic diagnostic)
        : base(
            diagnostic.Code,
            diagnostic.Message,
            diagnostic.Position,
            node: null,
            suggestion: null,
            sourceContext: null,
            requestId: null,
            innerException: diagnostic.OriginalException)
    {
        Diagnostic = diagnostic;
    }
}
