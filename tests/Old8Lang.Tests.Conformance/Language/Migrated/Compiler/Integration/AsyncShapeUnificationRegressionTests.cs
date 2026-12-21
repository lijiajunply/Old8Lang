using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Integration;

/// <summary>
/// 批次19 异步形态统一回归：<c>await Task.WhenAny</c> 在三种模式下都取首个完成任务的
/// 结果值（不是内层 Task），且嵌套异步异常被外层 try/catch 捕获后得到语言错误值，
/// 其 <c>Message</c> 不含 ANSI/位置/调用栈，<c>ErrorCode</c> 可读。
/// </summary>
public class AsyncShapeUnificationRegressionTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test_whenany", ilInterp)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    }

    [Fact]
    public void WhenAny_MixedDelayAndFromResult_YieldsCompletedValueInAllModes()
    {
        // Delay 是无结果的 Task，FromResult 是 Task<object>；await WhenAny 得到结果值 "x"，
        // 不能把内层 Task 交给 await（否则 IL 会抛 DelayPromise 转换错误）。
        const string code = """
            async func pick() -> string {
                tasks <- { Task.Delay(1000), Task.FromResult("x") }
                winner <- await Task.WhenAny(tasks)
                Assert.Equal("x", winner)
                return winner
            }

            result <- await pick()
            Assert.Equal("x", result)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void WhenAny_TwoAsyncFunctions_YieldsCompletedValueInAllModes()
    {
        // 两个异步函数都返回 Task；await WhenAny 必须直接得到 "fast"，而不是可再次 await 的 Task。
        const string code = """
            async func fastTask() -> string {
                await Task.Delay(1)
                return "fast"
            }

            async func slowTask() -> string {
                await Task.Delay(1000)
                return "slow"
            }

            async func pick() -> string {
                tasks <- { fastTask(), slowTask() }
                winner <- await Task.WhenAny(tasks)
                Assert.Equal("fast", winner)
                return winner
            }

            result <- await pick()
            Assert.Equal("fast", result)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void NestedAsyncException_CaughtValue_ExposesPlainMessageAndErrorCodeInAllModes()
    {
        // 内层异步函数的运行时错误经 await 传播到外层 try/catch：绑定的错误值
        // Message 只含原始文案（无 ANSI、位置、栈），ErrorCode 保留语言错误码。
        const string code = """
            async func inner() -> int {
                arr <- {1, 2}
                return arr[5]
            }

            async func outer() -> string {
                try {
                    return "value=" + (await inner())
                } catch (e) {
                    Assert.Equal("索引越界: 索引 5 超出范围 [0, 1]", e.Message)
                    Assert.Equal("INDEX_ERROR", e.ErrorCode)
                    Assert.Equal(false, e.Message.Contains("\u001b["))
                    Assert.Equal(false, e.Message.Contains("\n"))
                    return e.Message
                }
            }

            result <- await outer()
            Assert.Equal("索引越界: 索引 5 超出范围 [0, 1]", result)

            // 未标注返回类型的异步函数把错误值原样返回：三模式都按原始消息显示，
            // 不应出现 ANSI/位置/栈，也不应因返回错误值报 TYPE_ERROR。
            async func outerValue() {
                try {
                    return "value=" + (await inner())
                } catch (e) {
                    return e
                }
            }

            returned <- await outerValue()
            Assert.Equal("value=索引越界: 索引 5 超出范围 [0, 1]", "value=" + returned)
            """;

        RunAllThreeModes(code);
    }
}
