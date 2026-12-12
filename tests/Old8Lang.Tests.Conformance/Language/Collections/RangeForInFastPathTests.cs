using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Language;

/// <summary>
/// P2 回归：直接范围字面量作为 for-in 来源时的计数循环快路径与
/// 「先物化到变量再迭代」的原路径在取值、顺序、控制流与异常时点上等价。
/// </summary>
[Collection("Sequential")]
public class RangeForInFastPathTests
{
    private static void RunInterpreter(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);
    }

    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "range_fastpath", ilInterp);
        ilAction();

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
    }

    private const string EquivalenceCode = """
        // 相同来源：直接字面量（快路径）与先物化到变量（原路径）逐项等价
        func sumVia(source) {
            total <- 0
            for i in source {
                total <- total + i
            }
            return total
        }

        func sumDirect(lo, hi) {
            total <- 0
            for i in [lo~<hi] {
                total <- total + i
            }
            return total
        }

        Assert.Equal(sumVia([0~<100]), sumDirect(0, 100))
        Assert.Equal(4950, sumDirect(0, 100))

        // 四种端点排除形式
        func rangeCountVia(source) {
            count <- 0
            for i in source {
                count <- count + 1
            }
            return count
        }
        Assert.Equal(rangeCountVia([1~5]), 5)
        func countDirect1() {
            count <- 0
            for i in [1~5] {
                count <- count + 1
            }
            return count
        }
        Assert.Equal(rangeCountVia([1~5]), countDirect1())
        func countDirect2() {
            count <- 0
            for i in [1~<5] {
                count <- count + 1
            }
            return count
        }
        Assert.Equal(rangeCountVia([1~<5]), countDirect2())
        func countDirect3() {
            count <- 0
            for i in [1>~5] {
                count <- count + 1
            }
            return count
        }
        Assert.Equal(rangeCountVia([1>~5]), countDirect3())
        func countDirect4() {
            count <- 0
            for i in [1>~<5] {
                count <- count + 1
            }
            return count
        }
        Assert.Equal(rangeCountVia([1>~<5]), countDirect4())
        Assert.Equal(3, countDirect4())

        // 步长（表达式求值一次）与降序
        step <- 1 + 2
        func steppedVia(source) {
            total <- 0
            for i in source {
                total <- total + i
            }
            return total
        }
        func steppedDirect(stepValue) {
            total <- 0
            for i in [10>~<1:stepValue] {
                total <- total + i
            }
            return total
        }
        Assert.Equal(steppedVia([10>~<1:3]), steppedDirect(step))
        Assert.Equal(11, steppedDirect(step))

        // 空范围
        func emptyCount() {
            count <- 0
            for i in [5>~5:2] {
                count <- count + 1
            }
            return count
        }
        Assert.Equal(0, emptyCount())

        // 字符范围与 UTF-16 顺序
        func charVia(source) {
            count <- 0
            last <- ''
            for c in source {
                count <- count + 1
                last <- c.ToStr()
            }
            return last
        }
        func charDirect() {
            count <- 0
            last <- ''
            for c in ['F'~<'A':2] {
                count <- count + 1
                last <- c.ToStr()
            }
            return last
        }
        Assert.Equal(charVia(['F'~<'A':2]), charDirect())
        Assert.Equal("B", charDirect())

        // 循环体内改写循环变量不影响下一轮取值
        func overwriteDirect() {
            total <- 0
            for i in [1~5] {
                total <- total + i
                i <- 100
            }
            return total
        }
        func overwriteVia(source) {
            total <- 0
            for i in source {
                total <- total + i
                i <- 100
            }
            return total
        }
        Assert.Equal(overwriteVia([1~5]), overwriteDirect())
        Assert.Equal(15, overwriteDirect())

        // break / continue 与带标号影响
        func controlDirect() {
            total <- 0
            for i in [0~10] {
                if (i == 5) {
                    break
                }
                if (i == 2) {
                    continue
                }
                total <- total + i
            }
            return total
        }
        func controlVia(source) {
            total <- 0
            for i in source {
                if (i == 5) {
                    break
                }
                if (i == 2) {
                    continue
                }
                total <- total + i
            }
            return total
        }
        Assert.Equal(controlVia([0~10]), controlDirect())
        Assert.Equal(8, controlDirect())

        // 非 for-in 位置仍物化为数组
        materialized <- [1~5]
        Assert.Equal(5, materialized.Length)
        Assert.Equal(5, materialized[4])

        // 步长非法：校验发生在循环体之前
        bodyRuns <- 0
        caughtStep <- 0
        try {
            for i in [1~5:0] {
                bodyRuns <- bodyRuns + 1
            }
        } catch (e) {
            caughtStep <- 1
        }
        Assert.Equal(1, caughtStep)
        Assert.Equal(0, bodyRuns)
        """;

    [Fact]
    public void DirectRangeForIn_Interpreter_MatchesMaterializedPath()
    {
        RunInterpreter(EquivalenceCode);
    }

    private const string CrossModeCode = """
        total <- 0
        for i in [0~<10] {
            total <- total + i
        }
        Assert.Equal(45, total)

        count <- 0
        last <- ''
        for c in ['A'~'C'] {
            count <- count + 1
            last <- c.ToStr()
        }
        Assert.Equal(3, count)
        Assert.Equal("C", last)
        """;

    [Fact]
    public void DirectRangeForIn_ThreeModes_BehaveConsistently()
    {
        RunAllThreeModes(CrossModeCode);
    }

    private const string HugeRangeCode = """
        bodyRuns <- 0
        caught <- 0
        try {
            for i in [0~2147483647] {
                bodyRuns <- bodyRuns + 1
            }
        } catch (e) {
            caught <- 1
        }
        Assert.Equal(1, caught)
        Assert.Equal(0, bodyRuns)
        """;

    [Fact(Timeout = 30000)]
    public async Task DirectRangeForIn_CountOverArrayLimit_ThrowsBeforeBody()
    {
        await Task.Yield();
        RunInterpreter(HugeRangeCode);
        // 原路径同样在物化阶段失败，二者错误时点一致
        var stored = """
            bodyRuns <- 0
            caught <- 0
            try {
                r <- [0~2147483647]
                for i in r {
                    bodyRuns <- bodyRuns + 1
                }
            } catch (e) {
                caught <- 1
            }
            Assert.Equal(1, caught)
            Assert.Equal(0, bodyRuns)
            """;
        RunInterpreter(stored);
    }
}
