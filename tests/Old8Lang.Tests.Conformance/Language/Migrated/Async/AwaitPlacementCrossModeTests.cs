using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Async;

/// <summary>
/// 批次 22：锁等待点位置的跨模式契约。
/// <list type="bullet">
/// <item>try/catch/finally 里的 await 在 finally 完整执行完，三模式同一完成时序
/// （待完成的 return/break 只在本语句结束后生效，不能截断 finally 体）；</item>
/// <item>defer 块内的 await 在解析期被三模式一致拒绝（defer 在函数退出时执行，
/// 没有可恢复的挂起点）；</item>
/// <item>match 守卫内的 await 在解析期被三模式一致拒绝（守卫求值时 match 目标
/// 已在求值栈上，IL 状态机无法挂起）。</item>
/// </list>
/// </summary>
public class AwaitPlacementCrossModeTests
{
    private const string FinallyAwaitCode = """
        async func inner(tag:string) {
            Sleep(5)
            return tag
        }

        async func work() {
            cleaned <- false
            try {
                throw "boom"
            } catch e {
                PrintLine("catch=" + e)
                r <- await inner("catch")
                PrintLine("in-catch=" + r)
            } finally {
                r2 <- await inner("finally")
                cleaned <- true
                PrintLine("in-finally=" + r2 + " cleaned=" + cleaned)
                try {
                    PrintLine("nested")
                } finally {
                    r3 <- await inner("nested")
                    PrintLine("nested=" + r3)
                }
            }
            return cleaned
        }

        async func breakFinally() {
            total <- 0
            for i <- 0, i < 3, i++ {
                try {
                    if i == 1 { break }
                    total <- total + 10
                } finally {
                    await inner("break")
                    total <- total + 1
                }
            }
            return total
        }

        v <- await work()
        PrintLine("work=" + v)
        PrintLine("breakFinally=" + (await breakFinally()))
        """;

    private const string DeferAwaitCode = """
        async func inner(tag:string) {
            Sleep(5)
            return tag
        }

        async func f() {
            defer {
                r <- await inner("defer")
                PrintLine("defer=" + r)
            }
            return 1
        }

        await f()
        """;

    private const string MatchGuardAwaitCode = """
        async func tag(t:string) {
            Sleep(5)
            return t
        }

        async func classify(v:int) {
            return switch v {
                case x:int if (await tag("g")) == "g" -> "guarded"
                default -> "fallback"
            }
        }

        PrintLine(await classify(3))
        """;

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

    private static string RunInterpreter(string code) => MigratedConformanceBridge.Interpreter(code).Trim();

    private static string RunIl(string code)
    {
        return MigratedConformanceBridge.Il(code).Trim();
    }

    private static string RunVm(string code) => MigratedConformanceBridge.Vm(code).Trim();

    private static SyntaxError AssertSyntaxErrorInAllModes(string code)
    {
        var interpreterError = Assert.Throws<SyntaxError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code));
        Assert.Throws<SyntaxError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, "await_placement"));
        Assert.Throws<SyntaxError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code));
        return interpreterError;
    }

    [Fact]
    public void FinallyAwaitCompletesInSameOrderInAllModes()
    {
        const string expected = """
            catch=boom
            in-catch=catch
            in-finally=finally cleaned=true
            nested
            nested=nested
            work=true
            breakFinally=12
            """;

        Assert.Equal(expected, RunInterpreter(FinallyAwaitCode));
        Assert.Equal(expected, RunIl(FinallyAwaitCode));
        Assert.Equal(expected, RunVm(FinallyAwaitCode));
    }

    [Fact]
    public void AwaitInsideDeferIsRejectedAtParseTimeInAllModes()
    {
        var error = AssertSyntaxErrorInAllModes(DeferAwaitCode);

        // ErrorCode 在 SyntaxError 上是隐藏基类实例属性的 const，必须按实例属性读取实际错误码。
        Assert.Equal(SyntaxError.ErrorCode, ((Old8Exception)error).ErrorCode);
        Assert.Contains("defer 块内不支持 await", error.Message);
    }

    [Fact]
    public void AwaitInsideMatchGuardIsRejectedAtParseTimeInAllModes()
    {
        var error = AssertSyntaxErrorInAllModes(MatchGuardAwaitCode);

        // ErrorCode 在 SyntaxError 上是隐藏基类实例属性的 const，必须按实例属性读取实际错误码。
        Assert.Equal(SyntaxError.ErrorCode, ((Old8Exception)error).ErrorCode);
        Assert.Contains("switch 守卫内不支持 await", error.Message);
    }
}
