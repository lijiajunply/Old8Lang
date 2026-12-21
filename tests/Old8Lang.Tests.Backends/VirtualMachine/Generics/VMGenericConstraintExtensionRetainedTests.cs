using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Generics;

/// <summary>
/// 虚拟机模式泛型约束扩展测试
/// 测试 new()、class、struct 和类型参数约束在虚拟机模式下的功能
/// </summary>
public class VMGenericConstraintExtensionRetainedTests
{
    #region new() 约束测试


    [Fact]
    public void NewConstraint_ClassWithNewConstraint_ExecutesCorrectly()
    {
        // 测试类中的 new() 约束在虚拟机中执行
        var code = @"
            class Factory<T: new()> {
                public defaultValue:T

                func init(v:T) -> void {
                    this.defaultValue <- v
                }

                func getDefault() -> T {
                    return this.defaultValue
                }
            }

            factory <- Factory<string>(""default"")
            result <- factory.getDefault()
        ";

        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result);
        Assert.Equal("default", result);
    }


    #endregion

    #region class 约束测试




    #endregion

    #region struct 约束测试




    #endregion

    #region 多约束组合测试


    [Fact]
    public void MultipleConstraints_WithTypeName_ExecutesCorrectly()
    {
        // 测试约束与类型名称组合在虚拟机中执行
        var code = @"
            interface IProcessor {
                func process() -> int
            }

            class MyProcessor {
                public value:int

                func init(v:int) -> void {
                    this.value <- v
                }

                func process() -> int {
                    return this.value * 2
                }
            }

            func execute<T: class & IProcessor>(item:T) -> int {
                return item.process()
            }

            processor <- MyProcessor(10)
            result <- execute<MyProcessor>(processor)
        ";

        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result);
        Assert.Equal(20, result);
    }


    #endregion

    #region 复杂场景测试




    #endregion

    #region 约束验证错误测试

    [Fact]
    public void StructConstraint_WithReferenceType_ShouldThrowError()
    {
        // 测试 struct 约束传入引用类型应该报错
        var code = @"
            func processValue<T: struct>(item:T) -> T {
                return item
            }

            // string 是引用类型，不满足 struct 约束
            result <- processValue<string>(""test"")
        ";

        var exception = Record.Exception(() =>
        {
            var bytecodeFile = CompileHelper.CompileToBytecode(code);
            var vm = new VM(bytecodeFile);
            vm.Execute();
        });

        // 应该抛出约束验证错误
        Assert.NotNull(exception);
    }

    [Fact]
    public void ClassConstraint_WithValueType_ShouldThrowError()
    {
        // 测试 class 约束传入值类型应该报错
        var code = @"
            func processRef<T: class>(item:T) -> T {
                return item
            }

            // int 是值类型，不满足 class 约束
            result <- processRef<int>(42)
        ";

        var exception = Record.Exception(() =>
        {
            var bytecodeFile = CompileHelper.CompileToBytecode(code);
            var vm = new VM(bytecodeFile);
            vm.Execute();
        });

        // 应该抛出约束验证错误
        Assert.NotNull(exception);
    }

    #endregion
}
