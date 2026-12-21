using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Statements;

[Collection("Sequential")]
public class ContractSyntaxTests
{
    private static BlockStatement Parse(string code)
    {
        var tokens = LangTokenizer.Tokenize(code);
        return new LangParser.LangParser(tokens, code, "contracts.old8").ParseProgram();
    }

    private static FunctionSyntax ParseFunction(string code)
    {
        var program = Parse(code);
        var declaration = Assert.IsType<FuncInit>(program.ImportStatements[0]);
        return declaration.Syntax;
    }

    [Fact]
    public void FloorAtContract_StoresOrderedClausesWithPositionsAndText()
    {
        var syntax = ParseFunction("""
            func floorAt(x:int, lower:int):int
                requires { lower >= 0 }
                ensures { result >= lower }
                ensures { result >= x }
            {
                if x < lower { return lower }
                return x
            }
            """);

        Assert.Equal("floorAt", syntax.Id!.IdName);
        Assert.Equal("int", syntax.Id.AssumptionType);
        Assert.Equal(3, syntax.ContractClauses.Count);

        Assert.Equal(ContractClauseKind.Requires, syntax.ContractClauses[0].Kind);
        Assert.Equal(2, syntax.ContractClauses[0].Position.Line);
        Assert.Equal("lower >= 0", syntax.ContractClauses[0].Text);
        var requires = Assert.IsType<Operation>(syntax.ContractClauses[0].Predicate);
        Assert.Equal(LangTokenType.GreaterThanEquals, requires.Opera);

        Assert.Equal(ContractClauseKind.Ensures, syntax.ContractClauses[1].Kind);
        Assert.Equal(3, syntax.ContractClauses[1].Position.Line);
        Assert.Equal("result >= lower", syntax.ContractClauses[1].Text);

        Assert.Equal(ContractClauseKind.Ensures, syntax.ContractClauses[2].Kind);
        Assert.Equal(4, syntax.ContractClauses[2].Position.Line);
        Assert.Equal("result >= x", syntax.ContractClauses[2].Text);
        var ensure = Assert.IsType<Operation>(syntax.ContractClauses[2].Predicate);
        var left = Assert.IsType<LangId>(ensure.Left);
        Assert.Equal("result", left.IdName);
        Assert.Equal(ContextualKeywordType.Result, left.ContextualKeyword);
    }

    [Fact]
    public void RequiresAndEnsures_AllowMultilineLogicalAndNegativeLiterals()
    {
        var syntax = ParseFunction("""
            func ok(x:int, flag:bool):int
                requires {
                    x >= -1 &&
                    (flag == true || !flag)
                }
                requires { x <= 100 }
                ensures { !(result < x) }
            {
                return x
            }
            """);

        Assert.Equal(3, syntax.ContractClauses.Count);
        Assert.Equal(ContractClauseKind.Requires, syntax.ContractClauses[0].Kind);
        Assert.Equal(ContractClauseKind.Requires, syntax.ContractClauses[1].Kind);
        Assert.Equal(ContractClauseKind.Ensures, syntax.ContractClauses[2].Kind);
        Assert.Contains("x <= 100", syntax.ContractClauses[1].Text);
        var first = Assert.IsType<Operation>(syntax.ContractClauses[0].Predicate);
        Assert.Equal(LangTokenType.And, first.Opera);
    }

    [Fact]
    public void TypedDefaultValue_IsPreservedOnParameter()
    {
        var syntax = ParseFunction("""
            func floorAt(x:int, lower:int <- 0):int
                requires { lower >= 0 }
            {
                return x
            }
            """);

        Assert.Equal(2, syntax.Parameters.Count);
        var lower = syntax.Parameters[1];
        Assert.Equal("int", lower.AssumptionType);
        Assert.IsType<ScalarLiteralExpression>(lower.DefaultValue);
    }

