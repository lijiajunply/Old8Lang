namespace Old8Lang.Tooling.Protocol;

/// <summary>
/// 语言服务器与 DSL 插件进程之间的消息：每行一个 JSON，请求与响应按 <c>Id</c> 对应
/// </summary>
public static class DslHostProtocol
{
    /// <summary>以插件进程方式启动语言服务器可执行文件的参数</summary>
    public const string HostArgument = "--dsl-host";

    public const string LoadMethod = "load";
    public const string AnalyzeMethod = "analyze";
    public const string CompleteMethod = "complete";
    public const string HoverMethod = "hover";
    public const string TokenizeMethod = "tokenize";

    /// <summary>取消 <c>Id</c> 指定的请求；没有单独的响应</summary>
    public const string CancelMethod = "cancel";

    /// <summary>一个响应允许的最大字符数</summary>
    public const int MaxResponseLength = 4 * 1024 * 1024;
}

public sealed record DslHostRequest(
    int Id,
    string Method,
    IReadOnlyList<DslHostPluginDto>? Plugins = null,
    IReadOnlyList<string>? PackageRoots = null,
    DslHostDocumentDto? Document = null,
    DslHostPointDto? Position = null);

/// <param name="Error">请求失败的原因；插件本身抛出异常时也在这里</param>
public sealed record DslHostResponse(
    int Id,
    string? Error = null,
    IReadOnlyList<DslHostPluginStatusDto>? Plugins = null,
    IReadOnlyList<DslHostDiagnosticDto>? Diagnostics = null,
    IReadOnlyList<DslHostCompletionDto>? Completions = null,
    string? Hover = null,
    IReadOnlyList<DslHostTokenDto>? Tokens = null);

public sealed record DslHostPluginDto(string PackageId, string Version, string EntryAssembly, string EntryType);

/// <param name="Error">加载失败的原因，成功时为空</param>
public sealed record DslHostPluginStatusDto(
    string PackageId,
    IReadOnlyList<string> DslIds,
    bool SupportsEditing,
    string? Error = null);

public sealed record DslHostDocumentDto(string DslId, string Text, string SourceFile, string SourceDirectory);

/// <summary>正文内位置：行从 1 开始，列从 0 开始</summary>
public sealed record DslHostPointDto(int Line, int Column);

/// <param name="Severity">与 LSP 相同：1 错误、2 警告、3 信息、4 提示</param>
public sealed record DslHostDiagnosticDto(
    string Code,
    string Message,
    int Severity,
    DslHostPointDto Start,
    DslHostPointDto? End = null);

public sealed record DslHostCompletionDto(string Label, string? InsertText, string? Detail, string? Documentation);

public sealed record DslHostTokenDto(int Line, int Column, int Length, string Kind);
