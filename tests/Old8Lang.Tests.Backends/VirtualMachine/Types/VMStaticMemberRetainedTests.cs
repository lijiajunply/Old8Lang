using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.VirtualMachine.Types;

/// <summary>
/// 虚拟机静态成员测试
/// 测试静态字段、静态方法和静态构造函数
/// </summary>
[Collection("Sequential")]
public class VMStaticMemberRetainedTests
{








    [Fact]
    public void StaticMethod_ChainedCalls_ExecutesCorrectly()
    {
        // Arrange
        var code = @"
            class Calculator {
                public static func add(a:int, b:int) -> int {
                    return a + b
                }

                public static func multiply(a:int, b:int) -> int {
                    return a * b
                }

                public static func square(x:int) -> int {
                    return Calculator.multiply(x, x)
                }
            }

            result <- Calculator.square(Calculator.add(3, 2))
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result);
        Assert.Equal(25, result); // (3 + 2)^2 = 25
    }

    [Fact]
    public void StaticField_WithList_ExecutesCorrectly()
    {
        // Arrange
        // 注意：虚拟机模式不支持非常量默认参数表达式（如列表）
        // 因此使用静态初始化方法来初始化列表
        var code = @"
            class Registry {
                private static items:list<string>?
                private static initialized:bool <- false

                private static func ensureInitialized() -> void {
                    if Registry.initialized == false {
                        Registry.items <- {}
                        Registry.initialized <- true
                    }
                }

                public static func register(item:string) -> void {
                    Registry.ensureInitialized()
                    Registry.items.Add(item)
                }

                public static func getCount() -> int {
                    Registry.ensureInitialized()
                    return Registry.items.Count()
                }
            }

            Registry.register(""Item1"")
            Registry.register(""Item2"")
            Registry.register(""Item3"")

            result <- Registry.getCount()
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result);
        Assert.Equal(3, result);
    }
}