    [Fact]
    public void ClassInvariant_IsStoredInSourceOrderAndNotAsMember()
    {
        var program = Parse("""
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }
                public func get():int { return this.count }
            }
            """);
        var classInit = Assert.IsType<ClassInit>(program.ImportStatements[0]);
        Assert.Single(classInit.Syntax.Invariants);
        var invariant = classInit.Syntax.Invariants[0];
        Assert.Equal(ContractClauseKind.Invariant, invariant.Kind);
        Assert.Equal(3, invariant.Position.Line);
        Assert.Equal("this.count >= 0", invariant.Text);
        Assert.IsType<Operation>(invariant.Predicate);
        Assert.DoesNotContain(classInit.Syntax.Body.ImportStatements.Concat(classInit.Syntax.Body.OtherStatements),
            statement => statement is FuncInit func && func.Id?.IdName == "invariant");
    }

    [Fact]
    public void ContextualContractWords_RemainOrdinaryNamesOutsideClausePositions()
    {
        var program = Parse("""
            requires <- 1
            ensures <- 2
            invariant <- 3
            result <- 4
            func requires(ensures:int, result:int):int {
                return ensures + result
            }
            class Holder {
                public invariant:int <- 5
                public requires:int <- 6
                public func ensures():int { return this.invariant + this.requires }
            }
            func useAll():int {
                return requires(ensures, result) + Holder().ensures()
            }
            """);

        Assert.True(program.Total >= 7);
        var func = program.ImportStatements.OfType<FuncInit>()
            .Single(item => item.Syntax.Id?.IdName == "requires");
        Assert.Equal(2, func.Syntax.Parameters.Count);
        Assert.Empty(func.Syntax.ContractClauses);
    }

    [Fact]
    public void InvariantWord_AsFieldWithoutBrace_IsNotClause()
    {
        var program = Parse("""
            class Holder {
                public invariant:int <- 1
                public func read():int { return this.invariant }
            }
            """);
        var classInit = Assert.IsType<ClassInit>(program.ImportStatements[0]);
        Assert.Empty(classInit.Syntax.Invariants);
        Assert.Contains(classInit.Syntax.Body.OtherStatements, statement =>
            statement is ClassFieldSetStatement field && field.Id.IdName == "invariant");
    }

    [Theory]
    [InlineData("func f(x:int):int requires { } { return x }", "缺少布尔谓词")]
    [InlineData("func f(x:int):int requires { x > 0 { return x }", "右花括号")]
    [InlineData("func f(x:int):int ensures { x > 0 } requires { x < 9 } { return x }", "requires 子句必须写在 ensures 子句之前")]
    [InlineData("async func f(x:int):int requires { x > 0 } { return x }", "异步函数暂不支持")]
    [InlineData("@dec func f(x:int):int requires { x > 0 } { return x }", "带装饰器")]
    [InlineData("func f<T>(x:int):int requires { x > 0 } { return x }", "泛型函数暂不支持")]
    [InlineData("func f(x:int):int requires { x > 0 } -> x", "表达式体函数暂不支持")]
    [InlineData("func f(x:int) -> int requires { x > 0 } { return x }", "旧式箭头返回函数暂不支持")]
    [InlineData("func outer():int { func inner(x:int):int requires { x > 0 } { return x } return 1 }", "嵌套函数暂不支持")]
    [InlineData("interface I { func f(x:int):int requires { x > 0 } }", "接口方法声明暂不支持")]
    [InlineData("extern \"dll\" func f(x:int):int requires { x > 0 }", "extern 函数暂不支持")]
    [InlineData("record R() { invariant { true } }", "record 声明暂不支持 invariant")]
    [InlineData("union U { invariant { true } }", "union 声明暂不支持 invariant")]
    [InlineData("interface I { invariant { true } }", "接口声明暂不支持 invariant")]
    public void UnsupportedContractShapes_ReportExplicitSyntaxErrors(string code, string expectedMessagePart)
    {
        var error = Assert.Throws<SyntaxError>(() => Parse(code));
        Assert.Contains(expectedMessagePart, error.Message);
    }

    [Fact]
    public void ClauseKeywords_AreRegisteredIdentitiesWithoutChangingExistingNumbers()
    {
        Assert.Equal(12, (int)ContextualKeywordType.Requires);
        Assert.Equal(13, (int)ContextualKeywordType.Ensures);
        Assert.Equal(14, (int)ContextualKeywordType.Invariant);
        Assert.Equal(15, (int)ContextualKeywordType.Result);
        Assert.Equal(11, (int)ContextualKeywordType.Union);
    }
}
