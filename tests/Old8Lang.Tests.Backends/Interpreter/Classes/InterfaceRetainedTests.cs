using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Interpreter.Classes;

/// <summary>
/// 接口解释模式测试
/// </summary>
[Collection("Sequential")]
public class InterfaceRetainedTests
{




    [Fact]
    public void Interface_DefaultMethods_ImplementsDefaultBehavior()
    {
        // Arrange
        var code = @"
            interface Loggable {
                func Log(message:string) -> void {
                    // Default implementation
                    PrintLine(""[LOG] "" + message)
                }
            }

            class User implements Loggable {
                public name <- """"

                func init(n:string) {
                    name <- n
                }

                func Log(message:string) -> void {
                    // Override default implementation
                    PrintLine(""[USER: "" + name + ""] "" + message)
                }
            }

            class Product implements Loggable {
                public id <- 0
                public name <- """"

                func init(i:int, n:string) {
                    id <- i
                    name <- n
                }
            }

            user <- User(""Alice"")
            product <- Product(123, ""Widget"")

            // This would use the overridden method
            user.Log(""Login successful"")
            // This would use the default implementation
            product.Log(""Product created"")
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert - The test mainly checks that the interface declarations compile and work
        var user = interpreter.Manager.GetValue(new LangId("user"));
        var product = interpreter.Manager.GetValue(new LangId("product"));

        Assert.NotNull(user);
        Assert.IsType<AnyLangValue>(user);
        var userInstance = (AnyLangValue)user;
        var userName = userInstance.InstanceData["name"];
        Assert.NotNull(userName);
        Assert.IsType<StringLangValue>(userName);
        Assert.Equal("Alice", ((StringLangValue)userName).Value);

        Assert.NotNull(product);
        Assert.IsType<AnyLangValue>(product);
        var productInstance = (AnyLangValue)product;
        var productId = productInstance.InstanceData["id"];
        Assert.NotNull(productId);
        Assert.IsType<IntLangValue>(productId);
        Assert.Equal(123, ((IntLangValue)productId).Value);
    }






    [Fact]
    public void Interface_RuntimeTypeChecking_ChecksInterfaceImplementation()
    {
        // Arrange
        var code = @"
            interface Runnable {
                func Run() -> void
            }

            class Machine implements Runnable {
                public name <- """"
                public value <- 0

                func init(n:string) {
                    name <- n
                    value <- 100
                }

                func Run() -> void {
                    // Machine running logic
                }
            }

            class SimpleObject {
                public value <- 0
            }

            machine <- Machine(""Test Machine"")
            simpleObj <- SimpleObject()
            simpleObj.value <- 42

            // Check if objects implement the interface
            machineImplements <- machine is Runnable
            simpleImplements <- simpleObj is Runnable

            machineValue <- machine.value  // This should work
            simpleValue <- simpleObj.value  // This should work
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var machineImplements = interpreter.Manager.GetValue(new LangId("machineImplements"));
        var simpleImplements = interpreter.Manager.GetValue(new LangId("simpleImplements"));

        // This would test interface type checking
        Assert.NotNull(machineImplements);
        Assert.IsType<BoolLangValue>(machineImplements);
        Assert.True(((BoolLangValue)machineImplements).Value);

        Assert.NotNull(simpleImplements);
        Assert.IsType<BoolLangValue>(simpleImplements);
        Assert.False(((BoolLangValue)simpleImplements).Value);
    }

    [Fact]
    public void Interface_Casting_SafeCastingToInterface()
    {
        // Arrange
        var code = """

                               interface Printable {
                                   func Print() -> string
                               }

                               class Document implements Printable {
                                   public content <- ""

                                   func init(text:string) {
                                       this.content <- text
                                   }

                                   func Print() -> string {
                                       return this.content
                                   }
                               }

                               class PlainObject {
                                   public data <- ""
                               }

                               doc <- Document("Hello World")
                               plain <- PlainObject()
                               plain.data <- "Not printable"

                               // Safe casting
                               printableDoc <- doc as Printable
                               printablePlain <- plain as Printable

                               docResult <- if printableDoc != null then printableDoc.Print() else "null"
                               plainResult <- if printablePlain != null then printablePlain.Print() else "null"
                           
                   """;
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var docResult = interpreter.Manager.GetValue(new LangId("docResult"));
        var plainResult = interpreter.Manager.GetValue(new LangId("plainResult"));


        Assert.NotNull(docResult);
        Assert.IsType<StringLangValue>(docResult);
        Assert.Equal("Hello World", ((StringLangValue)docResult).Value);

        Assert.NotNull(plainResult);
        Assert.IsType<StringLangValue>(plainResult);
        Assert.Equal("null", ((StringLangValue)plainResult).Value);
    }

    [Fact]
    public void Interface_Callback_PassesInterfaceAsParameter()
    {
        // Arrange
        var code = @"
            interface Processor {
                func Process(data:any) -> any
            }

            class DataProcessor implements Processor {
                func Process(data:any) -> any {
                    return ""Processed: "" + data.ToStr()
                }
            }

            class DataValidator implements Processor {
                func Process(data:any) -> any {
                    return data != null
                }
            }

            func ExecuteWithProcessor(processor:Processor, data:any) -> any {
                return processor.Process(data)
            }

            processor1 <- DataProcessor()
            processor2 <- DataValidator()

            result1 <- ExecuteWithProcessor(processor1, ""Test Data"")
            result2 <- ExecuteWithProcessor(processor2, ""Valid Data"")
            result3 <- ExecuteWithProcessor(processor2, null)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result1 = interpreter.Manager.GetValue(new LangId("result1"));
        var result2 = interpreter.Manager.GetValue(new LangId("result2"));
        var result3 = interpreter.Manager.GetValue(new LangId("result3"));

        Assert.NotNull(result1);
        Assert.IsType<StringLangValue>(result1);
        Assert.Equal("Processed: Test Data", ((StringLangValue)result1).Value);

        Assert.NotNull(result2);
        Assert.IsType<BoolLangValue>(result2);
        Assert.True(((BoolLangValue)result2).Value);

        Assert.NotNull(result3);
        Assert.IsType<BoolLangValue>(result3);
        Assert.False(((BoolLangValue)result3).Value);
    }

}