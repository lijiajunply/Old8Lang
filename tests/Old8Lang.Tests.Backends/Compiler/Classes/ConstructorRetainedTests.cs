using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Classes;

/// <summary>
/// IL 模式下的高级类功能测试 - 构造函数
/// </summary>
public class ConstructorRetainedTests
{







    [Fact]
    public void ConstructorChaining_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            class Shape {
                protected name <- """"
                protected area <- 0.0
                
                func init(name:string) {
                    this.name <- name
                }
                
                func getName() -> string {
                    return this.name
                }
                
                func getArea() -> double {
                    return this.area
                }
            }
            
            class Rectangle extends Shape {
                private width <- 0
                private height <- 0
                
                func init(width:double, height:double) {
                    // 调用父类构造函数
                    this.init(""Rectangle"")  // 模拟构造函数链式调用
                    this.width <- width
                    this.height <- height
                    this.area <- width * height
                }
                
                func getWidth() -> double {
                    return this.width
                }
                
                func getHeight() -> double {
                    return this.height
                }
            }
            
            class Circle extends Shape {
                private radius <- 0.0
                
                func init(radius:double) {
                    this.init(""Circle"")  // 模拟构造函数链式调用
                    this.radius <- radius
                    this.area <- 3.14159 * radius * radius
                }
                
                func getRadius() -> double {
                    return this.radius
                }
            }
            
            rect <- Rectangle(5.0, 3.0)
            circle <- Circle(2.0)
            
            Assert.Equal(""Rectangle"", rect.getName())
            Assert.Equal(15.0, rect.getArea())
            Assert.Equal(5.0, rect.getWidth())
            Assert.Equal(3.0, rect.getHeight())
            
            Assert.Equal(""Circle"", circle.getName())
            Assert.True(circle.getArea() > 12.5 && circle.getArea() < 12.6)  // π * 2^2
            Assert.Equal(2.0, circle.getRadius())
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