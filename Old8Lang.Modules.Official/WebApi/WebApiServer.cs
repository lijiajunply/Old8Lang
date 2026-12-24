using Old8Lang.Error;
using Old8Lang.NetLib;

namespace Old8Lang.Modules.Official;

/// <summary>
/// Old8Lang Net 模块导出的 WebAPI 服务端对象（Net.WebApiServer）
/// </summary>
public sealed class WebApiServer : IDisposable
{
    private readonly WebApiHttpServer _server;
    private readonly List<WebApiCallback> _before = [];
    private readonly List<WebApiCallback> _after = [];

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
    /// 注册 PUT 路由
    /// </summary>
    public void Put(string path, object handler) => Register("PUT", path, handler);

    /// <summary>
    /// 注册 DELETE 路由
    /// </summary>
    public void Delete(string path, object handler) => Register("DELETE", path, handler);

    /// <summary>
    /// 注册 PATCH 路由
    /// </summary>
    public void Patch(string path, object handler) => Register("PATCH", path, handler);

    /// <summary>
    /// 在路由处理器之前执行，按注册顺序；返回非 null 值时直接作为响应，跳过后续处理
    /// </summary>
    public void Before(object handler) => AddMiddleware(_before, WebApiHandlerBinder.BindRequest(handler, "前置处理函数"));

    /// <summary>
    /// 在得到响应之后执行，按注册的相反顺序；返回非 null 值时替换响应
    /// </summary>
    public void After(object handler) =>
        AddMiddleware(_after, WebApiHandlerBinder.BindRequestAndResponse(handler, "后置处理函数"));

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

    private void AddMiddleware(List<WebApiCallback> callbacks, WebApiCallback callback)
    {
        if (_server.IsRunning)
        {
            throw new HostInvalidOperationException("服务已启动，无法继续注册前置或后置处理函数。");
        }

        callbacks.Add(callback);
    }

    private void Register(string method, string path, object handler)
    {
        var bound = WebApiHandlerBinder.BindRequest(handler, "路由处理器");
        try
        {
            _server.RegisterRoute(method, path, snapshot => Handle(bound, new WebApiRequest(snapshot)));
        }
        catch (InvalidOperationException ex)
        {
            throw new HostInvalidOperationException(ex.Message, ex);
        }
        catch (ArgumentException ex)
        {
            throw new HostArgumentException(ex.Message);
        }
    }

    /// <summary>
    /// 提前返回和出错时的响应同样经过后置处理，日志与公共响应头不会遗漏
    /// </summary>
    /// <remarks>
    /// 每一步都等待异步任务结束后才继续，拥有者线程随后才取下一个请求，因此请求始终逐个处理。
    /// </remarks>
    private WebApiResponseSnapshot Handle(WebApiCallback handler, WebApiRequest request)
    {
        try
        {
            var response = CreateResponse(handler, request);
            for (var i = _after.Count - 1; i >= 0; i--)
            {
                // 每次包装新对象：处理器可能反复返回同一个响应，修改不能带到下一次请求。
                var current = new WebApiResponse(response);
                var replacement = Complete(_after[i](request, current));
                response = WebApiResponseConverter.IsEmpty(replacement)
                    ? current.Snapshot
                    : WebApiResponseConverter.Convert(replacement);
            }

            return response;
        }
        catch (HandlerStopTimeoutException)
        {
            Console.Error.WriteLine(
                $"警告: 停止服务时，{request.Method} {request.Path} 的异步处理器在 {WebApiHttpServer.StopGracePeriod.TotalSeconds:0} 秒内没有结束，已返回 503；它可能仍在后台执行。");
            return WebApiResponseSnapshot.JsonError(503, "Service Unavailable");
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return WebApiResponseSnapshot.JsonError(500, "Internal Server Error");
        }
    }

    private WebApiResponseSnapshot CreateResponse(WebApiCallback handler, WebApiRequest request)
    {
        try
        {
            foreach (var before in _before)
            {
                var early = Complete(before(request));
                if (!WebApiResponseConverter.IsEmpty(early))
                {
                    return WebApiResponseConverter.Convert(early);
                }
            }

            return WebApiResponseConverter.Convert(Complete(handler(request)));
        }
        catch (Exception ex) when (FindHttpStatusException(ex) is { } httpEx)
        {
            return WebApiResponseSnapshot.JsonError(httpEx.StatusCode, httpEx.Message);
        }
        catch (Exception ex) when (ex is not (HandlerStopTimeoutException or OutOfMemoryException or StackOverflowException
                                       or AccessViolationException))
        {
            return WebApiResponseSnapshot.JsonError(500, "Internal Server Error");
        }
    }

    private object? Complete(Task<object?> task) => _server.WaitForHandlerTask(task)
        ? task.GetAwaiter().GetResult()
        : throw new HandlerStopTimeoutException();

    private sealed class HandlerStopTimeoutException : Exception;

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
}
