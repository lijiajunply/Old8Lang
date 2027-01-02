using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Statements;

public class OrPatternAndParameterDestructuringParserTests
{
    private static MatchExpression ParseAssignedSwitch(string switchCode)
    {
        var program = ParserTestHost.Parse($"r <- {switchCode}\nPrintLine(r)");
        var set = Assert.IsType<SetStatement>(program.OtherStatements[0]);
        return Assert.IsType<MatchExpression>(set.Value);
    }

    [Fact]
    public void SwitchOrPattern_LiteralsAndUnionTags_ParsesStructuralOrPattern()
    {
        var literalMatch = ParseAssignedSwitch("switch x { case 1 | 2 | 3 -> \"a\" default -> \"b\" }");
        var literalCase = literalMatch.Cases[0];
        Assert.Equal(PatternType.Or, literalCase.Type);
        var literalOr = Assert.IsType<StructuralOrPattern>(literalCase.OrPattern);
        Assert.Equal(3, literalOr.Alternatives.Count);
        Assert.All(literalOr.Alternatives, alternative => Assert.IsType<StructuralLiteralPattern>(alternative));

        var unionMatch = ParseAssignedSwitch(
            "switch x { case State.Empty | State.Failed -> \"none\" default -> \"other\" }");
        var unionCase = unionMatch.Cases[0];
        Assert.Equal(PatternType.Or, unionCase.Type);
        var unionOr = Assert.IsType<StructuralOrPattern>(unionCase.OrPattern);
        Assert.Equal(2, unionOr.Alternatives.Count);
        var first = Assert.IsType<StructuralUnionPattern>(unionOr.Alternatives[0]);
        var second = Assert.IsType<StructuralUnionPattern>(unionOr.Alternatives[1]);
        Assert.Equal(("State", "Empty"), (first.TypeName, first.TagName));
        Assert.Equal(("State", "Failed"), (second.TypeName, second.TagName));
    }

    [Fact]
    public void SwitchOrPattern_WithPayloadBindings_LowersAllAlternatives()
    {
        var match = ParseAssignedSwitch(
            "switch x { case State.Ok(x) | State.Err(x) -> x default -> 0 }");
        var orCase = match.Cases[0];
        var or = Assert.IsType<StructuralOrPattern>(orCase.OrPattern);
        Assert.Equal(2, or.Alternatives.Count);
        var first = Assert.IsType<StructuralUnionPattern>(or.Alternatives[0]);
        var second = Assert.IsType<StructuralUnionPattern>(or.Alternatives[1]);
        Assert.Equal("x", Assert.IsType<StructuralBindingPattern>(first.PayloadPatterns[0]).Name);
        Assert.Equal("x", Assert.IsType<StructuralBindingPattern>(second.PayloadPatterns[0]).Name);
    }

    [Fact]
    public void IfIsOrPattern_LiteralsUnionTypesAndStructures_ParsesPatternCondition()
    {
        var program = ParserTestHost.Parse(
            "if x is 1 | 2 { PrintLine(\"a\") }\n" +
            "if y is int | string { PrintLine(\"b\") }\n" +
            "if z is State.Empty | State.Failed { PrintLine(\"c\") }\n" +
            "if o is {kind: \"a\"} | {kind: \"b\"} { PrintLine(\"d\") }");
        var conditions = program.OtherStatements.OfType<IfStatement>()
            .Select(ifStatement => Assert.IsType<PatternConditionExpression>(
                ifStatement.Children.First().Condition))
            .ToList();
        Assert.Equal(4, conditions.Count);

        var literalOr = Assert.IsType<StructuralOrPattern>(conditions[0].Structure);
        Assert.Equal(2, literalOr.Alternatives.Count);
        Assert.Empty(conditions[0].BindingNames);

        var typeOr = Assert.IsType<StructuralOrPattern>(conditions[1].Structure);
        var firstType = Assert.IsType<StructuralTypePattern>(typeOr.Alternatives[0]);
        var secondType = Assert.IsType<StructuralTypePattern>(typeOr.Alternatives[1]);
        Assert.Equal(("int", null), (firstType.TypeName, firstType.BindingName));
        Assert.Equal(("string", null), (secondType.TypeName, secondType.BindingName));

        var unionOr = Assert.IsType<StructuralOrPattern>(conditions[2].Structure);
        Assert.All(unionOr.Alternatives, alternative => Assert.IsType<StructuralUnionPattern>(alternative));

        var objectOr = Assert.IsType<StructuralOrPattern>(conditions[3].Structure);
        Assert.All(objectOr.Alternatives, alternative => Assert.IsType<StructuralObjectPattern>(alternative));
    }

