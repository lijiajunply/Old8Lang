using System.Collections;
using System.Globalization;
using System.Text.Json;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.NetLib;
using Old8Lang.Runtime;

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
        var bound = BindHandler(handler);
        try
        {
            _server.RegisterRoute(method, path, snapshot => InvokeLangHandler(bound, snapshot));
        }
        catch (InvalidOperationException ex)
        {
            throw new HostInvalidOperationException(ex.Message, ex);
        }
    }

    private static BoundHandler BindHandler(object handler)
    {
        if (handler is null)
        {
            throw new HostArgumentException("WebApiServer 路由处理器必须是 Old8Lang 函数。", nameof(handler));
        }

        // 异步标记由当前后端判断：IL 的函数值继承 FuncLangValue，仅按类型区分会漏掉异步函数。
        if (NativeCallContext.Current?.TryBindCallback(handler, out var probe) == true && probe is { IsAsync: true })
        {
            throw new HostArgumentException("WebApiServer 路由处理器必须是同步函数，不支持异步函数。", nameof(handler));
        }

        // IL 模式：直接传编译后的委托，或包装成 IlDelegateFuncLangValue 的函数值。
        // 必须先于 FuncLangValue 判断，因为包装器继承 FuncLangValue，但它的 Run 依赖 IL 运行时。
        if (IlValueBridge.TryGetDelegate(handler, out var function))
        {
            return BindIlHandler(function);
        }

        // VM 模式：闭包（含捕获变量）或函数元数据；调用必须回到注册时所属的虚拟机。
        if (handler is ClosureValue or FunctionMetadata)
        {
            return BindVmHandler(handler);
        }

        if (handler is AsyncFuncLangValue)
        {
            throw new HostArgumentException("WebApiServer 路由处理器必须是同步函数，不支持异步函数。", nameof(handler));
        }

        if (handler is FuncLangValue func)
        {
            ValidateInterpreterFunction(func);
            var capturedManager = VariateManager.CurrentNativeCallManager;
            return new BoundHandler(request => InvokeInterpreterHandler(func, capturedManager, request));
        }

        throw new HostArgumentException(
            $"WebApiServer 路由处理器必须是 Old8Lang 同步函数，实际类型为 '{handler.GetType().Name}'。",
            nameof(handler));
    }

    private static void ValidateInterpreterFunction(FuncLangValue func)
    {
        if (func.IsGeneric)
        {
            throw new HostArgumentException("WebApiServer 路由处理器必须是同步函数，不支持泛型函数。", nameof(func));
        }

        var ids = func.Ids;
        if (ids is null || ids.Count == 0)
        {
            throw new HostArgumentException(
                "WebApiServer 路由处理器必须接受 1 个请求参数（WebApiRequest）。", nameof(func));
        }

        // 保留已有默认参数行为：首个参数接收请求，其余参数必须都有默认值。
        for (var i = 1; i < ids.Count; i++)
        {
            if (ids[i].DefaultValue is null)
            {
                throw new HostArgumentException(
                    $"WebApiServer 路由处理器必须能只接收 1 个请求参数，但参数 '{ids[i].IdName}' 缺少默认值。",
                    nameof(func));
            }
        }
    }

    private static BoundHandler BindIlHandler(Delegate function)
    {
        var invokeMethod = function.GetType().GetMethod("Invoke");
        var parameters = invokeMethod?.GetParameters() ?? [];
        if (parameters.Length != 1)
        {
            throw new HostArgumentException(
                $"WebApiServer 路由处理器必须是接受 1 个请求参数的同步函数，实际需要 {parameters.Length} 个参数。",
                nameof(function));
        }

        if (!parameters[0].ParameterType.IsAssignableFrom(typeof(WebApiRequest)))
        {
            throw new HostArgumentException(
                $"WebApiServer 路由处理器参数类型 '{parameters[0].ParameterType.Name}' 不兼容请求对象 WebApiRequest。",
                nameof(function));
        }

        if (invokeMethod is not null && typeof(Task).IsAssignableFrom(invokeMethod.ReturnType))
        {
            throw new HostArgumentException("WebApiServer 路由处理器必须是同步函数，不支持返回 Task 的异步函数。", nameof(function));
        }

        return new BoundHandler(request => IlValueBridge.InvokeDelegate(function, [request]));
    }

    private static BoundHandler BindVmHandler(object handler)
    {
        var vm = VMContext.CurrentVM
                 ?? throw new HostInvalidOperationException(
                     "WebApiServer 路由处理器绑定失败：当前不在虚拟机执行上下文中。");

        if (handler is ClosureValue closure)
        {
            ValidateVmFunction(closure.Function);
            return new BoundHandler(request => vm.CallFunctionObject(closure, [request]));
        }

        if (handler is FunctionMetadata metadata)
        {
            ValidateVmFunction(metadata);
            return new BoundHandler(request => vm.CallFunctionObject(metadata, [request]));
        }

        throw new HostArgumentException(
            $"WebApiServer 路由处理器必须是 Old8Lang 同步函数，实际类型为 '{handler.GetType().Name}'。",
            nameof(handler));
    }

    private static void ValidateVmFunction(FunctionMetadata function)
    {
        if (function.IsAsync)
        {
            throw new HostArgumentException("WebApiServer 路由处理器必须是同步函数，不支持异步函数。", nameof(function));
        }

        if (function.IsGenerator)
        {
            throw new HostArgumentException("WebApiServer 路由处理器必须是同步函数，不支持生成器函数。", nameof(function));
        }

        if (function.Parameters.Count == 0)
        {
            throw new HostArgumentException(
                "WebApiServer 路由处理器必须接受 1 个请求参数（WebApiRequest）。", nameof(function));
        }

        // 保留已有默认参数行为：首个参数接收请求，其余参数必须都有默认值。
        for (var i = 1; i < function.Parameters.Count; i++)
        {
            if (i >= function.DefaultValues.Count || function.DefaultValues[i] is null)
            {
                throw new HostArgumentException(
                    $"WebApiServer 路由处理器必须能只接收 1 个请求参数，但参数 '{function.Parameters[i]}' 缺少默认值。",
                    nameof(function));
            }
        }
    }

    private static object InvokeInterpreterHandler(
        FuncLangValue handler,
        VariateManager? capturedManager,
        WebApiRequest request)
    {
        // 裸构造仅用于确无宿主上下文的临时作用域：显式使用空标准库目录，
        // 与解释器宿主作用域一致，不隐式引入任何全局模块。
        var manager = capturedManager ?? new VariateManager
        {
            StandardLibraries = StandardLibraryCatalog.Empty
        };
        var prevIsReturn = manager.IsReturn;
        var prevResult = manager.Result;

        try
        {
            manager.IsReturn = false;
            manager.Result = new VoidLangValue();

            var requestValue = new NativeAnyLangValue(request);
            return handler.Run(manager, [requestValue]);
        }
        finally
        {
            manager.IsReturn = prevIsReturn;
            manager.Result = prevResult;
        }
    }

    private sealed class BoundHandler(Func<WebApiRequest, object?> invoke)
    {
        public object? Invoke(WebApiRequest request) => invoke(request);
    }

    private static WebApiResponseSnapshot InvokeLangHandler(BoundHandler handler, WebApiRequestSnapshot snapshot)
    {
        var requestObj = new WebApiRequest(snapshot);
        try
        {
            var result = handler.Invoke(requestObj);
            return ConvertResultToResponse(result);
        }
        catch (WebApiHttpStatusException httpEx)
        {
            return WebApiResponseSnapshot.JsonError(httpEx.StatusCode, httpEx.Message);
        }
        catch (Exception ex) when (FindHttpStatusException(ex) is { } httpEx)
        {
            return WebApiResponseSnapshot.JsonError(httpEx.StatusCode, httpEx.Message);
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) {
            return WebApiResponseSnapshot.JsonError(500, "Internal Server Error");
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
        => ConvertResultToResponse(value);

    internal static WebApiResponseSnapshot ConvertResultToResponse(object? value)
    {
        if (value is null or NullLangValue or VoidLangValue)
        {
            return WebApiResponseSnapshot.NoContent();
        }

        if (value is string nativeString)
        {
            return WebApiResponseSnapshot.PlainText(nativeString);
        }

        if (value is StringLangValue strVal)
        {
            return WebApiResponseSnapshot.PlainText(strVal.Value);
        }

        var visiting = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var clrObj = ConvertValueToJsonObject(value, 0, visiting);
        var json = JsonSerializer.Serialize(clrObj);
        return WebApiResponseSnapshot.Json(json);
    }

    private static object? ConvertValueToJsonObject(
        object? value,
        int depth,
        HashSet<object> visiting)
    {
        if (depth > MaxSerializationDepth)
        {
            throw new InvalidOperationException("响应对象嵌套深度超过上限。");
        }

        switch (value)
        {
            case null:
            case NullLangValue:
            case VoidLangValue:
                return null;
            case StringLangValue s:
                return s.Value;
            case string s:
                return s;
            case IntLangValue i:
                return i.Value;
            case int i:
                return i;
            case long l:
                return l;
            case short sh:
                return sh;
            case byte b:
                return b;
            case sbyte sb:
                return sb;
            case uint ui:
                return ui;
            case ulong ul:
                return ul;
            case ushort us:
                return us;
            case DoubleLangValue d:
                if (!double.IsFinite(d.Value))
                {
                    throw new InvalidOperationException("无法将 NaN 或 Infinity 序列化为 JSON。");
                }
                return d.Value;
            case double d:
                if (!double.IsFinite(d))
                {
                    throw new InvalidOperationException("无法将 NaN 或 Infinity 序列化为 JSON。");
                }
                return d;
            case float f:
                if (!float.IsFinite(f))
                {
                    throw new InvalidOperationException("无法将 NaN 或 Infinity 序列化为 JSON。");
                }
                return f;
            case decimal m:
                return m;
            case BoolLangValue bv:
                return bv.Value;
            case bool b:
                return b;
            case CharLangValue c:
                return c.Value.ToString();
            case char c:
                return c.ToString();

            case DictionaryLangValue dict:
                ThrowIfContainerDepthExceeded(depth);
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
                        map[keyStr] = ConvertValueToJsonObject(v, depth + 1, visiting);
                    }
                    return map;
                }
                finally
                {
                    visiting.Remove(dict);
                }

            case ListLangValue list:
                ThrowIfContainerDepthExceeded(depth);
                if (!visiting.Add(list))
                {
                    throw new InvalidOperationException("检测到循环引用，无法序列化为 JSON。");
                }
                try
                {
                    var result = new List<object?>(list.Values.Count);
                    foreach (var item in list.Values)
                    {
                        result.Add(ConvertValueToJsonObject(item, depth + 1, visiting));
                    }
                    return result;
                }
                finally
                {
                    visiting.Remove(list);
                }

            case ArrayLangValue array:
                ThrowIfContainerDepthExceeded(depth);
                if (!visiting.Add(array))
                {
                    throw new InvalidOperationException("检测到循环引用，无法序列化为 JSON。");
                }
                try
                {
                    var result = new List<object?>(array.RunResult.Length);
                    foreach (var item in array.RunResult)
                    {
                        result.Add(ConvertValueToJsonObject(item, depth + 1, visiting));
                    }
                    return result;
                }
                finally
                {
                    visiting.Remove(array);
                }

            case IDictionary nativeDict:
                ThrowIfContainerDepthExceeded(depth);
                if (!visiting.Add(nativeDict))
                {
                    throw new InvalidOperationException("检测到循环引用，无法序列化为 JSON。");
                }
                try
                {
                    var map = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (DictionaryEntry entry in nativeDict)
                    {
                        var keyStr = ConvertKey(entry.Key);
                        map[keyStr] = ConvertValueToJsonObject(entry.Value, depth + 1, visiting);
                    }
                    return map;
                }
                finally
                {
                    visiting.Remove(nativeDict);
                }

            case IList nativeList:
                ThrowIfContainerDepthExceeded(depth);
                if (!visiting.Add(nativeList))
                {
                    throw new InvalidOperationException("检测到循环引用，无法序列化为 JSON。");
                }
                try
                {
                    var result = new List<object?>(nativeList.Count);
                    foreach (var item in nativeList)
                    {
                        result.Add(ConvertValueToJsonObject(item, depth + 1, visiting));
                    }
                    return result;
                }
                finally
                {
                    visiting.Remove(nativeList);
                }

            case LangValueType other:
                throw new InvalidOperationException($"不支持将类型 '{other.TypeToString()}' 序列化为 JSON 响应。");

            default:
                throw new InvalidOperationException(
                    $"不支持将类型 '{value.GetType().Name}' 序列化为 JSON 响应。");
        }
    }

    private static void ThrowIfContainerDepthExceeded(int depth)
    {
        if (depth >= MaxSerializationDepth)
        {
            throw new InvalidOperationException("响应对象嵌套深度超过上限。");
        }
    }

    private static string ConvertKey(object? key)
    {
        return key switch
        {
            null => "null",
            string s => s,
            StringLangValue s => s.Value,
            CharLangValue c => c.Value.ToString(),
            char c => c.ToString(),
            LangValueType value => value.ToDisplayString(),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => key.ToString() ?? string.Empty
        };
    }
}
