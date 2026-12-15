using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Interpreter;

/// <summary>
/// WebAPI 路由回调的解释器控制状态边界：回调结束后恢复宿主的 IsReturn/Result，
/// 异常和嵌套回调都不能把返回控制状态泄漏给下一次调用。
/// </summary>
[Collection("Sequential")]
public class WebApiInterpreterContextTests
{
    private const string Script = """
        import "Net"

        app <- Net.WebApiServer()
        counter <- 0

        func ValueHandler(req) {
            return "interp-value"
        }

        func VoidHandler(req) {
            nothing <- 1
        }

        func ThrowHandler(req) {
            throw "sensitive-interp"
        }

        func InnerHandler(req) {
            return "nested-ok"
        }

        func NestedHandler(req) {
            return InnerHandler(req)
        }

        app.Get("/value", ValueHandler)
        app.Get("/void", VoidHandler)
        app.Get("/throw", ThrowHandler)
        app.Get("/nested", NestedHandler)
        app.Get("/closure", (req) -> {
            counter <- counter + 1
            return {"count": counter}
        })
        """;

    [Fact]
    public void RouteCallbacks_RestoreHostManagerControlState()
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(Script).Run(interpreter.Manager);

        var server = WebApiRouteProbe.UnwrapServer(interpreter.Manager.GetValue(new LangId("app")));
        var manager = interpreter.Manager;
        var sentinelResult = new StringLangValue("host-sentinel");
        manager.Result = sentinelResult;
        manager.IsReturn = true;

        try
        {
            var value = WebApiRouteProbe.InvokeRoute(server, "GET", "/value");
            Assert.Equal(200, value.StatusCode);
            Assert.Equal("interp-value", WebApiRouteProbe.BodyText(value));
            Assert.True(manager.IsReturn);
            Assert.Same(sentinelResult, manager.Result);

            var voidResponse = WebApiRouteProbe.InvokeRoute(server, "GET", "/void");
            Assert.Equal(204, voidResponse.StatusCode);
            Assert.Empty(voidResponse.BodyBytes);
            Assert.True(manager.IsReturn);
            Assert.Same(sentinelResult, manager.Result);

            var error = WebApiRouteProbe.InvokeRoute(server, "GET", "/throw");
            Assert.Equal(500, error.StatusCode);
            Assert.DoesNotContain("sensitive-interp", WebApiRouteProbe.BodyText(error));
            Assert.True(manager.IsReturn);
            Assert.Same(sentinelResult, manager.Result);

            var nested = WebApiRouteProbe.InvokeRoute(server, "GET", "/nested");
            Assert.Equal(200, nested.StatusCode);
            Assert.Equal("nested-ok", WebApiRouteProbe.BodyText(nested));
            Assert.True(manager.IsReturn);
            Assert.Same(sentinelResult, manager.Result);

            var first = WebApiRouteProbe.InvokeRoute(server, "GET", "/closure");
            var second = WebApiRouteProbe.InvokeRoute(server, "GET", "/closure");
            Assert.Equal(200, first.StatusCode);
            Assert.Equal("{\"count\":1}", WebApiRouteProbe.BodyText(first));
            Assert.Equal("{\"count\":2}", WebApiRouteProbe.BodyText(second));
            Assert.True(manager.IsReturn);
            Assert.Same(sentinelResult, manager.Result);
        }
        finally
        {
            manager.IsReturn = false;
            manager.Result = VoidLangValue.Instance;
        }
    }
}
