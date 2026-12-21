using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Threading;

/// <summary>
/// IL 模式下并发整数实参的运行时校验：非整数实参不再生成无效 IL。
/// </summary>
[Collection("Sequential")]
public class AtomicIntArgumentValidationIlTests
{
    [Fact]
    public void AtomicIntCreate_WithStringArgument_IsCatchableLanguageError()
    {
        const string code = """
            caught <- 0
            try { AtomicIntCreate("x") } catch (e) { caught <- caught + 1 }
            PrintLine("caught=" + caught.ToStr())
            """;

        Assert.Contains("caught=1", CompileAndRun(code));
    }

    [Fact]
    public void AtomicIntNumericArguments_StillWork()
    {
        const string code = """
            id <- AtomicIntCreate(5)
            AtomicIntAdd(id, 3)
            PrintLine("value=" + AtomicIntGet(id).ToStr())
            AtomicIntDispose(id)
            """;

        Assert.Contains("value=8", CompileAndRun(code));
    }

    private static string CompileAndRun(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);

        Old8Lang.Compiler.Compiler.IlVerificationEnabled = false;
        try
        {
            Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter)();
        }
        finally
        {
            Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;
            TestOutput.SetOut(originalOut);
        }

        return writer.ToString().Trim();
    }
}
