using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Compiler;

/// <summary>
/// 解析期行终止与作用域契约的跨模式回归：
/// 1. 换行开头的 '[' 开启新语句，上一行表达式必须终止，同一行的索引访问保持可用；
/// 2. '|>' 的右侧目标必须与 '|>' 同行，否则三模式在解析期报 SYNTAX_ERROR；
/// 3. 顶层 defer 在三模式解析期被拒绝，函数体内的 defer 仍正常执行。
/// </summary>
[Collection("Sequential")]
public class ParserLineAndScopeContractTests
{
    private static string CaptureOutput(Action execute)
    {
        var originalOut = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            execute();
            return writer.ToString().Trim();
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    private static string[] RunAllThreeModes(string code)
    {
        // IL 编译阶段会输出编译信息，先编译再捕获执行输出，保证三种模式只比较程序输出
        var ilInterpreter = new LangInterpreter();
        var ilProgram = Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter);
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));

        return
        [
            CaptureOutput(() =>
            {
                var interpreter = new LangInterpreter();
                interpreter.Build(code).Run(interpreter.Manager);
            }),
            CaptureOutput(ilProgram),
            CaptureOutput(() => new VM(bytecode).Execute())
        ];
    }

    private static void AssertAllModesRejectAtParse(string code, string expectedFragment)
    {
        var interpreterError = Assert.ThrowsAny<SyntaxError>(() => new LangInterpreter().Build(code));
        Assert.Contains(expectedFragment, interpreterError.Message);

        var ilInterpreter = new LangInterpreter();
        var ilError = Assert.ThrowsAny<SyntaxError>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter));
        Assert.Contains(expectedFragment, ilError.Message);

        var vmError = Assert.ThrowsAny<SyntaxError>(() =>
            new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
        Assert.Contains(expectedFragment, vmError.Message);
    }

    [Fact]
    public void NewLineBracketAfterCall_StartsNewDestructuringStatement_AllModes()
    {
        const string code = """
            arr <- [1, 2, 3]
            x <- 5
            PrintLine(x.ToStr())
            [head, ..tail] <- [4, 5, 6]
            PrintLine(head.ToStr())
            """;

        var outputs = RunAllThreeModes(code);

        Assert.All(outputs, output => Assert.Equal("5\n4", output));
    }

    [Fact]
    public void NewLineBracketAfterIdentifier_EndsPreviousExpression_AllModes()
    {
        const string code = """
            arr <- [1, 2, 3]
            y <- arr
            [head] <- [9]
            PrintLine(head.ToStr())
            PrintLine(y.Length.ToStr())
            """;

        var outputs = RunAllThreeModes(code);

        Assert.All(outputs, output => Assert.Equal("9\n3", output));
    }

    [Fact]
    public void SameLineIndexing_StillWorks_AllModes()
    {
        const string code = """
            arr <- [1, 2, 3]
            PrintLine(arr[0].ToStr())
            nested <- [[1, 2], [3, 4]]
            PrintLine(nested[1][0].ToStr())
            PrintLine(arr[1:3].Length.ToStr())
            """;

        var outputs = RunAllThreeModes(code);

        Assert.All(outputs, output => Assert.Equal("1\n3\n2", output));
    }

    [Fact]
    public void DanglingPipelineTargetOnNextLine_RejectedAtParse_AllModes()
    {
        const string code = "r <- 5 |>\nPrintLine(\"x\")";

        AssertAllModesRejectAtParse(code, "同一行");
    }

    [Fact]
    public void PipelineTargetOnSameLine_StillWorks_AllModes()
    {
        const string code = """
            func twice(x:int) -> int {
                return x * 2
            }
            r <- 5 |> twice
            PrintLine(r.ToStr())
            """;

        var outputs = RunAllThreeModes(code);

        Assert.All(outputs, output => Assert.Equal("10", output));
    }

    [Fact]
    public void TopLevelDefer_RejectedAtParse_AllModes()
    {
        const string code = "defer PrintLine(\"d\")\nPrintLine(\"body\")";

        AssertAllModesRejectAtParse(code, "defer");
    }

    [Fact]
    public void DeferInsideFunctionBody_StillWorks_AllModes()
    {
        const string code = """
            func f() {
                defer PrintLine("d")
                PrintLine("body")
            }
            f()
            """;

        var outputs = RunAllThreeModes(code);

        Assert.All(outputs, output => Assert.Equal("body\nd", output));
    }
}
