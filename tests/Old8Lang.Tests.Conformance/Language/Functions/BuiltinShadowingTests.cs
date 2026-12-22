using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Functions;

/// <summary>
/// T16 回归：词法用户绑定优先于同名内置函数；
/// 未遮蔽的内置与类型注解中的内置类型名解析独立。
/// </summary>
public class BuiltinShadowingTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Compiler.Compiler.Compile(ilInterp.Build(code), "builtin_shadow", ilInterp);
        ilAction();

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
    }

    private const string ShadowCode = """
        func double(x:int) -> int {
            return x * 2
        }

        func area(r:double) -> double {
            return r * r
        }

        a <- double(5)
        c <- double(4)
        d <- double(x: 6)
        e <- Double("3.5")

        Assert.Equal(10, a)
        Assert.Equal(8, c)
        Assert.Equal(12, d)
        Assert.Equal(3.5, e)
        Assert.Equal(6.25, area(2.5))
        """;

    private const string LocalShadowErrorCode = """
        func shadowLocal() -> int {
            double <- 3
            return double(5)
        }

        PrintLine(shadowLocal().ToStr())
        """;

    [Fact]
    public void UserFunction_ShadowsBuiltin_AcrossThreeModes()
    {
        RunAllThreeModes(ShadowCode);
    }

    [Fact]
    public void LocalVariableShadowsBuiltin_CallDoesNotFallBackToBuiltin_AcrossThreeModes()
    {
        var interp = new LangInterpreter();
        var interpreterProgram = interp.Build(LocalShadowErrorCode);
        var interpreterError = Assert.Throws<InvalidOperationError>(() => interpreterProgram.Run(interp.Manager));
        Assert.Contains("不可调用", interpreterError.Message);
        Assert.Contains("double", interpreterError.Message);

        var ilInterp = new LangInterpreter();
        var ilAction = Compiler.Compiler.Compile(
            ilInterp.Build(LocalShadowErrorCode), "local_shadow_error", ilInterp);
        var ilError = Assert.Throws<TypeError>(ilAction);
        Assert.Contains("不可调用", ilError.Message);
        Assert.Contains("double", ilError.Message);

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(LocalShadowErrorCode));
        var vmError = Assert.Throws<TypeError>(() => new Bytecode.VM.VirtualMachine(bytecodeFile).Execute());
        Assert.Contains("非函数", vmError.Message);
        Assert.Contains("double", vmError.Message);
    }
}
