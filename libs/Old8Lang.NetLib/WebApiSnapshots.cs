using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;

namespace Old8Lang.NetLib;

/// <summary>
/// 传输无关的 HTTP 请求快照（仅包含当次请求数据，不暴露底层网络连接或宿主对象）
/// </summary>
public sealed record WebApiRequestSnapshot(
    string Method,
    string Path,
    string ContentType,
    string BodyText,
    IReadOnlyDictionary<string, string> Headers)
{
    /// <summary>
    /// 路径参数（已解码）
    /// </summary>
    public IReadOnlyDictionary<string, string> RouteParameters { get; init; } =
        ReadOnlyDictionary<string, string>.Empty;

    /// <summary>
    /// 查询参数（已解码，同名参数保留第一个）
    /// </summary>
    public IReadOnlyDictionary<string, string> Query { get; init; } =
        ReadOnlyDictionary<string, string>.Empty;
}

/// <summary>
/// 传输无关的 HTTP 响应快照
/// </summary>
public sealed record WebApiResponseSnapshot(
    int StatusCode,
    string? ContentType,
    byte[] BodyBytes,
    string? AllowHeader = null)
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>
    /// 附加响应头；同名头可以出现多次
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = [];

    public static WebApiResponseSnapshot PlainText(string text, int statusCode = 200) =>
        new(statusCode, "text/plain; charset=utf-8", Utf8NoBom.GetBytes(text));

    public static WebApiResponseSnapshot Json(string json, int statusCode = 200) =>
        new(statusCode, "application/json; charset=utf-8", Utf8NoBom.GetBytes(json));

    public static WebApiResponseSnapshot JsonError(int statusCode, string message, string? allowHeader = null) =>
        new(statusCode, "application/json; charset=utf-8",
            Utf8NoBom.GetBytes(JsonSerializer.Serialize(new { error = message })),
            allowHeader);

    public static WebApiResponseSnapshot NoContent() =>
        new(204, null, []);
}
