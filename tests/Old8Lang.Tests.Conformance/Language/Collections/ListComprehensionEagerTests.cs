using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Language;

/// <summary>
/// T14 回归：IL 模式的列表推导式与解释器 / 虚拟机一致，立即求值并收集为列表，
/// 覆盖投影、筛选、嵌套 for、外层变量捕获、副作用时序、投影异常与内联使用。
/// </summary>
[Collection("Sequential")]
public class ListComprehensionEagerTests
{
    private static void RunAllThreeModes(string code)
    {
        // 1. 解释器模式
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        // 2. IL 编译模式（保留 IL 验证，确保生成代码合法）
        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "list_comprehension_eager", ilInterp);
        ilAction();

        // 3. 虚拟机模式
        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
    }

    private const string MatrixCode = """
        // 基础投影
        r1 <- [x * 2 for x in [1, 2, 3]]
        Assert.Equal(3, r1.Length)
        Assert.Equal(2, r1[0])
        Assert.Equal(6, r1[2])

        // 条件筛选
        r2 <- [x for x in [1~10] if x % 2 == 0]
        Assert.Equal(5, r2.Length)
        Assert.Equal(10, r2[4])

        // 嵌套 for 子句
        r3 <- [x * 10 + y for x in [1, 2] for y in [3, 4]]
        Assert.Equal(4, r3.Length)
        Assert.Equal(13, r3[0])
        Assert.Equal(24, r3[3])

        // 外层变量参与投影
        factor <- 5
        r4 <- [x * factor for x in [1~3]]
        Assert.Equal(15, r4[2])

        // 立即求值：构造完成时副作用已发生
        events <- {}
        func mark(n: int) -> int {
            events.Add(n)
            return n
        }
        r5 <- [mark(x) for x in [1~3]]
        Assert.Equal(3, events.Count())
        Assert.Equal(3, r5.Length)

        // 投影异常向外传播，可被捕获
        caught <- 0
        try {
            bad <- [x / 0 for x in [1, 2, 3]]
        } catch (e) {
            caught <- 1
        }
        Assert.Equal(1, caught)

        // 推导式内联 .Length（作为条件表达式；作为调用实参的形态见 .old8 用例）
        n1 <- [x + 1 for x in [1, 2, 3]].Length
        Assert.Equal(3, n1)
        ok <- 0
        if [x for x in [1, 2, 3]].Length == 3 {
            ok <- 1
        }
        Assert.Equal(1, ok)
        """;

    [Fact]
    public void ListComprehension_EagerEvaluation_AcrossThreeModes()
    {
        RunAllThreeModes(MatrixCode);
    }
}
