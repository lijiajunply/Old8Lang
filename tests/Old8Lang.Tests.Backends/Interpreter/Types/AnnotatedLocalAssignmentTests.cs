using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Interpreter.Types;

/// <summary>
/// 函数内注解局部变量的后续赋值校验（与 VM 的局部类型守卫对齐）。
/// </summary>
public class AnnotatedLocalAssignmentTests
{
    private static void RunInterpreter(string code)
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
    }

    [Fact]
    public void FunctionLocal_ReassignIncompatible_ThrowsTypeError()
    {
        const string code = """
            func f() -> void {
                x:int <- 1
                x <- "bad"
                PrintLine(x)
            }
            f()
            """;

        var interpreter = new LangInterpreter();
        var error = Assert.Throws<TypeError>(() => interpreter.Build(code).Run(interpreter.Manager));
        Assert.Contains("变量 'x' 赋值类型不匹配", error.Message);
    }

    [Fact]
    public void FunctionLocal_IntToDouble_Allowed()
    {
        RunInterpreter("""
            func f() -> string {
                x:double <- 1.0
                x <- 2
                return x.ToStr()
            }
            Assert.Equal("2", f())
            """);
    }

    [Fact]
    public void FunctionLocal_DoubleToInt_ThrowsTypeError()
    {
        const string code = """
            func f() -> void {
                x:int <- 1
                x <- 2.5
                PrintLine(x)
            }
            f()
            """;

        var interpreter = new LangInterpreter();
        Assert.Throws<TypeError>(() => interpreter.Build(code).Run(interpreter.Manager));
    }

    [Fact]
    public void TopLevelAnnotatedReassignment_ThrowsTypeError()
    {
        // R06 契约：顶层绑定保留声明注解，后续写入持续遵守。
        const string code = """
            x:int <- 1
            x <- "hello"
            Assert.Equal("hello", x)
            """;

        var interpreter = new LangInterpreter();
        var error = Assert.Throws<TypeError>(() => interpreter.Build(code).Run(interpreter.Manager));
        Assert.Contains("变量 'x' 赋值类型不匹配", error.Message);
    }

    [Fact]
    public void TopLevelBlockAnnotatedReassignment_ThrowsTypeError()
    {
        const string code = """
            result <- ""
            if true {
                x:int <- 1
                x <- "bad"
                result <- x
            }
            PrintLine(result)
            """;

        var interpreter = new LangInterpreter();
        var error = Assert.Throws<TypeError>(() => interpreter.Build(code).Run(interpreter.Manager));
        Assert.Contains("变量 'x' 赋值类型不匹配", error.Message);
    }

    [Fact]
    public void ClosureWriteback_CheckedAgainstOuterAnnotation()
    {
        // G1 契约：闭包写回外层带注解局部同样按注解校验（不再豁免）。
        const string code = """
            func f() -> string {
                x:int <- 1
                g <- () -> { x <- "s"; return 0 }
                g()
                return x.ToStr()
            }
            Assert.Equal("1", f())
            """;

        var interpreter = new LangInterpreter();
        var error = Assert.Throws<TypeError>(() => interpreter.Build(code).Run(interpreter.Manager));
        Assert.Contains("变量 'x' 赋值类型不匹配", error.Message);
    }

    [Fact]
    public void FunctionLocal_DoubleAnnotation_AcceptsIntLiteral()
    {
        RunInterpreter("""
            func f() -> int {
                x:double <- 1
                return x
            }
            Assert.Equal(1, f())
            """);
    }

    [Fact]
    public void Parameter_IntArgumentToDoubleParameter_Allowed()
    {
        RunInterpreter("""
            func takeDouble(x:double) -> string {
                return x.ToStr()
            }
            Assert.Equal("1", takeDouble(1))
            """);
    }

    [Fact]
    public void Parameter_DoubleArgumentToIntParameter_ThrowsTypeError()
    {
        const string code = """
            func takeInt(x:int) -> void {
                PrintLine(x)
            }
            takeInt(2.5)
            """;

        var interpreter = new LangInterpreter();
        Assert.Throws<TypeError>(() => interpreter.Build(code).Run(interpreter.Manager));
    }
}
