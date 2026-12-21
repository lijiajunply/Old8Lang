using Old8Lang.Error;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Functions;

/// <summary>
/// 虚拟机函数装饰器测试
/// </summary>
/// <remarks>
/// 装饰器的语义是：定义函数时把原函数交给装饰器，再把装饰器的返回值写回同名绑定，
/// 之后按名字调用拿到的就是包装后的函数。虚拟机里有两处会让它失效：
/// 一是包装函数捕获不到“被装饰的函数”这个外部变量（闭包捕获分析漏掉了调用表达式里的标识符），
/// 二是调用点按函数索引直达函数体、绕过运行期被改写过的全局绑定。
/// 本文件覆盖这两条路径以及常见的装饰器写法。
/// </remarks>
public class VMDecoratorRetainedTests
{
    private static object? Execute(string code)
    {
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();
        return vm.GetGlobalVariable("result");
    }


















    [Fact]
    public void Decorator_NotReturningFunction_ThrowsOnCall()
    {
        var code = @"
            func badDecorator(f) {
                return 123
            }

            @badDecorator
            func test(x:int) -> int {
                return x
            }

            result <- test(5)
        ";

        Assert.Throws<TypeError>(() => Execute(code));
    }

    [Fact]
    public void Decorator_WithArgumentsNotReturningFunction_ThrowsOnCall()
    {
        var code = @"
            func badDecorator(timeout) {
                return 123
            }

            @badDecorator(timeout: 60)
            func test(x:int) -> int {
                return x
            }

            result <- test(5)
        ";

        Assert.Throws<TypeError>(() => Execute(code));
    }


    [Fact]
    public void Decorator_OnNestedFunction_WorksCorrectly()
    {
        var code = @"
            func twice(f) {
                return (x) -> f(x) * 2
            }

            func outer(x:int) -> int {
                @twice
                func inner(y:int) -> int {
                    return y + 1
                }
                return inner(x)
            }

            result <- outer(5)
        ";

        // inner(5) = 6，装饰后 12
        Assert.Equal(12, Execute(code));
    }


    [Fact]
    public void DecoratedFunction_SerializedAndReloaded_KeepsDecorator()
    {
        var code = @"
            func twice(f) {
                return (x) -> f(x) * 2
            }

            @twice
            func getValue(x:int) -> int {
                return x
            }

            result <- getValue(5)
        ";

        var bytecodeFile = CompileHelper.CompileToBytecode(code);

        var path = Path.Combine(Path.GetTempPath(), $"o8decorator_{Guid.NewGuid():N}.o8bc");
        try
        {
            bytecodeFile.SaveToFile(path);
            var reloaded = Bytecode.BytecodeFile.LoadFromFile(path);

            var vm = new VM(reloaded);
            vm.Execute();

            Assert.Equal(10, vm.GetGlobalVariable("result"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
