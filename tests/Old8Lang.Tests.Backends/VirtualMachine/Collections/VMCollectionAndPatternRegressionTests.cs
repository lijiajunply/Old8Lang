using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Collections;

/// <summary>
/// VM 范围模式与集合聚合/选择器参数的回归测试。
/// </summary>
public class VMCollectionAndPatternRegressionTests
{
    private static string ExecuteVMCode(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        var compiler = new BytecodeCompiler();
        var bytecodeFile = compiler.Compile(ast);

        var originalOut = TestOutput.Out;
        using var stringWriter = new StringWriter { NewLine = "\n" };
        TestOutput.SetOut(stringWriter);

        try
        {
            var vm = new VM(bytecodeFile);
            vm.Execute();
            return stringWriter.ToString().Trim();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    [Fact]
    public void RangePattern_NonNumericInputs_AreNotMatched()
    {
        var output = ExecuteVMCode("""
            func rng(x:object):string {
                return switch x { case [1~3] -> "in" default -> "out" }
            }
            PrintLine(rng(true))
            PrintLine(rng("hi"))
            PrintLine(rng(2))
            PrintLine(rng(3.5))
            PrintLine(rng(null))
            """);

        Assert.Equal("out\nout\nin\nout\nout", output);
    }

    [Fact]
    public void SwitchRangeCase_MatchesIncludedValueAndRejectsOthers()
    {
        var output = ExecuteVMCode("""
            func sw(x:object):string {
                switch x { case [1~3] { return "in" } default { return "out" } }
            }
            PrintLine(sw(true))
            PrintLine(sw("hi"))
            PrintLine(sw(2))
            PrintLine(sw(3.5))
            PrintLine(sw(3))
            PrintLine(sw(0))
            """);

        Assert.Equal("out\nout\nin\nout\nin\nout", output);
    }

    [Fact]
    public void AggregateAndPredicateMethods_AcceptLanguageFunctions()
    {
        var output = ExecuteVMCode("""
            lst <- {1,2,3}
            PrintLine(lst.Aggregate((a,x)->a+x).ToStr())
            PrintLine(lst.Aggregate((a,x)->a+x, 10).ToStr())
            PrintLine(lst.First((x)->x>1).ToStr())
            PrintLine(lst.Last((x)->x>1).ToStr())
            func addFn(a:int, x:int):int { return a + x }
            PrintLine(lst.Aggregate(addFn).ToStr())
            """);

        Assert.Equal("6\n16\n2\n3\n6", output);
    }

    [Fact]
    public void TupleSelectorAggregates_UnwrapLanguageFunctionResults()
    {
        var output = ExecuteVMCode("""
            t <- (1,2,3)
            PrintLine(t.Sum((x)->x*2).ToStr())
            PrintLine(t.Average((x)->x*2).ToStr())
            PrintLine(t.Min((x)->x*2).ToStr())
            PrintLine(t.Max((x)->x*2).ToStr())
            """);

        Assert.Equal("12\n4\n2\n6", output);
    }

    [Fact]
    public void TupleIndexOf_WrapsNativeSearchArgument()
    {
        var output = ExecuteVMCode("""
            PrintLine((1,2,1).IndexOf(1).ToStr())
            """);

        Assert.Equal("0", output);
    }
}
