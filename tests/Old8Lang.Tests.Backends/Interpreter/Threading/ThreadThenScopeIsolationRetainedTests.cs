using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Interpreter.Threading;

/// <summary>
/// Thread.Then 的 continuation 必须使用独立管理器：与主线程函数调用交错时，
/// 共享作用域栈会被错误弹栈，导致主线程局部变量丢失。
/// </summary>
[Collection("Sequential")]
public class ThreadThenScopeIsolationRetainedTests
{
    [Fact]
    public void ThenContinuation_OverlapsMainThreadCalls_DoesNotCorruptScopeStack()
    {
        const string code = """
            func work() -> int {
                return 7
            }
            func contBody() -> int {
                Thread.Sleep(50)
                return 2
            }
            func heavy() -> int {
                return contBody()
            }
            func slow() -> int {
                Thread.Sleep(120)
                return 1
            }
            func mainWork() -> int {
                acc <- 0
                for k <- 0, k < 10, k <- k + 1 {
                    acc <- acc + slow()
                }
                return acc
            }
            t <- spawn(work)
            t.Start()
            nxt <- t.Then((r:int) -> spawn(heavy))
            nxt.Start()
            s <- mainWork()
            nxt.Join()
            Assert.Equal(10, s)
            """;

        // 竞态是概率性的；连续执行多轮扩大交错窗口。
        for (var i = 0; i < 3; i++)
        {
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);
            ast.Run(interpreter.Manager);
        }
    }
}
