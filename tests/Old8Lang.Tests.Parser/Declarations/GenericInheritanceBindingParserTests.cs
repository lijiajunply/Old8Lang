using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Declarations;

/// <summary>
/// 批次 44：泛型父类继承的解析期契约。
/// 非泛型类直接继承泛型父类特化（<c>extends Box&lt;int&gt;</c>）三后端无法一致落地，
/// 解析期直接拒绝；泛型子类省略父类实参（<c>extends Box</c>）按位置绑定到子类类型参数。
/// </summary>
[Collection("Sequential")]
public class GenericInheritanceBindingParserTests
{
    [Fact]
    public void NonGenericChildExtendingSpecializedGenericParent_Rejected()
    {
        const string code = """
            class Box<T> {
                val: T
            }
            class IntBox extends Box<int> {
            }
            """;

        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        Assert.ThrowsAny<SyntaxError>(() => parser.ParseProgram());
    }

    [Fact]
    public void NonGenericChildExtendingBareParent_Parses()
    {
        // 父类是否泛型要到解析完成后才能确定，语法层不能据此拒绝「extends Box」；
        // 该形态的运行时语义差异登记在 changes/Todo.md（批次 44 遗留）。
        const string code = """
            class Box<T> {
                val: T
            }
            class IntBox extends Box {
            }
            """;

        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        var program = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(program, code);
    }

    [Theory]
    [InlineData("class Child<T> extends Box<T> { }")]
    [InlineData("class Child<T> extends Box { }")]
    public void GenericChildOfGenericParent_Parses(string child)
    {
        var code = "class Box<T> {\n    val: T\n}\n" + child;

        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        var program = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(program, code);
    }

    [Fact]
    public void NonGenericChildOfNonGenericParent_StillParses()
    {
        const string code = """
            class Base {
                val: int <- 1
            }
            class Child extends Base {
            }
            """;

        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        var program = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(program, code);
    }
}
