using Old8Lang.AST.Expression;
using Old8Lang.Compiler;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Tests.Backends.Compiler;

/// <summary>
/// WebAPI 路由回调的 IL 绑定边界：已绑定委托在多次调用与异常后保持闭包捕获状态，
/// 回调执行不得破坏宿主线程上的编译会话上下文。
/// </summary>
public class WebApiIlContextTests
{
    private const string Script = """
        import "Net"

        app <- Net.WebApiServer()
        counter <- 0

        func ValueHandler(req) -> string {
            return "il-value"
        }

        func VoidHandler(req) {
            nothing <- 1
        }

        func ThrowHandler(req) {
            throw "sensitive-il"
        }

        func InnerHandler(req) -> string {
            return "nested-ok"
        }

        func NestedHandler(req) -> string {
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
    public void BoundRouteDelegates_PreserveClosureStateAndOuterContext()
    {
        var interpreter = new LangInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(interpreter.Build(Script), "webapi_il_context", interpreter);
        action();

        var server = WebApiRouteProbe.UnwrapServer(interpreter.Manager.GetValue(new LangId("app")));
        var previousContext = RuntimeGlobalWriter.InstallContext(interpreter.Manager);
        var previousProvider = Old8Exception.CurrentSourceContextProvider;
        Old8Exception.CurrentSourceContextProvider = interpreter;
        Assert.Same(interpreter.Manager, RuntimeGlobalWriter.CurrentManager);

        try
        {
            var value = WebApiRouteProbe.InvokeRoute(server, "GET", "/value");
            Assert.Equal(200, value.StatusCode);
            Assert.Equal("il-value", WebApiRouteProbe.BodyText(value));
            AssertOuterContext();

            var voidResponse = WebApiRouteProbe.InvokeRoute(server, "GET", "/void");
            Assert.Equal(204, voidResponse.StatusCode);
            Assert.Empty(voidResponse.BodyBytes);
            AssertOuterContext();

            var error = WebApiRouteProbe.InvokeRoute(server, "GET", "/throw");
            Assert.Equal(500, error.StatusCode);
            Assert.DoesNotContain("sensitive-il", WebApiRouteProbe.BodyText(error));
            AssertOuterContext();

            var nested = WebApiRouteProbe.InvokeRoute(server, "GET", "/nested");
            Assert.Equal(200, nested.StatusCode);
            Assert.Equal("nested-ok", WebApiRouteProbe.BodyText(nested));
            AssertOuterContext();

            var first = WebApiRouteProbe.InvokeRoute(server, "GET", "/closure");
            var second = WebApiRouteProbe.InvokeRoute(server, "GET", "/closure");
            var third = WebApiRouteProbe.InvokeRoute(server, "GET", "/closure");
            Assert.Equal(200, first.StatusCode);
            Assert.Equal("{\"count\":1}", WebApiRouteProbe.BodyText(first));
            Assert.Equal("{\"count\":2}", WebApiRouteProbe.BodyText(second));
            Assert.Equal("{\"count\":3}", WebApiRouteProbe.BodyText(third));
            AssertOuterContext();
        }
        finally
        {
            Old8Exception.CurrentSourceContextProvider = previousProvider;
            RuntimeGlobalWriter.InstallContext(previousContext);
        }

        void AssertOuterContext()
        {
            Assert.Same(interpreter.Manager, RuntimeGlobalWriter.CurrentManager);
            Assert.Same(interpreter, Old8Exception.CurrentSourceContextProvider);
        }
    }
}
