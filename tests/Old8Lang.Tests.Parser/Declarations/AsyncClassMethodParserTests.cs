using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Declarations;

public class AsyncClassMethodParserTests
{
    private static IEnumerable<OldStatement> AllMembers(ClassInit classInit) =>
        classInit.Body.ImportStatements.Concat(classInit.Body.OtherStatements);

    [Fact]
    public void ClassAsyncMethods_PreserveAsyncAndStaticModifiers()
    {
        const string code = """
            class Counter {
                public async func add(x:int):int {
                    await Task.Delay(1)
                    return x + 1
                }
                public static async func twice(x:int):int {
                    await Task.Delay(1)
                    return x * 2
                }
            }
            """;
        var program = ParserTestHost.Parse(code);
        var classInit = Assert.IsType<ClassInit>(Assert.Single(program.ImportStatements));
        var methods = AllMembers(classInit).OfType<ClassFuncInitStatement>().ToArray();
        Assert.Equal(2, methods.Length);
        Assert.All(methods, method => Assert.True(method.Function.IsAsync));

        var add = Assert.Single(methods, method => method.Id.IdName == "add");
        Assert.False(add.Id.HasModifier(AccessModifierType.Static));
        Assert.True(add.Id.HasModifier(AccessModifierType.Public));

        var twice = Assert.Single(methods, method => method.Id.IdName == "twice");
        Assert.True(twice.Id.HasModifier(AccessModifierType.Static));
        Assert.True(twice.Id.HasModifier(AccessModifierType.Public));
    }

    [Fact]
    public void InterfaceAsyncMethod_IsParsedAsDeclarationOnly()
    {
        const string code = """
            interface Reader {
                async func read(ok:bool):Result<int, string>
            }
            """;
        var program = ParserTestHost.Parse(code);
        var interfaceInit = Assert.IsType<ClassInit>(Assert.Single(program.ImportStatements));
        var asyncMethod = Assert.Single(AllMembers(interfaceInit).OfType<AsyncFuncInit>());
        Assert.True(asyncMethod.Syntax.IsAsync);
        Assert.True(asyncMethod.Syntax.IsDeclarationOnly);
        Assert.Empty(asyncMethod.Body.OtherStatements);
    }

    [Fact]
    public void InterfaceDefaultAsyncMethod_HasBody()
    {
        const string code = """
            interface Greeter {
                async func greet(x:int):int {
                    await Task.Delay(1)
                    return x + 1
                }
            }
            """;
        var program = ParserTestHost.Parse(code);
        var interfaceInit = Assert.IsType<ClassInit>(Assert.Single(program.ImportStatements));
        var asyncMethod = Assert.Single(AllMembers(interfaceInit).OfType<AsyncFuncInit>());
        Assert.False(asyncMethod.Syntax.IsDeclarationOnly);
        Assert.NotEmpty(asyncMethod.Body.OtherStatements);
    }

    [Fact]
    public void RecordAndMixinAsyncMethods_Parse()
    {
        const string code = """
            record Box(val:int) {
                async func doubled():int {
                    await Task.Delay(1)
                    return this.val * 2
                }
            }
            mixin M {
                public async func mix(x:int):int {
                    await Task.Delay(1)
                    return x + 3
                }
            }
            """;
        var program = ParserTestHost.Parse(code);
        var classes = program.ImportStatements.OfType<ClassInit>().ToArray();
        var record = Assert.Single(classes, c => c.ClassName == "Box");
        Assert.True(record.Syntax.IsRecord);
        Assert.Single(AllMembers(record).OfType<AsyncFuncInit>());

        var mixin = Assert.Single(classes, c => c.ClassName == "M");
        Assert.True(mixin.Syntax.IsMixin);
        var mixinMethod = Assert.Single(AllMembers(mixin).OfType<ClassFuncInitStatement>());
        Assert.True(mixinMethod.Function.IsAsync);
    }

    [Fact]
    public void AbstractAsyncMethod_IsDeclarationOnly()
    {
        const string code = """
            abstract class Base {
                abstract async func run(x:int):int
            }
            """;
        var program = ParserTestHost.Parse(code);
        var abstractClass = Assert.IsType<ClassInit>(Assert.Single(program.ImportStatements));
        var method = Assert.Single(AllMembers(abstractClass).OfType<ClassFuncInitStatement>());
        Assert.True(method.Function.IsAsync);
        Assert.True(method.Function.IsDeclarationOnly);
        Assert.True(method.Id.HasModifier(AccessModifierType.Abstract));
    }

    [Fact]
    public void ClassAsyncMethod_WithExplicitResultReturn_AllowsResultPropagation()
    {
        const string code = """
            class C {
                public async func run(ok:bool):Result<int, string> {
                    v <-? await this.load(ok)
                    return Result<int, string>.Ok(v + 1)
                }
                async func load(ok:bool):Result<int, string> {
                    if ok { return Result<int, string>.Ok(41) }
                    return Result<int, string>.Err("bad")
                }
            }
            """;
        var program = ParserTestHost.Parse(code);
        var classInit = Assert.IsType<ClassInit>(Assert.Single(program.ImportStatements));
        var run = Assert.Single(AllMembers(classInit).OfType<ClassFuncInitStatement>(),
            method => method.Id.IdName == "run");
        var set = Assert.Single(run.Function.Body.OtherStatements.OfType<SetStatement>());
        Assert.IsType<ResultPropagationExpression>(set.Value);
    }

    [Theory]
    [InlineData("class A { async func init() { } }")]
    [InlineData("class A { public async func init(x:int) { } }")]
    [InlineData("class A { static async func init() { } }")]
    [InlineData("record A(val:int) { async func init() { } }")]
    public void AsyncConstructor_IsRejectedAtParse(string code)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Equal("SYNTAX_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Contains("init", error.Message);
    }

    [Fact]
    public void AbstractAsyncMethod_WithBody_IsRejected()
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(
            "abstract class A { abstract async func run():int { return 1 } }"));
        Assert.Equal("SYNTAX_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Contains("抽象方法", error.Message);
    }
}
