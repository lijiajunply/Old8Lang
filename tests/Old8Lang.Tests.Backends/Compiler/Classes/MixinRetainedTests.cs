using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Classes;

/// <summary>
/// IL 模式下的高级类功能测试 - Mixin
/// </summary>
public class MixinRetainedTests
{
    [Fact]
    public void BasicMixin_CompilesAndExecutesCorrectly()
    {
        var code = @"
            mixin Timestampable {
                public createdAt <- 0
                public updatedAt <- 0
                
                public func initTimestamp() -> void {
                    this.createdAt <- 1
                    this.updatedAt <- 1
                }
                
                public func updateTimestamp() -> void {
                    this.updatedAt <- 2
                }
                
                public func getAge() -> double {
                    return this.updatedAt - this.createdAt
                }
            }
            
            class Article with Timestampable {
                public title <- """"
                public content <- """"
                
                func init(title:string, content:string) {
                    this.initTimestamp()
                    this.title <- title
                    this.content <- content
                }
                
                public func updateContent(newContent:string) -> void {
                    this.content <- newContent
                    this.updateTimestamp()
                }
            }
            
            article <- Article(""Hello"", ""World"")
            
            Assert.Equal(""Hello"", article.title)
            Assert.Equal(""World"", article.content)
            Assert.True(article.createdAt > 0)
            Assert.True(article.updatedAt > 0)
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }



    [Fact]
    public void MixinMethodOverride_CompilesAndExecutesCorrectly()
    {
        var code = @"
            mixin Comparable {
                public func equals(other:object) -> bool {
                    return this == other
                }
                
                public func toString() -> string {
                    return ""Comparable object""
                }
            }
            
            class Point with Comparable {
                public x <- 0
                public y <- 0
                
                func init(x:int, y:int) {
                    this.x <- x
                    this.y <- y
                }
                
                public func equals(other:Point) -> bool {
                    return this.x == other.x && this.y == other.y
                }
                
                public func toString() -> string {
                    return ""("" + this.x.ToStr() + "", "" + this.y.ToStr() + "")""
                }
            }
            
            point1 <- Point(5, 10)
            point2 <- Point(5, 10)
            point3 <- Point(3, 7)
            
            Assert.True(point1.equals(point2))
            Assert.False(point1.equals(point3))
            Assert.Equal(""(5, 10)"", point1.toString())
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }






    [Fact]
    public void MixinWithInterface_CompilesAndExecutesCorrectly()
    {
        var code = @"
            interface IProcessable {
                func process() -> string
            }
            
            mixin TimestampMixin {
                public timestamp <- 0
                
                public func setTimestamp() -> void {
                    this.timestamp <- 1
                }
            }
            
            class Task implements IProcessable with TimestampMixin {
                public name <- """"
                
                func init(name:string) {
                    this.name <- name
                    this.setTimestamp()
                }
                
                public func process() -> string {
                    return ""Processed: "" + this.name
                }
                
                public func getTimestamp() -> double {
                    return this.timestamp
                }
            }
            
            task <- Task(""My Task"")
            
            Assert.Equal(""My Task"", task.name)
            Assert.Equal(""Processed: My Task"", task.process())
            Assert.True(task.getTimestamp() > 0)
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }
}
