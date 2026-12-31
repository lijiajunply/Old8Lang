using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Statements;

public class IfPatternParserTests
{
    [Fact]
    public void TypePattern_WithSafeAndRead_ProducesTypedBinding()
    {
        var program = ParserTestHost.Parse(
            "if v is text:string and text.Length > 0 {\n    PrintLine(text)\n}");

        var ifStatement = Assert.IsType<IfStatement>(program.OtherStatements.Single());
        var condition = Assert.IsType<Operation>(ifStatement.Children.First().Condition);
        Assert.Equal(LangTokenType.And, condition.Opera);
        var pattern = Assert.IsType<PatternConditionExpression>(condition.Left);
        Assert.Equal("string", pattern.TypeName);
        Assert.Equal("text", pattern.BindingName);
        Assert.Equal("v", Assert.IsType<LangId>(pattern.MatchedValue).IdName);
        Assert.Equal(["text"], pattern.BindingNames);
        Assert.Equal("text:string", pattern.ToString().Split(" is ")[1]);
    }

    [Fact]
    public void ObjectAndListPatterns_CollectNonDiscardBindings()
    {
        var program = ParserTestHost.Parse(
            "if user is {name: n, age: a} and a >= 18 {\n    PrintLine(n)\n}");

        var ifStatement = Assert.IsType<IfStatement>(program.OtherStatements.Single());
        var condition = Assert.IsType<Operation>(ifStatement.Children.First().Condition);
        var pattern = Assert.IsType<PatternConditionExpression>(condition.Left);
        var objectPattern = Assert.IsType<StructuralObjectPattern>(pattern.Structure);
        Assert.Equal(["name", "age"], objectPattern.Fields.Select(f => f.MemberName));
        Assert.Equal(["n", "a"], pattern.BindingNames);

        var listProgram = ParserTestHost.Parse("if xs is [head, _, ..tail] { PrintLine(head) }");
        var listIf = Assert.IsType<IfStatement>(listProgram.OtherStatements.Single());
        var listPattern = Assert.IsType<PatternConditionExpression>(
            Assert.IsType<IfStatement>(listIf).Children.First().Condition);
        var structure = Assert.IsType<StructuralListPattern>(listPattern.Structure);
        Assert.Equal(3, structure.Elements.Count + (structure.Rest is null ? 0 : 1));
        Assert.Equal(["head", "tail"], listPattern.BindingNames);
    }

    [Fact]
    public void ElifPatterns_AllowIndependentBindingsAndDeclarationAfterBranch()
    {
        var program = ParserTestHost.Parse(
            "if v is a:string { PrintLine(a) } elif v is b:int { PrintLine(b) }\na <- 10");

        var ifStatement = Assert.IsType<IfStatement>(program.OtherStatements.First());
        Assert.Equal(2, ifStatement.Children.Count());
        var second = ifStatement.Children.ElementAt(1);
        var elifPattern = Assert.IsType<PatternConditionExpression>(second.Condition);
        Assert.Equal("b", elifPattern.BindingName);
        Assert.IsType<SetStatement>(program.OtherStatements.Last());
    }

    [Theory]
    [InlineData("if flag or v is x:int and x > 0 { PrintLine(x) }")]
    [InlineData("if flag xor v is x:int and x > 0 { PrintLine(x) }")]
    public void PatternNestedUnderOrOrXor_IsRejected(string code)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));

        Assert.Contains("不能用于 or", error.OriginalMessage);
    }

    [Theory]
    [InlineData("if v is a:string and v is a:int { PrintLine(a) }", "重复绑定变量")]
    [InlineData("a <- 1\nif v is a:string { PrintLine(a) }", "覆盖当前作用域已有变量")]
    [InlineData("if v is a:string or a.Length > 0 { PrintLine(a) }", "不能用于 or")]
    [InlineData("if not (v is a:string) { PrintLine(a) }", "不能用于 or")]
    [InlineData("if v is a:string { PrintLine(a) } else { PrintLine(a) }", "只能在匹配成功的分支")]
    [InlineData("if v is a:string { PrintLine(a) }\nPrintLine(a)", "只能在匹配成功的分支")]
    [InlineData("if a.Length > 0 and v is a:string { PrintLine(a) }", "在成功之前被读取")]
    [InlineData("if x is x:int { PrintLine(x) }", "在成功之前被读取")]
    [InlineData("if Foo(x) and v is x:int { PrintLine(x) }", "在成功之前被读取")]
    [InlineData("if Foo(v is x:int) { PrintLine(x) }", "条件模式只能出现在")]
    public void InvalidPatternUse_IsRejectedWithSyntaxError(string code, string message)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));

        Assert.Contains(message, error.OriginalMessage);
    }
}
