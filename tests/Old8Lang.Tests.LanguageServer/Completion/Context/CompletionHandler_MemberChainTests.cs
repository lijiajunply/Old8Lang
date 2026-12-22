using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Xunit.Abstractions;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

/// <summary>
/// 成员访问链补全功能测试
/// 测试多级成员访问（obj.prop.method().nested）的补全
/// </summary>
public class CompletionHandler_MemberChainTests(ITestOutputHelper output)
{
    [Fact]
    public async Task ThreeLevelMemberAccess_ShouldComplete()
    {
        var code = @"class A {
    func getB() -> B {
        return B()
    }
}

class B {
    func getC() -> C {
        return C()
    }
}

class C {
    public value <- 0
    func getValue() -> int {
        return value
    }
}

func main() -> void {
    obj <- A()
    result <- obj.getB().getC().$1getValue()
}
";
        code = code.Replace("$1", "");
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = PositionAfter(code, "obj.getB().getC().")
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var getValueMethod = items.FirstOrDefault(i => i.Label == "getValue");
        Assert.Contains(items, i => i.Label == "getValue");         Assert.NotNull(getValueMethod);

        output.WriteLine($"Found {items.Count} member items");
        foreach (var item in items)
        {
            output.WriteLine($"  - {item.Label} ({item.Kind})");
        }
    }

    [Fact]
    public async Task NestedClassMethodCalls_ShouldComplete()
    {
        var code = @"class Outer {
    public inner:Inner <- null
    func init() {
        inner <- Inner()
    }
}

class Inner {
    private nested:Nested <- null
    func init() {
        nested <- Nested()
    }
}

class Nested {
    public value <- 0
    func getValue() -> int {
        return value
    }
}

func main() -> void {
    outer <- Outer()
    result <- outer.inner.nested.getValue()
}
";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(23, 33) // outer.inner.nested.|getValue()
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var getValueMethod = items.FirstOrDefault(i => i.Label == "getValue");
        Assert.Contains(items, i => i.Label == "getValue");         Assert.NotNull(getValueMethod);

        output.WriteLine($"Found {items.Count} member items");
        foreach (var item in items)
        {
            output.WriteLine($"  - {item.Label} ({item.Kind})");
        }
    }

    [Fact]
    public async Task ChainOfPropertyAccess_ShouldComplete()
    {
        var code = @"class A {
    public b:B <- null
    func init() {
        b <- B()
    }
}

class B {
    public c:C <- null
    func init() {
        c <- C()
    }
}

class C {
    public value <- 0
}

func main() -> void {
    obj <- A()
    result <- obj.b.c.value
}
";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(20, 20) // 第21行(0-based为20): result <- obj.b.|c.value
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var cProperty = items.FirstOrDefault(i => i.Label == "c");
        Assert.Contains(items, i => i.Label == "c");         Assert.NotNull(cProperty);

        output.WriteLine($"Found {items.Count} member items");
    }

    [Fact]
    public async Task MethodCallAfterMethodCall_ShouldComplete()
    {
        var code = @"class Calculator {
    public value <- 0

    func add(x:int) -> void {
        this.value <- this.value + x
    }

    func multiply(x:int) -> int {
        return this.value * x
    }
}

func main() -> void {
    calc <- Calculator()
    calc.add(10)
    result <- calc.$1multiply(2)
}
";
        code = code.Replace("$1", "");
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = PositionAfter(code, "calc.")
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var multiplyMethod = items.FirstOrDefault(i => i.Label == "multiply");
        Assert.Contains(items, i => i.Label == "multiply");         Assert.NotNull(multiplyMethod);

        output.WriteLine($"Found {items.Count} member items");
    }

    [Fact]
    public async Task MemberAccessInExpression_ShouldComplete()
    {
        var code = @"class Person {
    public name <- """"
    public age <- 0
}

func getFullName(person:Person) -> string {
    return person.name + "" ("" + person.age.ToStr() + "")""
}

func main() -> void {
    p <- Person()
    p.name <- ""Alice""
    p.age <- 30
    result <- getFullName(p.name)
}
";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(13, 28) // p. 之后
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var nameField = items.FirstOrDefault(i => i.Label == "name");
        Assert.Contains(items, i => i.Label == "name");         Assert.NotNull(nameField);

        output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task ChainWithMethodParameters_ShouldComplete()
    {
        var code = @"class Container {
    public item:Item <- null
    func init() {
        item <- Item()
    }
}

class Item {
    public name <- """"
    func process(input:string) -> void {
        PrintLine(""Processing: "" + input)
    }
}

