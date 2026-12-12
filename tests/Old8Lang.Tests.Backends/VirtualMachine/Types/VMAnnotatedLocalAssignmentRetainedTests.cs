using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.VirtualMachine.Types;

/// <summary>
/// 虚拟机函数内注解局部变量的后续赋值守卫（与解释器对齐）。
/// </summary>
[Collection("Sequential")]
public class VMAnnotatedLocalAssignmentRetainedTests
{
    private static void RunVm(string code)
    {
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        new VM(bytecodeFile).Execute();
    }

    [Fact]
    public void FunctionLocal_ReassignIncompatible_Throws()
    {
        const string code = """
            func f() -> void {
                x:int <- 1
                x <- "bad"
                PrintLine(x)
            }
            f()
            """;

        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var error = Assert.ThrowsAny<System.Exception>(() => new VM(bytecodeFile).Execute());
        Assert.Contains("类型不匹配", error.Message);
    }


    [Fact]
    public void FunctionLocal_DoubleToInt_Throws()
    {
        const string code = """
            func f() -> void {
                x:int <- 1
                x <- 2.5
                PrintLine(x)
            }
            f()
            """;

        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var error = Assert.ThrowsAny<System.Exception>(() => new VM(bytecodeFile).Execute());
        Assert.Contains("类型不匹配", error.Message);
    }

    [Fact]
    public void TopLevelAnnotatedReassignment_Throws()
    {
        // R06 契约：顶层绑定保留声明注解，后续写入持续遵守。
        const string code = """
            x:int <- 1
            x <- "hello"
            Assert.Equal("hello", x)
            """;

        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var error = Assert.ThrowsAny<System.Exception>(() => new VM(bytecodeFile).Execute());
        Assert.Contains("类型不匹配", error.Message);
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

        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var error = Assert.ThrowsAny<System.Exception>(() => new VM(bytecodeFile).Execute());
        Assert.Contains("类型不匹配", error.Message);
    }


    [Fact]
    public void GuardCaughtInCallee_DoesNotPolluteCallerOperandStack()
    {
        // 守卫抛出前若不弹掉 Dup 副本，catch 后残值会顶替调用方已压入的实参。
        const string code = """
            func thrower() -> int {
                x:int <- 5
                try {
                    x <- "bad"
                } catch (e) {
                }
                return x
            }
            Assert.Equal(5, thrower())
            """;

        new VM(CompileHelper.CompileToBytecode(code)).Execute();
    }

    [Fact]
    public void Parameter_DoubleArgumentToIntParameter_Throws()
    {
        const string code = """
            func takeInt(x:int) -> void {
                PrintLine(x)
            }
            takeInt(2.5)
            """;

        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var error = Assert.ThrowsAny<System.Exception>(() => new VM(bytecodeFile).Execute());
        Assert.Contains("类型不匹配", error.Message);
    }
}
