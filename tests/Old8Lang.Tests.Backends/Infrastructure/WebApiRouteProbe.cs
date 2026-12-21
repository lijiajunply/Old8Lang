using System.Reflection;
using System.Text;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.NetLib;

namespace Old8Lang.Tests.Backends.Infrastructure;

/// <summary>
/// 从 Old8Lang 侧取回的 WebApiServer 实例中提取已绑定的路由委托，
/// 用于在不启动监听的情况下直接验证各后端的回调上下文。
/// </summary>
internal static class WebApiRouteProbe
{
    public static object UnwrapServer(object? value)
    {
        if (value is NativeAnyLangValue wrapped)
        {
            value = wrapped.GetNativeObject();
        }

        if (value is null || value.GetType().FullName != "Old8Lang.Modules.Official.WebApiServer")
        {
            throw new InvalidOperationException(
                $"无法从类型 '{value?.GetType().FullName ?? "null"}' 解包 WebApiServer 实例。");
        }

        return value;
    }

    public static Delegate GetHandler(object server, string method, string path)
    {
        var serverField = server.GetType().GetField("_server", BindingFlags.Instance | BindingFlags.NonPublic)
                          ?? throw new InvalidOperationException("未找到 WebApiServer._server 字段。");
        var httpServer = serverField.GetValue(server)!;
        var routesField = httpServer.GetType().GetField("_routes", BindingFlags.Instance | BindingFlags.NonPublic)
                          ?? throw new InvalidOperationException("未找到 WebApiHttpServer._routes 字段。");
        var routes = (System.Collections.IDictionary)routesField.GetValue(httpServer)!;
        if (!routes.Contains(path))
        {
            throw new InvalidOperationException($"未找到已注册路径 {path}。");
        }

        var methods = (System.Collections.IDictionary)routes[path]!;
        if (!methods.Contains(method))
        {
            throw new InvalidOperationException($"未找到已注册路由 {method} {path}。");
        }

        return (Delegate)methods[method]!;
    }

    public static WebApiResponseSnapshot InvokeRoute(
        object server, string method, string path, string body = "")
    {
        var snapshot = new WebApiRequestSnapshot(
            method,
            path,
            "application/json; charset=utf-8",
            body,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        var handler = GetHandler(server, method, path);
        return (WebApiResponseSnapshot)handler.DynamicInvoke(snapshot)!;
    }

    public static string BodyText(WebApiResponseSnapshot response) =>
        Encoding.UTF8.GetString(response.BodyBytes);
}