func main() -> void {
    container <- Container()
    container.item.process(""test"")
}
";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(16, 19) // item. 之后
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var processMethod = items.FirstOrDefault(i => i.Label == "process");
        Assert.Contains(items, i => i.Label == "process");         Assert.NotNull(processMethod);

        output.WriteLine($"Found {items.Count} member items");
    }

    [Fact]
    public async Task FourLevelDeepChain_ShouldComplete()
    {
        var code = @"class Level1 {
    public level2:Level2 <- null
    func init() {
        level2 <- Level2()
    }
}

class Level2 {
    public level3:Level3 <- null
    func init() {
        level3 <- Level3()
    }
}

class Level3 {
    public level4:Level4 <- null
    func init() {
        level4 <- Level4()
    }
}

class Level4 {
    public result <- 0
    func getValue() -> int {
        return result
    }
}

func main() -> void {
    obj <- Level1()
    value <- obj.level2.level3.level4.getValue()
}
";
        code = code.Replace("$1", "");
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = PositionAfter(code, "obj.level2.level3.")
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var level4Property = items.FirstOrDefault(i => i.Label == "level4");
        Assert.Contains(items, i => i.Label == "level4");         Assert.NotNull(level4Property);

        output.WriteLine($"Found {items.Count} member items");
    }

    [Fact]
    public async Task StaticMethodChain_ShouldComplete()
    {
        var code = @"class MathHelper {
    public static func add(a:int, b:int) -> int {
        return a + b
    }

    public static func multiply(a:int, b:int) -> int {
        return a * b
    }
}

func main() -> void {
    sum <- MathHelper.$1add(10, 20)
    product <- MathHelper.$1multiply(5, 6)
}
";
        code = code.Replace("$1", "");
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = PositionAfter(code, "MathHelper.")
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var multiplyMethod = items.FirstOrDefault(i => i.Label == "multiply");
        Assert.Contains(items, i => i.Label == "multiply");         Assert.NotNull(multiplyMethod);

        output.WriteLine($"Found {items.Count} member items");
    }

    [Fact]
    public async Task ThisInChain_ShouldComplete()
    {
        var code = @"class Outer {
    public inner:Inner <- null
    func init() {
        inner <- Inner()
    }

    func process() -> void {
        inner.value <- 10
    }
}

class Inner {
    public value <- 0
}

func main() -> void {
    obj <- Outer()
    obj.process()
}
";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(17, 8) // obj. 之后
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var processMethod = items.FirstOrDefault(i => i.Label == "process");
        Assert.Contains(items, i => i.Label == "process");         Assert.NotNull(processMethod);

        output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task SuperInChain_ShouldComplete()
    {
        var code = @"class Base {
    public value <- 0
    func getValue() -> int {
        return value
    }
}

class Derived extends Base {
    public extra <- 0
    func getSum() -> int {
        return this.value + this.extra
    }
}

