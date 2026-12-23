using Old8Lang.AST.Statement;
using Old8Lang.Error;

namespace Old8Lang.Tests.Parser.Declarations;

/// <summary>
/// 冒号继承列表解析测试：覆盖单/多项、泛型逗号、where 冒号边界、修饰符、非法写法与混写拒绝。
/// </summary>
public class ColonInheritanceParserTests
{
    private static BlockStatement Parse(string code)
    {
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new Old8Lang.LangParser.LangParser(tokens, code);
        return parser.ParseProgram();
    }

    [Fact]
    public void ParseProgram_ColonInheritanceList_RecordsUnclassifiedReferencesInSourceOrder()
    {
        var code = """
            class A : Drawable, Base, Logger, Serializable {
            }
            """;

        var program = Parse(code);
        var classInit = Assert.IsType<ClassInit>(Assert.Single(program.ImportStatements));
        var syntax = classInit.Syntax;

        Assert.True(syntax.UsesColonInheritance);
        Assert.Equal(ClassInheritanceSyntaxKind.Colon, syntax.InheritanceSyntaxKind);
        Assert.Null(syntax.ParentClassName);
        Assert.Empty(syntax.ImplementsNames);
        Assert.Empty(syntax.MixinNames);

        Assert.Equal(4, syntax.BaseTypeReferences.Count);
        Assert.Equal(["Drawable", "Base", "Logger", "Serializable"], syntax.BaseTypeReferences.Select(r => r.Name));
        Assert.All(syntax.BaseTypeReferences, r => Assert.Equal(1, r.Position.Line));
    }

    [Fact]
    public void ParseProgram_ColonInheritanceWithGenericArgsAndWhereClause_DistinguishesColons()
    {
        var code = """
            abstract class A<T, U> : Base<T, List<U>>, Drawable, Logger where T: IComparable, U: class {
            }
            """;

        var program = Parse(code);
        var classInit = Assert.IsType<ClassInit>(Assert.Single(program.ImportStatements));
        var syntax = classInit.Syntax;

        Assert.True(syntax.IsAbstract);
        Assert.True(syntax.UsesColonInheritance);
        Assert.NotNull(syntax.GenericParameters);
        Assert.Equal(2, syntax.GenericParameters!.Count);
        Assert.Single(syntax.GenericParameters[0].StructuredConstraints!);
        Assert.Single(syntax.GenericParameters[1].StructuredConstraints!);

        Assert.Equal(3, syntax.BaseTypeReferences.Count);
        Assert.Equal("Base", syntax.BaseTypeReferences[0].Name);
        Assert.Equal(["T", "List<U>"], syntax.BaseTypeReferences[0].GenericTypeArguments);
        Assert.Equal("Drawable", syntax.BaseTypeReferences[1].Name);
        Assert.Null(syntax.BaseTypeReferences[1].GenericTypeArguments);
        Assert.Equal("Logger", syntax.BaseTypeReferences[2].Name);
    }

    [Fact]
    public void ParseProgram_LegacyKeywordSyntax_IsRejected()
    {
        Assert.ThrowsAny<SyntaxError>(() => Parse("class Legacy extends Base implements Drawable with Logger {}"));
        Assert.ThrowsAny<SyntaxError>(() => Parse("interface I extends J {}"));
        Assert.ThrowsAny<SyntaxError>(() => Parse("mixin M extends Logger {}"));
    }

    [Theory]
    [InlineData("class A : {}")]
    [InlineData("class A : Base, {}")]
    [InlineData("class A : _ {}")]
    [InlineData("class A : 123 {}")]
    [InlineData("class A : Base implements I {}")]
    [InlineData("class A : Base with M {}")]
    [InlineData("class A : Base extends Other {}")]
    [InlineData("class A extends Base : I {}")]
    [InlineData("class A implements I : Base {}")]
    [InlineData("class A with M : Base {}")]
    public void ParseProgram_InvalidColonInheritance_ThrowsSyntaxError(string code)
    {
        Assert.ThrowsAny<SyntaxError>(() => Parse(code));
    }
}
