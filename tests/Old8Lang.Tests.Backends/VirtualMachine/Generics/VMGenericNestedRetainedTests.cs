using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Generics;

/// <summary>
/// 虚拟机嵌套泛型测试
/// 测试嵌套泛型类型的功能
/// </summary>
public class VMGenericNestedRetainedTests
{




    [Fact]
    public void GenericFunction_NestedGenericParameters_ExecutesCorrectly()
    {
        // Arrange
        var code = @"
            class Wrapper<T> {
                public data:T

                func init(d:T) -> void {
                    this.data <- d
                }

                func getData() -> T {
                    return this.data
                }
            }

            func wrapTwice<T>(value:T) -> Wrapper<Wrapper<T>> {
                inner <- Wrapper<T>(value)
                outer <- Wrapper<Wrapper<T>>(inner)
                return outer
            }

            wrapped <- wrapTwice<int>(100)
            inner <- wrapped.getData()
            result <- inner.getData()
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result);
        Assert.Equal(100, result);
    }



    [Fact]
    public void GenericFunction_ComplexNestedStructure_ExecutesCorrectly()
    {
        // Arrange
        var code = @"
            class Pair<K, V> {
                public key:K
                public value:V

                func init(k:K, v:V) -> void {
                    this.key <- k
                    this.value <- v
                }
            }

            func createNestedPairs<K, V>(k1:K, v1:V, k2:K, v2:V) -> Pair<K, Pair<K, V>> {
                innerPair <- Pair<K, V>(k2, v2)
                outerPair <- Pair<K, Pair<K, V>>(k1, innerPair)
                return outerPair
            }

            nested <- createNestedPairs<string, int>(""outer"", 1, ""inner"", 2)
            result1 <- nested.key
            result2 <- nested.value.key
            result3 <- nested.value.value
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        var result1 = vm.GetGlobalVariable("result1");
        var result2 = vm.GetGlobalVariable("result2");
        var result3 = vm.GetGlobalVariable("result3");
        Assert.NotNull(result1);
        Assert.NotNull(result2);
        Assert.NotNull(result3);
        Assert.Equal("outer", result1);
        Assert.Equal("inner", result2);
        Assert.Equal(2, result3);
    }


}
