using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;

namespace Old8Lang.Tests.Parser.Statements;

public class ExpressionFunctionBodyTests
{
    [Fact]
    public void PostfixReturnType_ExpressionBody_LowersToSingleReturnAndKeepsSpans()
    {
        var result = ParserTestHost.Parse("func Square(x:int):int -> x * x");

        var func = Assert.IsType<FuncInit>(result.ImportStatements[0]);
        Assert.Equal("int", func.Syntax.Id?.AssumptionType);
        Assert.True(func.Syntax.IsExpressionBody);
        Assert.NotNull(func.Syntax.ArrowPosition);
        Assert.NotNull(func.Syntax.ExpressionBodyPosition);
        Assert.NotNull(func.Syntax.ExpressionBodyEndPosition);
        Assert.Equal(1, func.Syntax.ArrowPosition!.Value.Line);
        Assert.True(func.Syntax.ExpressionBodyPosition!.Value.Column > func.Syntax.ArrowPosition!.Value.Column);
        Assert.True(func.Syntax.ExpressionBodyEndPosition!.Value.Column > func.Syntax.ExpressionBodyPosition!.Value.Column);
        var ret = Assert.IsType<ReturnStatement>(func.Body[0]);
        Assert.IsType<Operation>(ret.Expression);
        Assert.Equal(1, ret.Position.Line);
    }

    [Fact]
    public void ExpressionBodyOnSecondLine_MapsArrowAndImplicitReturnToSourceLine()
    {
        var result = ParserTestHost.Parse(
            "PrintLine(1)\nfunc Twice(x:int):int -> x * 2\nPrintLine(Twice(2))");

        var func = Assert.IsType<FuncInit>(result.ImportStatements[0]);
        Assert.Equal(2, func.Syntax.ArrowPosition!.Value.Line);
        Assert.Equal(2, func.Syntax.ExpressionBodyPosition!.Value.Line);
        Assert.Equal(2, func.Syntax.ExpressionBodyEndPosition!.Value.Line);
        var ret = Assert.IsType<ReturnStatement>(func.Body[0]);
        Assert.Equal(2, ret.Position.Line);
    }

    [Fact]
    public void VoidExpressionBody_ImplicitlyEndsWithoutReturnValue()
    {
        var result = ParserTestHost.Parse("func PrintId(id:int):void -> PrintLine(id)");

        var func = Assert.IsType<FuncInit>(result.ImportStatements[0]);
        Assert.True(func.Syntax.IsExpressionBody);
        var ret = Assert.IsType<ReturnStatement>(func.Body[0]);
        Assert.NotNull(ret.Expression);
    }

    [Fact]
    public void PostfixReturnAnnotations_AreSupported()
    {
        var result = ParserTestHost.Parse(
            "func Prefix(x:int):int { return x }\nfunc Arrow(x:int):int { return x }\nfunc UpperBlock(x:int):Box { return x }");

        var prefix = Assert.IsType<FuncInit>(result.ImportStatements[0]);
        var arrow = Assert.IsType<FuncInit>(result.ImportStatements[1]);
        var upper = Assert.IsType<FuncInit>(result.ImportStatements[2]);
        Assert.Equal("int", prefix.Syntax.Id?.AssumptionType);
        Assert.Equal("int", arrow.Syntax.Id?.AssumptionType);
        Assert.Equal("Box", upper.Syntax.Id?.AssumptionType);
        Assert.False(prefix.Syntax.IsExpressionBody);
        Assert.False(arrow.Syntax.IsExpressionBody);
        Assert.False(upper.Syntax.IsExpressionBody);
    }

    [Theory]
    [InlineData("func Arrow(x:int) -> Box { return x }")]
    [InlineData("func Prefix(int)(x:int) { return x }")]
    public void LegacyArrowAndPrefixReturnAnnotations_AreRejected(string code)
    {
        Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(code));
    }

    [Fact]
    public void ExpressionBodyWithoutReturnAnnotation_SingleIdentifier_IsNotLegacyReturnType()
    {
        var result = ParserTestHost.Parse(
            "func Identity(x) -> x\ny <- Identity(1)\nfunc EchoUpper(X) -> X");

        var func = Assert.IsType<FuncInit>(result.ImportStatements[0]);
        Assert.True(func.Syntax.IsExpressionBody);
        Assert.True(string.IsNullOrEmpty(func.Syntax.Id?.AssumptionType));
        Assert.Equal(2, result.ImportStatements.Count);
        Assert.Equal(3, result.Total);
        var upperFunc = Assert.IsType<FuncInit>(result.ImportStatements[1]);
        Assert.True(upperFunc.Syntax.IsExpressionBody);
    }

    [Fact]
    public void ExpressionBodyWithoutReturnAnnotation_UppercaseStarts_AreNotLegacyReturnType()
    {
        var result = ParserTestHost.Parse(
            """
            func PrintId(id:int) -> PrintLine(id)
            func Check(s:string?) -> IsNullOrEmpty(s)
            func MakeUser(name:string) -> User(name)
            func AbsVal(x:int) -> Math.Abs(x)
            func DefaultPort() -> DEFAULT_PORT
            """);

        Assert.Equal(5, result.ImportStatements.Count);
        foreach (var statement in result.ImportStatements)
        {
            var func = Assert.IsType<FuncInit>(statement);
            Assert.True(func.Syntax.IsExpressionBody);
            Assert.True(string.IsNullOrEmpty(func.Syntax.Id?.AssumptionType));
        }
    }

    [Theory]
    [InlineData("func MissingInt(x:int) -> int")]
    [InlineData("func MissingGeneric(x:int) -> Box<int>")]
    public void ArrowExpressionBodyWithTypeLikeIdentifier_IsExpressionBody(string code)
    {
        var result = ParserTestHost.Parse(code);
        var func = Assert.IsType<FuncInit>(result.ImportStatements[0]);
        Assert.True(func.Syntax.IsExpressionBody);
    }

    [Fact]
    public void OmittedFuncExpressionBody_IsRejected()
    {
        Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse("func MissingNullable(x:int) -> string?"));
        Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(
            "class C { Add(x:int):int -> x }", "omitted.old8"));
        Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(
            "class C { func init(x:int):int -> x }"));
    }

    [Theory]
    [InlineData("func Empty(x:int):int ->")]
    [InlineData("func Extra(x:int):int -> x + 1; PrintLine(x)")]
    [InlineData("func Dup(int)(x:int):int -> x")]
    [InlineData("func DupArrow(x:int):int -> int { return x }")]
    public void InvalidExpressionBodies_AreRejected(string code)
    {
        Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(code));
    }

    [Fact]
    public void PatternAndExternDeclarations_AcceptPostfixReturnAnnotation()
    {
        var result = ParserTestHost.Parse(
            "interface I { func Call(x:int):int }\nextern \"msvcrt.dll\" func Native(x:int):int");

        var iface = Assert.IsType<ClassInit>(result.ImportStatements[0]);
        Assert.True(iface.Syntax.IsInterface);
        Assert.IsType<ExternStatement>(result.ImportStatements[1]);
    }
}
