using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Interpreter.Classes;

/// <summary>
/// 构造函数解释模式测试
/// </summary>
[Collection("Sequential")]
public class ConstructorRetainedTests
{



    [Fact]
    public void Constructor_MultipleConstructors_UsesCorrectOne()
    {
        // Arrange
        var code = @"
            class Rectangle {
                public width <- 0
                public height <- 0

                func init() {
                    this.width <- 1
                    this.height <- 1
                }

                func init(side:double) {
                    this.width <- side
                    this.height <- side
                }

                func init(width:double, height:double) {
                    this.width <- width
                    this.height <- height
                }
            }
            rect1 <- Rectangle()
            rect2 <- Rectangle(5.0)
            rect3 <- Rectangle(3.0, 4.0)
            area1 <- rect1.width * rect1.height
            area2 <- rect2.width * rect2.height
            area3 <- rect3.width * rect3.height
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var area1 = interpreter.Manager.GetValue(new LangId("area1"));
        var area2 = interpreter.Manager.GetValue(new LangId("area2"));
        var area3 = interpreter.Manager.GetValue(new LangId("area3"));

        Assert.NotNull(area1);
        Assert.IsType<IntLangValue>(area1);
        Assert.Equal(1, ((IntLangValue)area1).Value);

        Assert.NotNull(area2);
        Assert.IsType<DoubleLangValue>(area2);
        Assert.Equal(25.0, ((DoubleLangValue)area2).Value);

        Assert.NotNull(area3);
        Assert.IsType<DoubleLangValue>(area3);
        Assert.Equal(12.0, ((DoubleLangValue)area3).Value);
    }







    [Fact]
    public void Constructor_ChainingInitialization_CallsOtherConstructor()
    {
        // Arrange
        var code = @"
            class Product {
                public name <- """"
                public price <- 0.0
                public category <- """"
                public discount <- 0.0

                func init(name:string, price:double) {
                    this.name <- name
                    this.price <- price
                    this.category <- ""General""
                }

                func init(name:string, price:double, category:string, discount:double) {
                    // 先调用基础构造函数
                    this.init(name, price)
                    this.category <- category
                    this.discount <- discount
                }
            }

            product1 <- Product(""Book"", 19.99)
            product2 <- Product(""Laptop"", 999.99, ""Electronics"", 0.1)

            category1 <- product1.category
            discount1 <- product1.discount
            category2 <- product2.category
            discount2 <- product2.discount
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var category1 = interpreter.Manager.GetValue(new LangId("category1"));
        var discount1 = interpreter.Manager.GetValue(new LangId("discount1"));
        var category2 = interpreter.Manager.GetValue(new LangId("category2"));
        var discount2 = interpreter.Manager.GetValue(new LangId("discount2"));

        Assert.NotNull(category1);
        Assert.IsType<StringLangValue>(category1);
        Assert.Equal("General", ((StringLangValue)category1).Value);

        Assert.NotNull(discount1);
        Assert.IsType<DoubleLangValue>(discount1);
        Assert.Equal(0.0, ((DoubleLangValue)discount1).Value);

        Assert.NotNull(category2);
        Assert.IsType<StringLangValue>(category2);
        Assert.Equal("Electronics", ((StringLangValue)category2).Value);

        Assert.NotNull(discount2);
        Assert.IsType<DoubleLangValue>(discount2);
        Assert.Equal(0.1, ((DoubleLangValue)discount2).Value);
    }





}
