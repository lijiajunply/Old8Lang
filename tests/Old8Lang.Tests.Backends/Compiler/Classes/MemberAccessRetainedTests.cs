using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Classes;

/// <summary>
/// IL 模式下的高级类功能测试 - 成员访问
/// </summary>
public class MemberAccessRetainedTests
{






    [Fact]
    public void MemberAccessWithInheritance_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            class Shape {
                protected name <- """"
                protected area <- 0.0
                
                func init(name:string) {
                    this.name <- name
                }
                
                public func getName() -> string {
                    return this.name
                }
                
                public func getArea() -> double {
                    return this.area
                }
                
                protected func setArea(area:double) -> void {
                    this.area <- area
                }
            }
            
            class Rectangle extends Shape {
                private width <- 0.0
                private height <- 0.0
                
                func init(width:double, height:double) {
                    this.init(""Rectangle"")
                    this.width <- width
                    this.height <- height
                    this.setArea(width * height)
                }
                
                public func getWidth() -> double {
                    return this.width
                }
                
                public func getHeight() -> double {
                    return this.height
                }
                
                public func getPerimeter() -> double {
                    return 2 * (this.width + this.height)
                }
            }
            
            rect <- Rectangle(5.0, 3.0)
            
            // 访问继承的方法
            shapeName <- rect.getName()
            shapeArea <- rect.getArea()
            
            // 访问自身的方法
            width <- rect.getWidth()
            height <- rect.getHeight()
            perimeter <- rect.getPerimeter()
            
            Assert.Equal(""Rectangle"", shapeName)
            Assert.Equal(15.0, shapeArea)
            Assert.Equal(5.0, width)
            Assert.Equal(3.0, height)
            Assert.Equal(16.0, perimeter)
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