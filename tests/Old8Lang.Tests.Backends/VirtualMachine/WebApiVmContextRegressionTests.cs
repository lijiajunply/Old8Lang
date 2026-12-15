using System.Reflection;
using System.Text;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.VirtualMachine;

/// <summary>
/// WebAPI 回调经 VMContext 回到绑定虚拟机时的栈/帧/上下文边界：
/// 调用前压入哨兵值与哨兵帧，分别执行返回值、无返回、异常和嵌套回调后，
/// 栈深、帧深、CurrentVM 必须恢复且哨兵保持不变。
/// </summary>
[Collection("Sequential")]
public class WebApiVmContextRegressionTests
{
    private const string Script = """
        import "Net"

        app <- Net.WebApiServer()
        counter <- 0

        func ValueHandler(req) {
            return "vm-value"
        }

        func VoidHandler(req) {
            nothing <- 1
        }

        func ThrowHandler(req) {
            throw "sensitive-vm"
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
    public void RouteCallbacks_RestoreVmStackFramesAndCurrentVm_PreservingSentinel()
    {
        var bytecode = CompileHelper.CompileToBytecode(Script);
        var vm = new VM(bytecode);
        vm.Execute();

        var server = WebApiRouteProbe.UnwrapServer(vm.GetGlobalVariable("app"));

        var stack = GetPrivateProperty(vm, "Stack");
        var stackType = stack.GetType();
        var stackCount = stackType.GetProperty("Count", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        var pushObject = stackType.GetMethod("PushObject", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        var peekObject = stackType.GetMethod("PeekObject", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

        var callStack = (Stack<CallFrame>)GetPrivateProperty(vm, "CallStack");
        var stackBaselineBefore = (int)stackCount.GetValue(stack)!;
        var frameBaselineBefore = callStack.Count;

        var sentinelValue = new object();
        var sentinelFunction = bytecode.Functions.First(f => f.Name == "ValueHandler");
        var sentinelFrame = new CallFrame(sentinelFunction, 1);
        pushObject.Invoke(stack, [sentinelValue]);
        callStack.Push(sentinelFrame);

        var previousVm = new VM(bytecode);
        var stackBaseline = stackBaselineBefore + 1;
        var frameBaseline = frameBaselineBefore + 1;
        VMContext.CurrentVM = previousVm;
        try
        {
            var value = WebApiRouteProbe.InvokeRoute(server, "GET", "/value");
            Assert.Equal(200, value.StatusCode);
            Assert.Equal("vm-value", WebApiRouteProbe.BodyText(value));
            AssertSentinelState();

            var voidResponse = WebApiRouteProbe.InvokeRoute(server, "GET", "/void");
            Assert.Equal(204, voidResponse.StatusCode);
            Assert.Empty(voidResponse.BodyBytes);
            AssertSentinelState();

            var error = WebApiRouteProbe.InvokeRoute(server, "GET", "/throw");
            Assert.Equal(500, error.StatusCode);
            Assert.DoesNotContain("sensitive-vm", WebApiRouteProbe.BodyText(error));
            AssertSentinelState();

            var nested = WebApiRouteProbe.InvokeRoute(server, "GET", "/nested");
            Assert.Equal(200, nested.StatusCode);
            Assert.Equal("nested-ok", WebApiRouteProbe.BodyText(nested));
            AssertSentinelState();

            var first = WebApiRouteProbe.InvokeRoute(server, "GET", "/closure");
            var second = WebApiRouteProbe.InvokeRoute(server, "GET", "/closure");
            Assert.Equal(200, first.StatusCode);
            Assert.Equal("{\"count\":1}", WebApiRouteProbe.BodyText(first));
            Assert.Equal("{\"count\":2}", WebApiRouteProbe.BodyText(second));
            AssertSentinelState();
        }
        finally
        {
            VMContext.CurrentVM = null;
        }

        void AssertSentinelState()
        {
            Assert.Equal(stackBaseline, (int)stackCount.GetValue(stack)!);
            Assert.Same(sentinelValue, peekObject.Invoke(stack, null));
            Assert.Equal(frameBaseline, callStack.Count);
            Assert.Same(sentinelFrame, callStack.Peek());
            Assert.Same(previousVm, VMContext.CurrentVM);
        }
    }

    private static object GetPrivateProperty(object target, string name)
    {
        var property = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)
                       ?? throw new InvalidOperationException($"未找到私有属性 {name}。");
        return property.GetValue(target)!;
    }
}
