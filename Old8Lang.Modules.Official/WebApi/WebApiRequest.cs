using System.Text.Json;
using Old8Lang.Error;
using Old8Lang.NetLib;

namespace Old8Lang.Modules.Official;

/// <summary>
/// HTTP 请求错误异常（在请求处理过程中向客户端返回明确的 4xx 状态码）
/// </summary>
internal sealed class WebApiHttpStatusException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

/// <summary>
/// 暴露给 Old8Lang 路由回调的安全请求对象（仅包含当次请求数据，不含底层连接或宿主对象）
/// </summary>
public sealed class WebApiRequest
{
    private readonly WebApiRequestSnapshot _snapshot;
    private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);

    internal WebApiRequest(WebApiRequestSnapshot snapshot)
    {
        _snapshot = snapshot;
    }

    public string Method => _snapshot.Method;
    public string Path => _snapshot.Path;
    public string ContentType => _snapshot.ContentType;
    public string Body => _snapshot.BodyText;

    /// <summary>
    /// 读取路径参数；路由没有声明该参数时报错
    /// </summary>
    public string Param(string name) => _snapshot.RouteParameters.TryGetValue(name, out var value)
        ? value
        : throw new HostArgumentException($"路由没有声明路径参数 '{name}'。", nameof(name));

    /// <summary>
    /// 读取查询参数；不存在时返回 null，同名参数取第一个
    /// </summary>
    public string? Query(string name) => _snapshot.Query.GetValueOrDefault(name);

    /// <summary>
    /// 读取请求头，名称不区分大小写；不存在时返回 null
    /// </summary>
    public string? Header(string name) => _snapshot.Headers.GetValueOrDefault(name);

    /// <summary>
    /// 保存只在本次请求内有效的数据，供后续处理函数读取
    /// </summary>
    public void Set(string name, object? value) => _items[name] = value;

    /// <summary>
    /// 读取本次请求内保存的数据；不存在时返回 null
    /// </summary>
    public object? Get(string name) => _items.GetValueOrDefault(name);

    /// <summary>
    /// 解析 JSON 对象请求体为字典（经 NativeAnyLangValue.ObjToValue 转为 Old8Lang 字典；非 JSON 媒体类型返回 415，空体/非法 JSON/非对象返回 400）
    /// </summary>
    public Dictionary<string, object?> Json()
    {
        if (!IsJsonMediaType(_snapshot.ContentType))
        {
            throw FailHttp(415, "Unsupported Media Type: expected application/json");
        }

        if (string.IsNullOrWhiteSpace(_snapshot.BodyText))
        {
            throw FailHttp(400, "Bad Request: empty JSON body");
        }

        try
        {
            using var doc = JsonDocument.Parse(_snapshot.BodyText);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw FailHttp(400, "Bad Request: JSON body must be an object");
            }

            return (Dictionary<string, object?>)ConvertJsonElementToClr(doc.RootElement, 0)!;
        }
        catch (JsonException)
        {
            throw FailHttp(400, "Bad Request: invalid JSON syntax");
        }
    }

    private static WebApiHttpStatusException FailHttp(int statusCode, string message)
        => new(statusCode, message);

    internal static bool IsJsonMediaType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var parts = contentType.Split(';', StringSplitOptions.TrimEntries);
        var mediaType = parts[0];
        var slashIndex = mediaType.IndexOf('/');
        if (slashIndex <= 0 || slashIndex == mediaType.Length - 1 || mediaType.IndexOf('/', slashIndex + 1) >= 0)
        {
            return false;
        }

        var subtype = mediaType[(slashIndex + 1)..];
        if (!mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) &&
            !(subtype.Length > 5 && subtype.EndsWith("+json", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        // 若携带 charset 参数，只允许合法非空 charset
        foreach (var param in parts.Skip(1))
        {
            if (string.IsNullOrEmpty(param)) continue;
            var kv = param.Split('=', 2, StringSplitOptions.TrimEntries);
            if (kv.Length != 2 || string.IsNullOrEmpty(kv[0]) || string.IsNullOrEmpty(kv[1]))
            {
                return false;
            }
        }

        return true;
    }

    private object? ConvertJsonElementToClr(JsonElement element, int depth)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                if (depth >= 32)
                {
                    throw FailHttp(400, "Bad Request: JSON nesting depth exceeded");
                }

                var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var prop in element.EnumerateObject())
                {
                    dict[prop.Name] = ConvertJsonElementToClr(prop.Value, depth + 1);
                }
                return dict;

            case JsonValueKind.Array:
                if (depth >= 32)
                {
                    throw FailHttp(400, "Bad Request: JSON nesting depth exceeded");
                }

                var items = new List<object?>();
                foreach (var item in element.EnumerateArray())
                {
                    items.Add(ConvertJsonElementToClr(item, depth + 1));
                }
                return items;

            case JsonValueKind.String:
                return element.GetString() ?? string.Empty;

            case JsonValueKind.Number:
                if (element.TryGetInt32(out var intVal))
                {
                    return intVal;
                }
                return element.GetDouble();

            case JsonValueKind.True:
                return true;

            case JsonValueKind.False:
                return false;

            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
            default:
                return null;
        }
    }
}
