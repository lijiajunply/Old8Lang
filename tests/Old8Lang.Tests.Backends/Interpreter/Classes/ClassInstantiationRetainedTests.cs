using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Interpreter.Classes;

/// <summary>
/// 类实例化测试
/// </summary>
[Collection("Sequential")]
public class ClassInstantiationRetainedTests
{










    [Fact]
    public void ClassInstantiation_FactoryPattern_CreatesObjectsViaFactory()
    {
        // Arrange
        var code = @"
            class Shape {
                public type:string
                public area:double
                func init() {
                    this.type <- ""Unknown""
                    this.area <- 0.0
                }
                func GetInfo() -> string {
                    return this.type + "" with area "" + this.area.ToStr()
                }
            }
            class Circle extends Shape {
                func init(radius:double) {
                    this.type <- ""Circle""
                    this.area <- 3.14159 * radius * radius
                }
            }
            class Rectangle extends Shape {
                func init(width:double, height:double) {
                    this.type <- ""Rectangle""
                    this.area <- width * height
                }
            }
            shape1 <- Circle(5.0)
            shape2 <- Rectangle(10.0, 20.0)
            info1 <- shape1.GetInfo()
            info2 <- shape2.GetInfo()
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var info1 = interpreter.Manager.GetValue(new LangId("info1"));
        var info2 = interpreter.Manager.GetValue(new LangId("info2"));

        Assert.NotNull(info1);
        Assert.IsType<StringLangValue>(info1);
        Assert.Contains("Circle", ((StringLangValue)info1).Value);

        Assert.NotNull(info2);
        Assert.IsType<StringLangValue>(info2);
        Assert.Contains("Rectangle", ((StringLangValue)info2).Value);
    }

    [Fact]
    public void ClassInstantiation_NullInstances_HandlesNullObjectReferences()
    {
        // Arrange
        var code = @"
            class Node {
                public value:int
                public next:Node
                func init(v:int) {
                    this.value <- v
                    this.next <- null
                }
            }
            node1 <- Node(10)
            node2 <- Node(20)
            node1.next <- node2
            node3 <- Node(30)
            // node3.next remains null
            nextValue1 <- node1.next.value
            nextValue2 <- node3.next
            isNull <- nextValue2 == null
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var nextValue1 = interpreter.Manager.GetValue(new LangId("nextValue1"));
        var nextValue2 = interpreter.Manager.GetValue(new LangId("nextValue2"));
        var isNull = interpreter.Manager.GetValue(new LangId("isNull"));

        Assert.NotNull(nextValue1);
        Assert.IsType<IntLangValue>(nextValue1);
        Assert.Equal(20, ((IntLangValue)nextValue1).Value);
        Assert.IsType<NullLangValue>(nextValue2);

        Assert.NotNull(isNull);
        Assert.IsType<BoolLangValue>(isNull);
        Assert.True(((BoolLangValue)isNull).Value);
    }



}
