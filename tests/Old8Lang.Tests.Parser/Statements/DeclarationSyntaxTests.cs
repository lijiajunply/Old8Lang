using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Statements;

public class DeclarationSyntaxTests
{
    private static BlockStatement Parse(string code)
    {
        var tokens = LangTokenizer.Tokenize(code);
        return new LangParser.LangParser(tokens, code, "stage2_syntax.old8").ParseProgram();
    }

    [Fact]
    public void OrdinaryFunction_FatArrow_IsRejected()
    {
        Assert.Throws<SyntaxError>(() => Parse("func add(a:int, b:int):int => a + b"));
        Assert.Throws<SyntaxError>(() => Parse("func add(a:int, b:int) => a + b"));
    }

    [Fact]
    public void AbstractMethod_FatArrow_IsRejectedWithArrowGuidance()
    {
        var error = Assert.Throws<SyntaxError>(() =>
            Parse("abstract class Shape { abstract func Area():double => 0.0 }"));
        Assert.Contains("->", error.Message);
    }

    [Fact]
    public void SpreadAfterNamedArgument_IsRejected()
    {
        var error = Assert.Throws<SyntaxError>(() => Parse("f(a: 1, ...[2])"));
        Assert.Contains("命名参数之后", error.Message);
    }

    [Theory]
    [InlineData("class A { private required x:int }", "required 只能用于 public 实例成员")]
    [InlineData("class A { public static required x:int }", "required 不能用于 static 成员")]
    [InlineData("class A { public required x:int => 1 }", "required 不能用于计算属性")]
    [InlineData("class A { public required x:int { get; } }", "required 属性必须声明 set 或 init 访问器")]
    [InlineData("class A { public required x:int { get; private set; } }", "required 属性的 set/init 访问器必须为 public")]
    public void RequiredLegality_IsRejected(string code, string message)
    {
        var error = Assert.Throws<SyntaxError>(() => Parse(code));
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void AbstractMethod_DuplicateReturnAnnotation_IsRejected()
    {
        var error = Assert.Throws<SyntaxError>(() =>
            Parse("abstract class A { abstract func F():int -> string }"));
        Assert.Contains("重复声明返回类型", error.Message);
    }

    [Fact]
    public void Required_DuplicateModifier_IsRejected()
    {
        var error = Assert.Throws<SyntaxError>(() => Parse("class A { public required required x:int }"));
        Assert.Contains("重复的 required", error.Message);
    }

    [Theory]
    [InlineData("class A { required x }", "required 只能用于 public 实例成员")]
    [InlineData("class A { public static required x }", "required 不能用于 static 成员")]
    [InlineData("class A { public required func f() {} }", "required 只能用于字段或属性")]
    public void RequiredLegality_OnUntypedFieldAndMethod_IsRejected(string code, string message)
    {
        var error = Assert.Throws<SyntaxError>(() => Parse(code));
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void Required_UntypedPublicField_Parses()
    {
        var program = Parse("class A { public required x }");
        Assert.Equal(true, program.Total > 0);
    }

    [Fact]
    public void Phase1ExpressionBody_StillParses()
    {
        var program = Parse("func add(a:int, b:int):int -> a + b");
        Assert.Equal(true, program.Total > 0);
    }
}
