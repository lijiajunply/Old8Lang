using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.VirtualMachine.ErrorHandling;

/// <summary>
/// VM break/continue（编译为 Jump）跳出 try/catch 区域前的 finally 派发。
/// 对应 changes/Todo.md「VM：`break` 退出 `try` 时跳过同级 `finally`」。
/// </summary>
[Collection("Sequential")]
public class VMBreakFinallyUnwindTests
{
    private static string ExecuteVmCode(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        var compiler = new BytecodeCompiler();
        var bytecodeFile = compiler.Compile(ast);

        var originalOut = Console.Out;
        using var stringWriter = new StringWriter();
        Console.SetOut(stringWriter);

        try
        {
            var vm = new VM(bytecodeFile);
            vm.Execute();
            return stringWriter.ToString().Trim();
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    private static string[] Lines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .ToArray();

    [Fact]
    public void BreakAndContinueInsideTry_RunSiblingFinally()
    {
        const string code = @"
            total <- 0
            for i <- 0, i < 3, i++ {
                try {
                    if (i == 2) {
                        break
                    }
                    total <- total + 10
                } finally {
                    total <- total + 1
                }
            }
            PrintLine(""break="" + total.ToStr())

            cont <- 0
            for i <- 0, i < 3, i++ {
                try {
                    if (i == 1) {
                        continue
                    }
                    cont <- cont + 10
                } finally {
                    cont <- cont + 1
                }
            }
            PrintLine(""continue="" + cont.ToStr())
        ";

        Assert.Equal(["break=23", "continue=23"], Lines(ExecuteVmCode(code)));
    }

    [Fact]
    public void BreakInsideCatch_RunsFinally()
    {
        // catch 分支里的 break 同样要离开保护区，finally 必须执行且只执行一次
        const string code = @"
            total <- 0
            for i <- 0, i < 2, i++ {
                try {
                    throw ""boom""
                } catch (e) {
                    if (i == 0) {
                        break
                    }
                    total <- total + 1000
                } finally {
                    total <- total + 10
                }
            }
            PrintLine(""caught-break="" + total.ToStr())
        ";

        Assert.Equal(["caught-break=10"], Lines(ExecuteVmCode(code)));
    }

    [Fact]
    public void NestedLoopsAndNestedFinallys_RunInnerToOuterOnce()
    {
        // 内层 break 依次展开内层 finally（+100）与外层 finally（+1000），各一次
        const string code = @"
            nested <- 0
            for i <- 0, i < 3, i++ {
                try {
                    for j <- 0, j < 3, j++ {
                        try {
                            if (j == 1) {
                                break
                            }
                            nested <- nested + 1
                        } finally {
                            nested <- nested + 100
                        }
                    }
                } finally {
                    nested <- nested + 1000
                }
            }
            PrintLine(""nested="" + nested.ToStr())
        ";

        // 每轮外层循环：内层体执行 1 次（+1、+100）、break 再展开内层 finally（+100）、
        // 随后外层 finally（+1000）→ 1201，三轮共 3603
        Assert.Equal(["nested=3603"], Lines(ExecuteVmCode(code)));
    }

    [Fact]
    public void BreakInsideForeachWithTryFinally_RunsFinallyPerIteration()
    {
        // foreach 的迭代器释放区域与用户 finally 互不干扰：break 时用户 finally 恰好执行一次
        const string code = @"
            total <- 0
            items <- {1, 2, 3, 4}
            for x in items {
                try {
                    if (x == 3) {
                        break
                    }
                    total <- total + x
                } finally {
                    total <- total + 100
                }
            }
            PrintLine(""foreach="" + total.ToStr())
        ";

        Assert.Equal(["foreach=303"], Lines(ExecuteVmCode(code)));
    }

    [Fact]
    public void BreakWhoseTargetStaysInsideTry_DoesNotRunFinallyEarly()
    {
        // 循环本身在 try 内：break 目标不离开保护区，finally 只在 try 结束时执行一次
        const string code = @"
            total <- 0
            try {
                for i <- 0, i < 5, i++ {
                    if (i == 2) {
                        break
                    }
                    total <- total + 1
                }
                total <- total + 100
            } finally {
                total <- total + 1000
            }
            PrintLine(""inside="" + total.ToStr())
        ";

        Assert.Equal(["inside=1102"], Lines(ExecuteVmCode(code)));
    }

    [Fact]
    public void ThrowInsideFinally_SupersedesBreak()
    {
        const string code = @"
            caught <- 0
            try {
                for i <- 0, i < 3, i++ {
                    try {
                        break
                    } finally {
                        throw ""from-finally""
                    }
                }
            } catch (e) {
                if (e.ToStr() == ""from-finally"") {
                    caught <- caught + 1
                }
            }
            PrintLine(""throw="" + caught.ToStr())
        ";

        Assert.Equal(["throw=1"], Lines(ExecuteVmCode(code)));
    }

    [Fact]
    public void ReturnInsideFinally_OverridesBreak()
    {
        // C# 语义：finally 中的 return 覆盖 break；解释器同样是 8（IL 在该组合下另有差异，不在本用例范围）
        const string code = @"
            func pick() -> int {
                for i <- 0, i < 3, i++ {
                    try {
                        break
                    } finally {
                        return 8
                    }
                }
                return 0
            }
            PrintLine(""return="" + pick().ToStr())
        ";

        Assert.Equal(["return=8"], Lines(ExecuteVmCode(code)));
    }

    [Fact]
    public void BreakInsideTryFinally_KeepsReturnAndThrowUnwindBehaviour()
    {
        // 回归保护：同一函数里 return / throw 的 finally 展开不应被 break 展开逻辑影响
        const string code = @"
            func earlyReturn() -> int {
                total <- 0
                for i <- 0, i < 3, i++ {
                    try {
                        return total + 1
                    } finally {
                        total <- total + 10
                    }
                }
                return 0
            }
            PrintLine(""ret="" + earlyReturn().ToStr())

            seen <- 0
            try {
                for i <- 0, i < 3, i++ {
                    try {
                        if (i == 1) {
                            throw ""mid""
                        }
                        seen <- seen + 1
                    } finally {
                        seen <- seen + 10
                    }
                }
            } catch (e) {
                seen <- seen + 1000
            }
            PrintLine(""thrown="" + seen.ToStr())
        ";

        Assert.Equal(["ret=1", "thrown=1021"], Lines(ExecuteVmCode(code)));
    }

    [Fact]
    public void BreakUnwind_RunsFinallyOncePerIteration()
    {
        const string code = @"
            func count() -> int {
                hits <- 0
                for i <- 0, i < 4, i++ {
                    try {
                        if (i == 2) {
                            break
                        }
                    } finally {
                        hits <- hits + 1
                    }
                }
                return hits
            }
            PrintLine(""hits="" + count().ToStr())
        ";

        // i=0、i=1 与 break 所在的 i=2 各执行一次 finally
        Assert.Equal(["hits=3"], Lines(ExecuteVmCode(code)));
    }
}
