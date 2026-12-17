using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;
using Xunit;

namespace Old8Lang.Tests.Parser.Expression;

[Collection("Sequential")]
public class NameOfExpressionTests
{
    [Theory]
    [InlineData("r <- nameof(User)", 1, "User")]
    [InlineData("r <- nameof(User.name)", 2, "name")]
    [InlineData("r <- nameof(a.b.c)", 3, "c")]
    public void ParseNameOf_NameOrDotChain_ProducesNameOfExpression(string code, int segmentCount, string lastName)
    {
        var program = ParserTestHost.Parse(code);

        var set = Assert.IsType<SetStatement>(program.OtherStatements.Single());
        var nameOf = Assert.IsType<NameOfExpression>(set.Value);
        Assert.Equal(segmentCount, nameOf.Segments.Count);
        Assert.Equal(lastName, nameOf.LastName);
        Assert.Equal(segmentCount == 1 ? "User" : segmentCount == 2 ? "User" : "a", nameOf.Segments[0].IdName);
        Assert.True(nameOf.Position.Line > 0);
    }

    [Fact]
    public void ParseNameOf_RecordsSegmentPositions()
    {
        var program = ParserTestHost.Parse("r <- nameof(User.name)");

        var set = Assert.IsType<SetStatement>(program.OtherStatements.Single());
        var nameOf = Assert.IsType<NameOfExpression>(set.Value);
        Assert.Equal("nameof", nameOf.Position.TokenValue);
        Assert.Equal(nameOf.Position.Column + 7, nameOf.Segments[0].Position.Column);
        Assert.Equal(5, nameOf.Segments[1].Position.Column - nameOf.Segments[0].Position.Column);
    }

    [Theory]
    [InlineData("r <- nameof()", "只接受名字")]
    [InlineData("r <- nameof(1)", "只接受名字")]
    [InlineData("r <- nameof(SideEffect())", "调用")]
    [InlineData("r <- nameof(xs[0])", "索引")]
    [InlineData("r <- nameof(_)", "弃元")]
    [InlineData("r <- nameof(a + b)", "运算")]
    [InlineData("r <- nameof(a.b.)", "点链后必须是标识符")]
    public void ParseNameOf_InvalidTarget_RejectsWithSyntaxError(string code, string message)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));

        Assert.Contains(message, error.OriginalMessage);
    }

    [Fact]
    public void ParseNameOf_UserFunctionNamedNameOf_FallsBackToCallBinding()
    {
        var code = "r <- nameof(7)\nfunc nameof(x:int):int -> x + 1";

        var program = ParserTestHost.Parse(code);

        var set = Assert.IsType<SetStatement>(program.OtherStatements.Single());
        var call = Assert.IsType<CallExpression>(set.Value);
        Assert.Equal("nameof", call.Id.IdName);
        Assert.Single(call.Arguments);
    }

    [Fact]
    public void ParseNameOf_ClassMethodNamedNameOf_DoesNotShadowTopLevelBuiltIn()
    {
        var code = """
            class C {
                func nameof(x:int):int -> x + 1
            }
            r <- nameof(value)
            """;

        var program = ParserTestHost.Parse(code);

        var set = program.OtherStatements.OfType<SetStatement>().Single(s => s.Id?.IdName == "r");
        Assert.IsType<NameOfExpression>(set.Value);
    }

    [Fact]
    public void ParseNameOf_NoUserFunctionNamedNameOf_KeepsBuiltInExpression()
    {
        var code = "r <- nameof(value)";

        var program = ParserTestHost.Parse(code);

        var set = Assert.IsType<SetStatement>(program.OtherStatements.Single());
        Assert.IsType<NameOfExpression>(set.Value);
    }

    [Fact]
    public void ParseNameOf_LocalDelegateAndParameterDelegate_FallBackToCallBinding()
    {
        var code = """
            func runLocal() -> int {
                nameof <- (x:int) -> x + 1
                return nameof(7)
            }
            func apply(nameof) -> int {
                return nameof(7)
            }
            """;

        var program = ParserTestHost.Parse(code);

        var runLocal = program.ImportStatements.OfType<FuncInit>().Single(f => f.Id?.IdName == "runLocal");
        var localReturn = Assert.IsType<ReturnStatement>(runLocal.Body.OtherStatements.Last());
        var localCall = Assert.IsType<CallExpression>(localReturn.Expression);
        Assert.Equal("nameof", localCall.Id.IdName);

        var apply = program.ImportStatements.OfType<FuncInit>().Single(f => f.Id?.IdName == "apply");
        var paramReturn = Assert.IsType<ReturnStatement>(Assert.Single(apply.Body.OtherStatements));
        var paramCall = Assert.IsType<CallExpression>(paramReturn.Expression);
        Assert.Equal("nameof", paramCall.Id.IdName);
    }

    [Fact]
    public void ParseNameOf_OmittedFunctionDeclaration_FallsBackToCallBinding()
    {
        var code = """
            nameof(x) { return x + 10 }
            r <- nameof(7)
            """;

        var program = ParserTestHost.Parse(code);

        var declared = program.ImportStatements.OfType<FuncInit>().Single(f => f.Id?.IdName == "nameof");
        Assert.Equal("nameof", declared.Id!.IdName);
        var set = program.OtherStatements.OfType<SetStatement>().Single(s => s.Id?.IdName == "r");
        var call = Assert.IsType<CallExpression>(set.Value);
        Assert.Equal("nameof", call.Id.IdName);
    }

    [Fact]
    public void ParseNameOf_LocalDeclarations_DoNotLeakOutsideLexicalScope()
    {
        var code = """
            func localOmitted() -> int {
                nameof(x) { return x + 5 }
                return nameof(1)
            }
            func scopedDelegate(v:int) -> int {
                {
                    nameof <- (x:int) -> x + 1
                    PrintLine(nameof(3).ToStr())
                }
                return nameof(v)
            }
            outside <- nameof(value)
            """;

        var program = ParserTestHost.Parse(code);
        var funcs = program.ImportStatements.OfType<FuncInit>().ToList();

        var localOmitted = funcs.Single(f => f.Id?.IdName == "localOmitted");
        var omittedCall = Assert.IsType<CallExpression>(
            Assert.IsType<ReturnStatement>(localOmitted.Body.OtherStatements.Last()).Expression);
        Assert.Equal("nameof", omittedCall.Id.IdName);

        var scoped = funcs.Single(f => f.Id?.IdName == "scopedDelegate");
        var afterBlock = Assert.IsType<NameOfExpression>(
            Assert.IsType<ReturnStatement>(scoped.Body.OtherStatements.Last()).Expression);
        Assert.Equal("nameof", afterBlock.Position.TokenValue);

        var outside = program.OtherStatements.OfType<SetStatement>().Single(s => s.Id?.IdName == "outside");
        Assert.IsType<NameOfExpression>(outside.Value);
    }
}
