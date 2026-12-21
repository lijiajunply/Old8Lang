using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// IL 全局函数宿主异常边界的回归：并发原语在 IL 模式里直接调用宿主 API，
/// 宿主异常原先原样逃出，语言 try/catch 只能拿到裸消息
/// （<c>Channel ID 1 不存在</c>）。现在与解释器/虚拟机一致，包成可捕获的
/// <c>INVALID_OPERATION_ERROR</c>，消息前缀为「调用全局函数 {名} 时发生错误: 」。
/// </summary>
public class GlobalFunctionHostExceptionWrappingIlTests
{
    private static string Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Trim().Replace("\r\n", "\n");
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunInterpreter(string code) => Capture(() =>
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
    });

    private static string RunIl(string code)
    {
        var ilInterpreter = new LangInterpreter();
        var compiled = Old8Lang.Compiler.Compiler.Compile(
            ilInterpreter.Build(code), "global_function_boundary", ilInterpreter);
        return Capture(() => compiled());
    }

    private static string RunVm(string code) => Capture(() =>
    {
        var vm = new VM(new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
        vm.Execute();
    });

    [Fact]
    public void ChannelSendAfterUsingDispose_IsWrappedInAllModes()
    {
        const string code = """
            using ch <- ChannelCreate() {
                PrintLine("in-using")
            }
            PrintLine("disposed")
            try {
                ChannelSend(ch, 1)
                PrintLine("sent")
            } catch (e) {
                PrintLine("code=" + e.ErrorCode)
                PrintLine("msg=" + e.Message)
            }
            PrintLine("after")
            """;

        foreach (var output in new[] { RunInterpreter(code), RunIl(code), RunVm(code) })
        {
            var lines = output.Split('\n');
            Assert.Equal("in-using", lines[0]);
            Assert.Equal("disposed", lines[1]);
            Assert.Equal("code=INVALID_OPERATION_ERROR", lines[2]);
            // 通道 ID 逐模式递增，只锁定宿主消息被包进统一前缀这一事实。
            Assert.StartsWith("msg=调用全局函数 ChannelSend 时发生错误: Channel ID ", lines[3]);
            Assert.EndsWith("不存在", lines[3]);
            Assert.DoesNotContain("Old8Lang.", lines[3]);
            Assert.Equal("after", lines[4]);
        }
    }

    [Fact]
    public void HostExceptionInNestedIlExpression_StaysValidIlAndIsWrapped()
    {
        // 全局函数调用出现在 PrintLine 实参、if 条件这些求值栈非空的位置：
        // 边界包装必须放在同签名的转发方法里，否则受保护区域入口栈非空会生成无效 IL。
        const string code = """
            try {
                PrintLine("nested=" + MutexTryLock(999, 10))
            } catch (e) {
                PrintLine("code=" + e.ErrorCode)
                PrintLine("msg=" + e.Message)
            }
            try {
                r <- 1
                if MutexTryLock(998, 10) {
                    r <- 2
                }
            } catch (e) {
                PrintLine("cond-code=" + e.ErrorCode)
            }
            """;

        var output = RunIl(code);
        var lines = output.Split('\n');
        Assert.Equal("code=INVALID_OPERATION_ERROR", lines[0]);
        Assert.StartsWith("msg=调用全局函数 MutexTryLock 时发生错误: Mutex ID 999 ", lines[1]);
        Assert.Equal("cond-code=INVALID_OPERATION_ERROR", lines[2]);
    }

    [Fact]
    public void HostExceptionInClassMethodIl_IsWrappedViaModuleSafePath()
    {
        // 类方法体由 MethodBuilder 生成，不能直接引用 DynamicMethod 包装方法
        // （跨模块导入令牌会抛 InvalidOperationException），必须走反射桥。
        const string code = """
            class Box {
                func init() {
                }

                func Probe() {
                    try {
                        PrintLine("cls=" + MutexTryLock(999, 10))
                    } catch (e) {
                        PrintLine("cls-code=" + e.ErrorCode)
                        PrintLine("cls-msg=" + e.Message)
                    }
                }
            }

            b <- Box()
            b.Probe()
            """;

        var output = RunIl(code);
        var lines = output.Split('\n');
        Assert.Equal("cls-code=INVALID_OPERATION_ERROR", lines[0]);
        Assert.StartsWith("cls-msg=调用全局函数 MutexTryLock 时发生错误: Mutex ID 999 ", lines[1]);
    }

    [Fact]
    public void LanguageErrorFromGlobalFunction_IsNotDoubleWrappedInIl()
    {
        const string code = """
            try {
                values <- Range(1, 10, 0)
            } catch (e) {
                PrintLine("code=" + e.ErrorCode)
                PrintLine("msg=" + e.Message)
            }
            """;

        foreach (var output in new[] { RunInterpreter(code), RunIl(code), RunVm(code) })
        {
            var lines = output.Split('\n');
            Assert.Equal("code=INVALID_OPERATION_ERROR", lines[0]);
            Assert.Equal("msg=Range 的 step 不能为 0", lines[1]);
        }
    }

    [Fact]
    public void ConcurrencyGlobalFunctions_StillWorkAfterBoundaryWrapping()
    {
        const string code = """
            mutex <- MutexCreate()
            MutexLock(mutex)
            MutexUnlock(mutex)
            MutexDispose(mutex)
            PrintLine("mutex-ok")

            channel <- ChannelCreate()
            ChannelSend(channel, 7)
            PrintLine("received=" + ChannelReceive(channel))
            ChannelClose(channel)
            PrintLine("channel-closed")
            """;

        foreach (var output in new[] { RunInterpreter(code), RunIl(code), RunVm(code) })
        {
            var lines = output.Split('\n');
            Assert.Equal("mutex-ok", lines[0]);
            Assert.Equal("received=7", lines[1]);
            Assert.Equal("channel-closed", lines[2]);
        }
    }
}
