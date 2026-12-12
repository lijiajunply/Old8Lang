using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Interpreter.Classes;

/// <summary>
/// 泛型类测试
/// 测试泛型类的基本功能，包括实例化、方法调用、字段访问等
/// </summary>
[Collection("Sequential")]
public class GenericClassRetainedTests
{
    [Fact]
    public void GenericClass_WhereConstraint_ExecutesCorrectly()
    {
        var code = @"
            class NumericBox<T> where T: int {
                public value:T
            }

            box <- NumericBox<int>()
            box.value <- 42
            result <- box.value
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.IsType<IntLangValue>(result);
        Assert.Equal(42, ((IntLangValue)result).Value);
    }









    [Fact]
    public void GenericClass_InterfaceConstraint_InfersTypeArgumentFromConstructor()
    {
        // Arrange：不给显式类型参数，从构造函数实参推断 T，并验证它实现了接口约束
        var code = @"
            interface IShape {
                func area() -> int {
                    return 0
                }
            }

            class Circle implements IShape {
                public radius:int

                func init(r:int) -> void {
                    this.radius <- r
                }

                func area() -> int {
                    return this.radius * this.radius
                }
            }

            class Holder<T: IShape> {
                public value:T

                func init(v:T) -> void {
                    this.value <- v
                }

                func getArea() -> int {
                    return this.value.area()
                }
            }

            holder <- Holder(Circle(3))
            area <- holder.getArea()
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var area = interpreter.Manager.GetValue(new LangId("area"));
        Assert.IsType<IntLangValue>(area);
        Assert.Equal(9, ((IntLangValue)area).Value);
    }


    [Fact]
    public void GenericClass_ExplicitTypeArgument_ValidatesInterfaceConstraint()
    {
        // Arrange：显式类型参数同样要按接口实现校验约束
        var code = @"
            interface IShape {
                func area() -> int {
                    return 0
                }
            }

            class Circle implements IShape {
                public radius:int

                func init(r:int) -> void {
                    this.radius <- r
                }

                func area() -> int {
                    return this.radius * this.radius
                }
            }

            class Holder<T: IShape> {
                public value:T

                func init(v:T) -> void {
                    this.value <- v
                }

                func getArea() -> int {
                    return this.value.area()
                }
            }

            holder <- Holder<Circle>(Circle(4))
            area <- holder.getArea()
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var area = interpreter.Manager.GetValue(new LangId("area"));
        Assert.IsType<IntLangValue>(area);
        Assert.Equal(16, ((IntLangValue)area).Value);
    }
}
