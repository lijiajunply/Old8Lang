using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 复审修复回归：字典 GetOrAdd 的 null 键在 IL/VM 都先于工厂调用报错，保持副作用顺序一致。
/// </summary>
public class ReviewFixRegressionTests
{
    [Fact]
    public void L1_GetOrAddNullKey_RejectsBeforeFactory_ThreeModes()
    {
        const string code = """
            calls <- 0
            func Factory() -> int {
                calls <- calls + 1
                return 1
            }
            d <- {"seed": 0}
            caught <- false
            try {
                d.GetOrAdd(null, Factory)
            } catch (e) {
                caught <- true
            }
            PrintLine(caught.ToStr() + ":" + calls.ToStr())
            """;

        Assert.Equal("true:0\n", RunInterpreter(code));
        Assert.Equal("true:0\n", RunIl(code));
        Assert.Equal("true:0\n", RunVm(code));
    }

    private static string RunInterpreter(string code)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            var interpreter = new LangInterpreter();
            interpreter.Build(code).Run(interpreter.Manager);
            return writer.ToString();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunIl(string code)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            var interpreter = new LangInterpreter();
            var action = Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "review_l1", interpreter);
            writer.GetStringBuilder().Clear();
            action();
            return writer.ToString();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunVm(string code)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            var interpreter = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(interpreter.Build(code));
            new VM(bytecode).Execute();
            return writer.ToString();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }
}
