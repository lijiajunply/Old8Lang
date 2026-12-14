using System.Text.Json;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;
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
    internal (int StatusCode, string Message)? LastHttpError { get; private set; }

    internal WebApiRequest(WebApiRequestSnapshot snapshot)
    {
        _snapshot = snapshot;
    }

    public string Method => _snapshot.Method;
    public string Path => _snapshot.Path;
    public string ContentType => _snapshot.ContentType;
    public string Body => _snapshot.BodyText;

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
        catch (WebApiHttpStatusException)
        {
            throw;
        }
        catch (JsonException)
        {
            throw FailHttp(400, "Bad Request: invalid JSON syntax");
        }
    }

    private WebApiHttpStatusException FailHttp(int statusCode, string message)
    {
        LastHttpError = (statusCode, message);
        return new WebApiHttpStatusException(statusCode, message);
    }

    internal static bool IsJsonMediaType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var parts = contentType.Split(';', StringSplitOptions.TrimEntries);
        var mediaType = parts[0];
        if (!mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) &&
            !mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase))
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

    private static object? ConvertJsonElementToClr(JsonElement element, int depth)
    {
        if (depth > 32)
        {
            throw new WebApiHttpStatusException(400, "Bad Request: JSON nesting depth exceeded");
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var prop in element.EnumerateObject())
                {
                    dict[prop.Name] = ConvertJsonElementToClr(prop.Value, depth + 1);
                }
                return dict;

            case JsonValueKind.Array:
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

/// <summary>
/// Old8Lang Net 模块导出的 WebAPI 服务端对象（Net.WebApiServer）
/// </summary>
public sealed class WebApiServer : IDisposable
{
    private const int MaxSerializationDepth = 32;
    private readonly WebApiHttpServer _server;

    public WebApiServer()
    {
        _server = new WebApiHttpServer();
    }

    public WebApiServer(int maxQueueSize)
    {
        _server = new WebApiHttpServer(maxQueueSize);
    }

    /// <summary>
    /// 注册 GET 路由
    /// </summary>
    public void Get(string path, object handler) => Register("GET", path, handler);

    /// <summary>
    /// 注册 POST 路由
    /// </summary>
    public void Post(string path, object handler) => Register("POST", path, handler);

    /// <summary>
    /// 启动监听并阻塞处理请求，支持 Ctrl+C 优雅停止与端口释放
    /// </summary>
    public void Run(string host, int port)
    {
        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), $"端口 {port} 无效，必须在 1..65535 之间。");
        }

        ConsoleCancelEventHandler cancelHandler = (_, e) =>
        {
            e.Cancel = true;
            Stop();
        };

        Console.CancelKeyPress += cancelHandler;
        try
        {
            _server.Run(host, port, onStarted: () =>
            {
                Console.WriteLine($"WebApiServer listening on http://{host}:{port}");
            });
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }

    /// <summary>
    /// 停止服务并释放监听端口（可重复调用）
    /// </summary>
    public void Stop() => _server.Stop();

    public void Dispose() => _server.Dispose();

    private void Register(string method, string path, object handler)
    {
        if (handler is not FuncLangValue func)
        {
            throw new ArgumentException(
                "WebApiServer 路由处理器必须是 Old8Lang 函数（首版 WebApiServer 仅支持解释模式）。",
                nameof(handler));
        }

        var capturedManager = VariateManager.CurrentNativeCallManager;
        _server.RegisterRoute(method, path, snapshot => InvokeLangHandler(func, capturedManager, snapshot));
    }

    private static WebApiResponseSnapshot InvokeLangHandler(
        FuncLangValue handler,
        VariateManager? capturedManager,
        WebApiRequestSnapshot snapshot)
    {
        var manager = capturedManager ?? new VariateManager();
        var prevIsReturn = manager.IsReturn;
        var prevResult = manager.Result;

        var requestObj = new WebApiRequest(snapshot);
        try
        {
            manager.IsReturn = false;
            manager.Result = new VoidLangValue();

            var requestValue = new NativeAnyLangValue(requestObj);
            var result = handler.Run(manager, [requestValue]);
            return ConvertLangValueToResponse(result);
        }
        catch (WebApiHttpStatusException httpEx)
        {
            return WebApiResponseSnapshot.JsonError(httpEx.StatusCode, httpEx.Message);
        }
        catch (Exception ex) when (FindHttpStatusException(ex) is { } httpEx)
        {
            return WebApiResponseSnapshot.JsonError(httpEx.StatusCode, httpEx.Message);
        }
        catch
        {
            if (requestObj.LastHttpError is { } lastErr)
            {
                return WebApiResponseSnapshot.JsonError(lastErr.StatusCode, lastErr.Message);
            }

            return WebApiResponseSnapshot.JsonError(500, "Internal Server Error");
        }
        finally
        {
            manager.IsReturn = prevIsReturn;
            manager.Result = prevResult;
        }
    }

    private static WebApiHttpStatusException? FindHttpStatusException(Exception ex)
    {
        var current = ex;
        while (current is not null)
        {
            if (current is WebApiHttpStatusException httpEx)
            {
                return httpEx;
            }
            current = current.InnerException;
        }
        return null;
    }

    internal static WebApiResponseSnapshot ConvertLangValueToResponse(LangValueType? value)
    {
        if (value is null or NullLangValue or VoidLangValue)
        {
            return WebApiResponseSnapshot.NoContent();
        }

        if (value is StringLangValue strVal)
        {
            return WebApiResponseSnapshot.PlainText(strVal.Value, 200);
        }

        var visiting = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var clrObj = ConvertLangValueToJsonObject(value, 0, visiting);
        var json = JsonSerializer.Serialize(clrObj);
        return WebApiResponseSnapshot.Json(json, 200);
    }

    private static object? ConvertLangValueToJsonObject(
        LangValueType? value,
        int depth,
        HashSet<object> visiting)
    {
        if (depth > MaxSerializationDepth)
        {
            throw new InvalidOperationException("响应对象嵌套深度超过上限。");
        }

        switch (value)
        {
            case null or NullLangValue or VoidLangValue:
                return null;
            case StringLangValue s:
                return s.Value;
            case IntLangValue i:
                return i.Value;
            case DoubleLangValue d:
                if (double.IsNaN(d.Value) || double.IsInfinity(d.Value))
                {
                    throw new InvalidOperationException("无法将 NaN 或 Infinity 序列化为 JSON。");
                }
                return d.Value;
            case BoolLangValue b:
                return b.Value;
            case CharLangValue c:
                return c.Value.ToString();

            case DictionaryLangValue dict:
                if (!visiting.Add(dict))
                {
                    throw new InvalidOperationException("检测到循环引用，无法序列化为 JSON。");
                }
                try
                {
                    var map = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var (k, v) in dict.Value)
                    {
                        var keyStr = k switch
                        {
                            StringLangValue ks => ks.Value,
                            _ => k.ToDisplayString()
                        };
                        map[keyStr] = ConvertLangValueToJsonObject(v, depth + 1, visiting);
                    }
                    return map;
                }
                finally
                {
                    visiting.Remove(dict);
                }

            case ListLangValue list:
                if (!visiting.Add(list))
                {
                    throw new InvalidOperationException("检测到循环引用，无法序列化为 JSON。");
                }
                try
                {
                    var result = new List<object?>(list.Values.Count);
                    foreach (var item in list.Values)
                    {
                        result.Add(ConvertLangValueToJsonObject(item, depth + 1, visiting));
                    }
                    return result;
                }
                finally
                {
                    visiting.Remove(list);
                }

            case ArrayLangValue array:
                if (!visiting.Add(array))
                {
                    throw new InvalidOperationException("检测到循环引用，无法序列化为 JSON。");
                }
                try
                {
                    var result = new List<object?>(array.RunResult.Length);
                    foreach (var item in array.RunResult)
                    {
                        result.Add(ConvertLangValueToJsonObject(item, depth + 1, visiting));
                    }
                    return result;
                }
                finally
                {
                    visiting.Remove(array);
                }

            default:
                throw new InvalidOperationException($"不支持将类型 '{value.TypeToString()}' 序列化为 JSON 响应。");
        }
    }
}
