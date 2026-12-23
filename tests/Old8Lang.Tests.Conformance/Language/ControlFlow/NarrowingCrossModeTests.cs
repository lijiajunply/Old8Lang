using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

/// <summary>可空参数经提前返回与 conjunction 收窄后，三模式均可按非空类型继续计算。</summary>
public class NarrowingCrossModeTests
{
    private const string Source = """
        func addOne(x:int?):int {
            if x == null { return 0 }
            return x + 1
        }
        func both(a:string?, b:string?):int {
            if a == null or b == null { return -1 }
            return a.Length + b.Length
        }
        Assert.Equal(5, addOne(4))
        Assert.Equal(0, addOne(null))
        Assert.Equal(3, both("a", "bc"))
        Assert.Equal(-1, both("a", null))
        PrintLine("ok")
        """;

    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Trim();
    }

    [Fact]
    public void Narrowing_AcrossThreeModes()
    {
        var interpreter = Capture(() =>
        {
            var interp = new LangInterpreter();
            interp.Build(Source).Run(interp.Manager);
        });
        var il = Capture(() =>
        {
            var ilInterp = new LangInterpreter();
            Compiler.Compiler.Compile(ilInterp.Build(Source), "narrowing_case", ilInterp)();
        });
        var vm = Capture(() =>
        {
            var vmInterp = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(vmInterp.Build(Source));
            new Bytecode.VM.VirtualMachine(bytecode).Execute();
        });

        Assert.Equal("ok", interpreter);
        Assert.Equal("ok", il);
        Assert.Equal("ok", vm);
    }
}