    [Theory]
    [InlineData("switch s { case State.Ok(x) | State.Err(y) -> 1 default -> 0 }",
        "or 模式各分支绑定的变量集合必须一致")]
    [InlineData("switch s { case [1, ..a] | [2, ..b] -> 1 default -> 0 }",
        "or 模式各分支绑定的变量集合必须一致")]
    [InlineData("switch s { case 1 | x -> 1 default -> 0 }",
        "or 模式各分支绑定的变量集合必须一致")]
    [InlineData("switch s { case (a, b) | (a, c) -> 1 default -> 0 }",
        "or 模式各分支绑定的变量集合必须一致")]
    public void SwitchOrPattern_BindingSetMismatch_IsSyntaxError(string switchCode, string message)
    {
        var error = Assert.Throws<SyntaxError>(() => ParseAssignedSwitch(switchCode));
        Assert.Contains(message, error.OriginalMessage);
    }

    [Theory]
    [InlineData("if x is {a: v} | {b: w} { PrintLine(v) }", "or 模式各分支绑定的变量集合必须一致")]
    [InlineData("if x is 1 | {a: w} { PrintLine(w) }", "or 模式各分支绑定的变量集合必须一致")]
    public void IfIsOrPattern_BindingSetMismatch_IsSyntaxError(string code, string message)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Contains(message, error.OriginalMessage);
    }

    [Fact]
    public void TypeAnnotationUnion_IsNotConsumedAsOrPattern()
    {
        var program = ParserTestHost.Parse("func f(x: int | string) { return x }");
        var function = Assert.IsType<FuncInit>(Assert.Single(program.ImportStatements));
        Assert.Contains("int|string", function.Parameters.Single().AssumptionType);
    }

    [Fact]
    public void FunctionParameterDestructuring_TupleAndObject_LowerToHiddenParameters()
    {
        var program = ParserTestHost.Parse("""
            func dist((x1, y1), (x2, y2)) { return x1 + y1 + x2 + y2 }
            func greet({name, age}: Person) { return name }
            func typed({name: string, age: int}) { return age }
            """);
        var functions = program.ImportStatements.OfType<FuncInit>().ToList();
        Assert.Equal(3, functions.Count);

        var dist = functions[0];
        Assert.Equal(2, dist.Parameters.Count);
        Assert.All(dist.Parameters, parameter => Assert.StartsWith("__o8_param_", parameter.IdName));
        Assert.Equal(2, dist.Body.OtherStatements.OfType<SetStatement>()
            .Count(statement => statement.LeftExpression is TupleLiteralExpression));
        var boundNames = dist.Body.OtherStatements.OfType<SetStatement>()
            .Where(statement => statement.Id is not null).Select(statement => statement.Id!.IdName).ToList();
        Assert.Equal(["x1", "y1", "x2", "y2"], boundNames);

        var greet = functions[1];
        Assert.Single(greet.Parameters);
        Assert.StartsWith("__o8_param_", greet.Parameters[0].IdName);
        Assert.Equal("Person", greet.Parameters[0].AssumptionType);
        var objectDestruct = Assert.IsType<Operation>(greet.Body.OtherStatements
            .OfType<SetStatement>().First().LeftExpression);
        Assert.Equal(LangTokenType.LeftBrace, objectDestruct.Opera);
        Assert.Equal("object_destruct", objectDestruct.Left!.ToString());
        Assert.Equal("name:name,age:age", objectDestruct.Right!.ToString());

        var typed = functions[2];
        var typedStatements = typed.Body.OtherStatements.OfType<SetStatement>()
            .Where(statement => statement.Id is not null).ToList();
        Assert.Contains(typedStatements, statement =>
            statement.Id!.IdName == "name" && statement.Id.AssumptionType == "string");
        Assert.Contains(typedStatements, statement =>
            statement.Id!.IdName == "age" && statement.Id.AssumptionType == "int");
    }

    [Fact]
    public void LambdaParameterDestructuring_LowersBodyStatements()
    {
        var program = ParserTestHost.Parse("add <- ((a, b)) -> a + b");
        var set = Assert.IsType<SetStatement>(program.OtherStatements.Single());
        var lambda = Assert.IsType<LambdaExpression>(set.Value);
        Assert.Single(lambda.Parameters);
        Assert.StartsWith("__o8_param_", lambda.Parameters[0].IdName);
        Assert.Equal("any", lambda.Parameters[0].AssumptionType);
        Assert.IsType<SetStatement>(lambda.Body.OtherStatements[0]);
        Assert.IsType<TupleLiteralExpression>(
            ((SetStatement)lambda.Body.OtherStatements[0]).LeftExpression);
        Assert.IsType<ReturnStatement>(lambda.Body.OtherStatements[^1]);
    }

    [Theory]
    [InlineData("func bad((x, x)) { return x }", "重复绑定变量")]
    [InlineData("func bad((x, y), x) { return x }", "重复绑定变量")]
    [InlineData("func bad({a}, a) { return a }", "重复绑定变量")]
    [InlineData("func bad((1, x)) { return x }", "参数解构模式仅支持")]
    [InlineData("func bad({a: 1}) { return a }", "参数解构模式仅支持")]
    public void FunctionParameterDestructuring_InvalidPatterns_AreSyntaxErrors(string code, string message)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Contains(message, error.OriginalMessage);
    }
}
