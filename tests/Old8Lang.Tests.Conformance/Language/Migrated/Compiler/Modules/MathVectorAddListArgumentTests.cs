using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// Math.VectorAdd 接受语言二维列表实参的三模式回归（Todo 631）。
/// 语言列表在宿主侧是 <c>List&lt;object&gt;</c>，修复前强转 <c>double[][]</c> 失败会抛宿主
/// InvalidCastException，语言 try/catch 无法捕获；现在正常二维列表可求和，
/// 维度不符 / 非数值 / 非列表实参都以语言参数错误被捕获。
/// </summary>
public class MathVectorAddListArgumentTests
{
    private static string Capture(Action action)
    {
        var previous = TestOutput.Out;
        using var writer = new StringWriter();
        try
        {
            TestOutput.SetOut(writer);
            action();
        }
        finally
        {
            TestOutput.SetOut(previous);
        }

        return writer.ToString();
    }

    private static string[] RunAllThreeModes(string code)
    {
        return
        [
            Capture(() =>
            {
                var interpreter = new LangInterpreter();
                interpreter.Build(code).Run(interpreter.Manager);
            }),
            Capture(() =>
            {
                var interpreter = new LangInterpreter();
                Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "math_vector_add", interpreter)();
            }),
            Capture(() =>
            {
                var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
                new VM(bytecode).Execute();
            })
        ];
    }

    private static void AssertAllModesOutput(string code, params string[] expectedLines)
    {
        var outputs = RunAllThreeModes(code);
        for (int mode = 0; mode < outputs.Length; mode++)
        {
            foreach (var expected in expectedLines)
            {
                Assert.True(outputs[mode].Contains(expected),
                    $"模式 {mode} 的输出不含 '{expected}'：{outputs[mode]}");
            }
        }
    }

    [Fact]
    public void VectorAdd_WithTwoDimensionalList_SumsComponentwiseAcrossModes()
    {
        AssertAllModesOutput("""
            import Math
            sum <- Math.VectorAdd({{1.0, 2.0}, {3.0, 4.0}})
            PrintLine("sum=" + sum.ToStr())
            """, "sum=[4, 6]");
    }

    [Fact]
    public void VectorAdd_InvalidArguments_AreCaughtByLanguageAcrossModes()
    {
        AssertAllModesOutput("""
            import Math
            caught <- 0
            try { Math.VectorAdd({{1.0, 2.0}, {3.0}}) } catch (e) { caught <- caught + 1 }
            try { Math.VectorAdd({{1.0, 2.0}, {3.0, "x"}}) } catch (e) { caught <- caught + 1 }
            try { Math.VectorAdd("abc") } catch (e) { caught <- caught + 1 }
            PrintLine("caught=" + caught.ToStr())
            """, "caught=3");
    }
}
