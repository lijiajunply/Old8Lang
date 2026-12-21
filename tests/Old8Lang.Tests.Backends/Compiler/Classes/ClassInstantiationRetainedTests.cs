using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Classes;

/// <summary>
/// IL 模式下的高级类功能测试 - 类实例化
/// </summary>
public class ClassInstantiationRetainedTests
{













    [Fact]
    public void ClassWithMethodOverloading_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            class OverloadTest {
                public value <- 0
                
                func process() -> string {
                    return ""no parameters""
                }
                
                func process(input:int) -> string {
                    this.value <- input
                    return ""int: "" + input.ToStr()
                }
                
                func process(input:string) -> string {
                    this.value <- input.Length()
                    return ""string: "" + input
                }
                
                func getValue() -> int {
                    return this.value
                }
            }
            
            test <- OverloadTest()
            result1 <- test.process()           // no parameters
            result2 <- test.process(42)         // int parameter
            valueAfterInt <- test.getValue()
            result3 <- test.process(""hello"")    // string parameter
            valueAfterString <- test.getValue()
            
            Assert.Equal(""no parameters"", result1)
            Assert.Equal(""int: 42"", result2)
            Assert.Equal(""string: hello"", result3)
            Assert.Equal(42, valueAfterInt)
            Assert.Equal(5, valueAfterString)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

}
