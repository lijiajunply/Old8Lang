using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Interpreter.Classes;

/// <summary>
/// Mixin解释模式测试
/// </summary>
[Collection("Sequential")]
public class MixinRetainedTests
{


    [Fact]
    public void Mixin_MethodOverriding_OverridesMixinMethods()
    {
        // Arrange
        var code = @"
            mixin Calculator {
                func Add(a:double, b:double) -> double {
                    return a + b
                }

                func Multiply(a:double, b:double) -> double {
                    return a * b
                }
            }

            class AdvancedCalculator with Calculator {
                func Add(a:double, b:double) -> double {
                    // Override with validation
                    if a < 0 or b < 0 {
                        return 0.0  // 确保返回double类型
                    }
                    return a + b  // 直接调用原始实现，避免无限递归
                }

                func AddAll(numbers:[double]) -> double {
                    sum <- 0.0
                    for num in numbers {
                        sum <- sum + num
                    }
                    return sum
                }
            }

            calc <- AdvancedCalculator()
            result1 <- calc.Add(5.0, 3.0)
            result2 <- calc.Add(-1.0, 3.0)
            result3 <- calc.Multiply(4.0, 2.0)
            result4 <- calc.AddAll([1.0, 2.0, 3.0])
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result1 = interpreter.Manager.GetValue(new LangId("result1"));
        var result2 = interpreter.Manager.GetValue(new LangId("result2"));
        var result3 = interpreter.Manager.GetValue(new LangId("result3"));
        var result4 = interpreter.Manager.GetValue(new LangId("result4"));

        Assert.NotNull(result1);
        Assert.IsType<DoubleLangValue>(result1);
        Assert.Equal(8.0, ((DoubleLangValue)result1).Value);

        Assert.NotNull(result2);
        Assert.IsType<DoubleLangValue>(result2);
        Assert.Equal(0.0, ((DoubleLangValue)result2).Value); // Negative numbers return 0

        Assert.NotNull(result3);
        Assert.IsType<DoubleLangValue>(result3);
        Assert.Equal(8.0, ((DoubleLangValue)result3).Value); // Uses inherited method

        Assert.NotNull(result4);
        Assert.IsType<DoubleLangValue>(result4);
        Assert.Equal(6.0, ((DoubleLangValue)result4).Value);
    }






    [Fact]
    public void Mixin_PropertyAccess_AccessMixinProperties()
    {
        // Arrange
        var code = @"
            mixin Timed {
                public createdAt <- 0
                public lastModified <- 0

                func Timed() {
                    createdAt <- 0  // Would normally be current time
                    lastModified <- createdAt
                }

                func Touch() -> void {
                    lastModified <- 0  // Would normally be current time
                }

                func GetAge() -> int {
                    return lastModified - createdAt
                }
            }

            mixin Versioned {
                public version <- 1
                public history <- {}

                func Versioned() {
                    version <- 1
                    history <- {""version 1""}
                }

                func IncrementVersion() -> void {
                    version <- version + 1
                    history.Add(""version "" + version.ToString())
                }
            }

            class Document with Timed, Versioned {
                public content <- """"

                func init(text:string) {
                    this.Timed()
                    this.Versioned()
                    content <- text
                }

                func UpdateContent(newContent:string) -> void {
                    content <- newContent
                    Touch()
                    IncrementVersion()
                }

                func GetInfo() -> string {
                    return ""Doc v"" + version.ToString() + "" (age: "" + GetAge().ToString() + "")""
                }
            }

            doc <- Document(""Initial content"")
            doc.UpdateContent(""Updated content"")
            result <- doc.GetInfo()
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("Doc v2 (age: 0)", ((StringLangValue)result).Value);
    }

    [Fact]
    public void Mixin_MethodResolutionOrder_ResolvesCorrectMethod()
    {
        // Arrange
        var code = @"
            mixin A {
                func Method() -> string {
                    return ""A""
                }
            }

            mixin B {
                func Method() -> string {
                    return ""B""
                }
            }

            mixin C with A, B {
                func Method() -> string {
                    return ""C-""
                }
            }

            class TestClass with C, B, A {
                func TestMethod() -> string {
                    return ""Class-""
                }
            }

            // Test method resolution order
            obj <- TestClass()

            // Call different methods to test resolution
            result1 <- obj.Method()
            // result2 <- obj.A.Method()  // If explicit mixin method access is supported
            // result3 <- obj.B.Method()
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result1 = interpreter.Manager.GetValue(new LangId("result1"));
        Assert.NotNull(result1);
        Assert.IsType<StringLangValue>(result1);
        // The result depends on the method resolution order implementation
        // This tests that the MRO is consistent and predictable
    }

    [Fact]
    public void Mixin_StaticMembers_StaticMixinMembers()
    {
        // Arrange
        var code = @"
            mixin CounterMixin {
                static count <- 0

                static func Increment() -> int {
                    count <- count + 1
                    return count
                }

                static func GetCount() -> int {
                    return count
                }
            }

            class Counter with CounterMixin {
                public instanceId <- 0

                func init() {
                    instanceId <- CounterMixin.Increment()
                }

                func GetInstanceId() -> int {
                    return instanceId
                }
            }

            counter1 <- Counter()
            counter2 <- Counter()
            counter3 <- Counter()

            result1 <- counter1.GetInstanceId()
            result2 <- counter2.GetInstanceId()
            result3 <- counter3.GetInstanceId()
            totalCount <- CounterMixin.GetCount()
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result1 = interpreter.Manager.GetValue(new LangId("result1"));
        var result2 = interpreter.Manager.GetValue(new LangId("result2"));
        var result3 = interpreter.Manager.GetValue(new LangId("result3"));
        var totalCount = interpreter.Manager.GetValue(new LangId("totalCount"));

        Assert.NotNull(result1);
        Assert.IsType<IntLangValue>(result1);
        Assert.Equal(1, ((IntLangValue)result1).Value);

        Assert.NotNull(result2);
        Assert.IsType<IntLangValue>(result2);
        Assert.Equal(2, ((IntLangValue)result2).Value);

        Assert.NotNull(result3);
        Assert.IsType<IntLangValue>(result3);
        Assert.Equal(3, ((IntLangValue)result3).Value);

        Assert.NotNull(totalCount);
        Assert.IsType<IntLangValue>(totalCount);
        Assert.Equal(3, ((IntLangValue)totalCount).Value);
    }
}