using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Classes;

/// <summary>
/// IL 模式下的高级类功能测试 - 接口
/// </summary>
public class InterfaceRetainedTests
{









    [Fact]
    public void InterfaceWithGenerics_CompilesAndExecutesCorrectly()
    {
        var code = @"
            interface IRepository {
                func save(item:object) -> void
                func getById(id:int) -> object?
                func getAll() -> list
            }
            
            class InMemoryRepository implements IRepository {
                private items <- {}
                private nextId <- 1
                
                func save(item:object) -> void {
                    this.items.Add(item)
                }
                
                func getById(id:int) -> object? {
                    if id >= 0 && id < this.items.Count() {
                        return this.items[id]
                    }
                    return null
                }
                
                func getAll() -> list {
                    return this.items
                }
            }
            
            repo <- InMemoryRepository()
            repo.save(""Item 1"")
            repo.save(""Item 2"")
            repo.save(""Item 3"")
            
            allItems <- repo.getAll()
            Assert.Equal(3, allItems.Count())
            
            item1 <- repo.getById(0)
            item2 <- repo.getById(1)
            item3 <- repo.getById(2)
            
            Assert.Equal(""Item 1"", item1)
            Assert.Equal(""Item 2"", item2)
            Assert.Equal(""Item 3"", item3)
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }
}
