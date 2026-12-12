using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.Hosting;

namespace Old8Lang.Tests.Compiler.Functions;

/// <summary>
/// 递归的嵌套具名函数捕获外层局部变量（Todo 898）的 IL 回归测试：
/// 自引用路径必须先登记自身委托槽位再收集捕获，否则「变量未声明」会在捕获分析阶段中断。
/// 解释器的同名能力属于解释后端自有闭包实现，不在本组 IL 断言范围内。
/// </summary>
[Collection("Sequential")]
public class NestedRecursiveClosureCaptureTests
{
    private static int RunIlInt(string code)
    {
        var host = new Old8HostBuilder().Build();
        var interp = host.CreateInterpreter();
        var ast = interp.Build(code);
        var action = Old8Lang.Compiler.Compiler.Compile(ast, "nested_recursive_closure_test.old8", interp);
        action();
        var value = interp.Manager.GetValue(new LangId("result"));
        return Assert.IsType<IntLangValue>(value).Value;
    }

    private static int RunVmInt(string code)
    {
        var host = new Old8HostBuilder().Build();
        var interp = host.CreateInterpreter();
        var ast = interp.Build(code);
        var bytecode = new BytecodeCompiler().Compile(ast);
        var vm = new Bytecode.VM.VirtualMachine(bytecode);
        vm.Execute();
        return Convert.ToInt32(vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void RecursiveNestedFunction_ReadsCapturedOuterLocal_ProducesFactorial()
    {
        const string code = """
            func fact(n:int) -> object {
                offset <- 1
                func go(k:int) -> int {
                    if (k <= 1) { return offset }
                    return k * go(k - 1)
                }
                return go
            }
            result:int <- fact(0)(5)
            """;

        Assert.Equal(120, RunIlInt(code));
        Assert.Equal(120, RunVmInt(code));
    }

    [Fact]
    public void RecursiveNestedFunction_WritesCapturedOuterLocal_AccumulatesAcrossCalls()
    {
        const string code = """
            func accum(n:int) -> object {
                total <- 0
                func step(k:int) -> int {
                    if (k <= 0) { return total }
                    total <- total + k
                    return step(k - 1)
                }
                step(n)
                return step
            }
            f <- accum(5)
            f(0)
            result:int <- f(3)
            """;

        // 首次 5+4+3+2+1=15，逃逸后再次 3+2+1=6，共享捕获单元跨调用保留写回。
        Assert.Equal(21, RunIlInt(code));
        Assert.Equal(21, RunVmInt(code));
    }

    [Fact]
    public void NonCapturingRecursiveNestedFunction_KeepsStandaloneMethodPath()
    {
        const string code = """
            func outer(n:int) -> int {
                func fib(k:int) -> int {
                    if (k <= 1) { return k }
                    return fib(k - 1) + fib(k - 2)
                }
                return fib(n)
            }
            result:int <- outer(10)
            """;

        Assert.Equal(55, RunIlInt(code));
        Assert.Equal(55, RunVmInt(code));
    }
}