func main() -> void {
    obj <- Derived()
    baseValue <- super.$1getValue()
    sum <- obj.$1getSum()
}
";
        code = code.Replace("$1", "");
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = PositionAfter(code, "obj.")
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var getSumMethod = items.FirstOrDefault(i => i.Label == "getSum");
        Assert.Contains(items, i => i.Label == "getSum");         Assert.NotNull(getSumMethod);

        output.WriteLine($"Found {items.Count} items");
    }
    [Fact]
    public async Task UnionTypedReceiver_OffersOnlyCommonMembers()
    {
        var code = """
            class Dog {
                public name <- "dog"
                public func bark() -> string {
                    return "woof"
                }
            }

            class Cat {
                public name <- "cat"
                public func meow() -> string {
                    return "meow"
                }
            }

            func main() -> void {
                pet: Dog | Cat <- Dog()
                result <- pet.$1name
            }
            """;
        code = code.Replace("$1", "");
        var uri = "file:///union-member.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = PositionAfter(code, "pet.")
        };

        var result = await new CompletionHandler(documentManager).Handle(request, CancellationToken.None);
        var items = result.Items.ToList();

        Assert.Contains(items, item => item.Label == "name");
        Assert.DoesNotContain(items, item => item.Label == "bark");
        Assert.DoesNotContain(items, item => item.Label == "meow");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task UnionWithUnknownBranch_DoesNotFabricateMembers()
    {
        var code = """
            class Dog {
                public name <- "dog"
                public func bark() -> string {
                    return "woof"
                }
            }

            func main() -> void {
                pet: Dog | Missing <- Dog()
                result <- pet.$1name
            }
            """;
        code = code.Replace("$1", "");
        var uri = "file:///union-unknown-member.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = PositionAfter(code, "pet.")
        };

        var result = await new CompletionHandler(documentManager).Handle(request, CancellationToken.None);
        var items = result.Items.ToList();

        Assert.Empty(items);
        Assert.DoesNotContain(items, item => item.Label is "name" or "bark");
    }

    [Fact]
    public async Task NullableUnionTypedReceiver_OffersOnlyCommonMembers()
    {
        var code = """
            class Dog {
                public name <- "dog"
                public func bark() -> string {
                    return "woof"
                }
            }

            class Cat {
                public name <- "cat"
                public func meow() -> string {
                    return "meow"
                }
            }

            func main() -> void {
                pet: Dog? | Cat? <- null
                result <- pet.$1name
            }
            """;
        code = code.Replace("$1", "");
        var uri = "file:///nullable-union-member.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = PositionAfter(code, "pet.")
        };

        var result = await new CompletionHandler(documentManager).Handle(request, CancellationToken.None);
        var items = result.Items.ToList();

        Assert.Contains(items, item => item.Label == "name");
        Assert.DoesNotContain(items, item => item.Label == "bark");
        Assert.DoesNotContain(items, item => item.Label == "meow");
    }

    [Fact]
    public async Task MultiBranchUnionTypedReceiver_OffersOnlySharedFieldAndMethod()
    {
        var code = """
            class Dog {
                public name <- "dog"
                public func speak() -> string {
                    return "woof"
                }
                public func bark() -> string {
                    return "bark"
                }
            }

            class Cat {
                public name <- "cat"
                public func speak() -> string {
                    return "meow"
                }
                public func purr() -> string {
                    return "purr"
                }
            }

            class Bird {
                public name <- "bird"
                public func speak() -> string {
                    return "tweet"
                }
                public func fly() -> string {
                    return "fly"
                }
            }

            func main() -> void {
                pet: Dog | Cat | Bird <- Dog()
                result <- pet.$1speak()
            }
            """;
        code = code.Replace("$1", "");
        var uri = "file:///multi-union-member.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = PositionAfter(code, "pet.")
        };

        var result = await new CompletionHandler(documentManager).Handle(request, CancellationToken.None);
        var items = result.Items.ToList();

        Assert.Contains(items, item => item.Label == "name");
        Assert.Contains(items, item => item.Label == "speak");
        Assert.DoesNotContain(items, item => item.Label is "bark" or "purr" or "fly");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task UnionWithSameNameDifferentMemberKind_OmitsAmbiguousMember()
    {
        var code = """
            class Dog {
                public func name() -> string {
                    return "dog"
                }
            }

            class Cat {
                public name <- "cat"
            }

            func main() -> void {
                pet: Dog | Cat <- Dog()
                result <- pet.$1name
            }
            """;
        code = code.Replace("$1", "");
        var uri = "file:///union-kind-conflict.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = PositionAfter(code, "pet.")
        };

        var result = await new CompletionHandler(documentManager).Handle(request, CancellationToken.None);
        var items = result.Items.ToList();

        Assert.DoesNotContain(items, item => item.Label == "name");
    }

    [Fact]
    public async Task UnionWithDifferentMethodSignatures_OmitsAmbiguousMethod()
    {
        var code = """
            class Dog {
                public func eat(food: string) -> string {
                    return food
                }
            }

            class Cat {
                public func eat(amount: int) -> string {
                    return "fish"
                }
            }

            func main() -> void {
                pet: Dog | Cat <- Dog()
                result <- pet.$1eat()
            }
            """;
        code = code.Replace("$1", "");
        var uri = "file:///union-signature-conflict.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = PositionAfter(code, "pet.")
        };

        var result = await new CompletionHandler(documentManager).Handle(request, CancellationToken.None);
        var items = result.Items.ToList();

        Assert.DoesNotContain(items, item => item.Label == "eat");
    }

    private static Position PositionAfter(string code, string prefix)
    {
        var offset = code.LastIndexOf(prefix, StringComparison.Ordinal) + prefix.Length;
        var before = code[..offset];
        return new Position(before.Count(c => c == '\n'), before.Length - before.LastIndexOf('\n') - 1);
    }

}
