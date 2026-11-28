using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.VirtualMachine.Generics;

/// <summary>
/// 虚拟机泛型函数测试
/// </summary>
public class VMGenericFunctionTests
{
    [Fact]
    public void GenericFunction_Identity_ExecutesCorrectly()
    {
        // Arrange
        var code = @"
            func identity<T>(value:T) -> T {
                return value
            }

            result <- identity<int>(42)
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result);
        Assert.Equal(42, result);
    }

    [Fact]
    public void GenericFunction_IdentityString_ExecutesCorrectly()
    {
        // Arrange
        var code = @"
            func identity<T>(value:T) -> T {
                return value
            }

            result <- identity<string>(""Hello"")
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result);
        Assert.Equal("Hello", result);
    }

    [Fact]
    public void GenericFunction_ImplicitTypeArguments_InferredFromLiterals()
    {
        // Arrange - 省略类型参数，由实参静态类型推断（int + double -> double）
        var code = @"
            func second<T>(a:T, b:T) -> T {
                return b
            }

            result <- second(1, 2.5)
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        Assert.Equal(2.5, vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void GenericFunction_ImplicitTypeArguments_InferredFromAnnotatedSources()
    {
        // Arrange - 类型来自全局变量注解、形参注解与局部变量注解
        var code = @"
            func identity<T>(value:T) -> T {
                return value
            }

            x:int <- 42

            func fromParameter(v:double) -> double {
                return identity(v)
            }

            func fromLocal() -> string {
                s:string <- ""hi""
                return identity(s)
            }

            func produce() -> string {
                return ""ok""
            }

            resultInt <- identity(x)
            resultDouble <- fromParameter(1.5)
            resultString <- fromLocal()
            resultCall <- identity(produce())
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        Assert.Equal(42, vm.GetGlobalVariable("resultInt"));
        Assert.Equal(1.5, vm.GetGlobalVariable("resultDouble"));
        Assert.Equal("hi", vm.GetGlobalVariable("resultString"));
        Assert.Equal("ok", vm.GetGlobalVariable("resultCall"));
    }

    [Fact]
    public void GenericFunction_RecursiveImplicitCall_CompilesAndRuns()
    {
        // Arrange - 特化体里再次隐式调用自己：编译期不能无限生成特化
        var code = @"
            func countDown<T>(a:T, b:T) -> T {
                if a <= 0 {
                    return b
                }
                return countDown(a - 1, b)
            }

            result <- countDown(3, 7)
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        Assert.Equal(7, vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void GenericFunction_ImplicitTypeArguments_InferredFromNestedGenericCall()
    {
        // Arrange - 实参是另一个泛型函数的调用：按内层实参推断出的返回类型继续外推
        var code = @"
            func identity<T>(value:T) -> T {
                return value
            }

            func wrap<T>(value:T) -> T {
                return value
            }

            resultInt <- wrap(identity(42))
            resultString <- wrap(identity(""hi""))
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        Assert.Equal(42, vm.GetGlobalVariable("resultInt"));
        Assert.Equal("hi", vm.GetGlobalVariable("resultString"));
    }

    [Fact]
    public void GenericFunction_ForwardReferencedCallee_InferredFromDeclaredReturnType()
    {
        // Arrange - 被调函数写在后面：预处理阶段登记的返回注解要能被调用点用上
        var code = @"
            func identity<T>(value:T) -> T {
                return value
            }

            func caller() -> string {
                return identity(produce())
            }

            func produce() -> string {
                return ""ok""
            }

            result <- caller()
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        Assert.Equal("ok", vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void GenericFunction_ExplicitTypeArgumentInsideGenericBody_ResolvesCurrentMapping()
    {
        // Arrange - 泛型函数体里写 f<T>(...)：T 要换成当前特化的实际类型，而不是生成 f$T
        var code = @"
            func identityExplicit<T>(value:T) -> T {
                return value
            }

            func relay<T>(value:T) -> T {
                return identityExplicit<T>(value)
            }

            resultInt <- relay(5)
            resultString <- relay(""hi"")
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        Assert.Equal(5, vm.GetGlobalVariable("resultInt"));
        Assert.Equal("hi", vm.GetGlobalVariable("resultString"));
    }
}
