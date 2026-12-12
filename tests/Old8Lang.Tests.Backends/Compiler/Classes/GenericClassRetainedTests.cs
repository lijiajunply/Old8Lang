using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Classes;

/// <summary>
/// IL 模式下的高级类功能测试 - 泛型类
/// </summary>
public class GenericClassRetainedTests
{





    [Fact]
    public void GenericClassInheritance_CompilesAndExecutesCorrectly()
    {
        var code = @"
            class Container<T> {
                protected value : T
                
                func init(value:T) {
                    this.value <- value
                }
                
                func getValue() -> T {
                    return this.value
                }
                
                func setValue(newValue:T) -> void {
                    this.value <- newValue
                }
            }
            
            class ReadOnlyContainer<T> extends Container<T> {
                func init(value:T) {
                    super.init(value)
                }
                
                func setValue(newValue:T) -> void {
                }
            }
            
            readOnly <- ReadOnlyContainer<int>(10)
            Assert.Equal(10, readOnly.getValue())

            readOnly.setValue(20)
            Assert.Equal(10, readOnly.getValue())
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void GenericClassWithStaticMembers_CompilesAndExecutesCorrectly()
    {
        var code = @"
            class Counter<T> {
                public static count <- 0
                
                public static func increment() -> int {
                    Counter<T>.count <- Counter<T>.count + 1
                    return Counter<T>.count
                }
                
                public static func getCount() -> int {
                    return Counter<T>.count
                }
                
                public static func reset() -> void {
                    Counter<T>.count <- 0
                }
            }
            
            result1 <- Counter<int>.increment()
            result2 <- Counter<int>.increment()
            result3 <- Counter<int>.getCount()
            
            Assert.Equal(1, result1)
            Assert.Equal(2, result2)
            Assert.Equal(2, result3)
            
            Counter<int>.reset()
            result4 <- Counter<int>.getCount()
            Assert.Equal(0, result4)
            
            Counter<string>.increment()
            Counter<string>.increment()
            Counter<string>.increment()
            
            Assert.Equal(3, Counter<string>.getCount())
            Assert.Equal(0, Counter<int>.getCount())
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }




}
