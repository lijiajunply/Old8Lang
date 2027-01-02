using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Statements;

/// <summary>01–17 候选扩展的 AST 形状、关键字身份与源码位置回归。</summary>
public class CandidateExtensionsSyntaxTests
{
    private static BlockStatement Parse(string code)
    {
        var tokens = LangTokenizer.Tokenize(code);
        return new LangParser.LangParser(tokens, code, "candidate_extensions.old8").ParseProgram();
    }

    private static IEnumerable<OldStatement> AllStatements(BlockStatement block) =>
        block.ImportStatements.Concat(block.OtherStatements);

    [Fact]
    public void DictionaryComprehensionAndSpread_BuildDedicatedNodesWithPositions()
    {
        const string code = """
            result <- {k: pair for pair in pairs if pair > 0}
            merged <- {...a, "n": 2, ...b, key: x}
            """;
        var program = Parse(code);
        var statements = AllStatements(program).OfType<SetStatement>().ToArray();
        Assert.Equal(2, statements.Length);

        var comprehension = Assert.IsType<DictionaryComprehensionExpression>(statements[0].Value);
        Assert.Equal(1, comprehension.Position.Line);
        Assert.IsType<LangId>(comprehension.Key);
        Assert.IsType<LangId>(comprehension.Value);
        var clause = Assert.Single(comprehension.Clauses);
        Assert.IsType<LangId>(clause.Iterable);
        Assert.IsType<Operation>(clause.Condition);
        Assert.Equal(1, clause.Position.Line);

        var literal = Assert.IsType<DictionaryLiteralExpression>(statements[1].Value);
        Assert.Equal(4, literal.Items.Count);
        Assert.IsType<DictionarySpreadItem>(literal.Items[0]);
        Assert.IsType<DictionaryKeyValueItem>(literal.Items[1]);
        Assert.IsType<DictionarySpreadItem>(literal.Items[2]);
        Assert.IsType<DictionaryKeyValueItem>(literal.Items[3]);
        Assert.Equal(2, literal.Position.Line);
        Assert.Equal(2, literal.Entries.Count);
        Assert.True(literal.Items[0].Position.Column > 0);
        Assert.Equal(2, literal.Items[2].Position.Line);
    }

    [Fact]
    public void ChainedComparison_PreservesOperandsOperatorsAndPositions()
    {
        const string code = "ok <- 0 <= next() < 10";
        var program = Parse(code);
        var set = Assert.Single(AllStatements(program).OfType<SetStatement>());
        var chain = Assert.IsType<ChainedComparisonExpression>(set.Value);
        Assert.Equal(3, chain.Operands.Count);
        Assert.Equal([LangTokenType.LessThanEquals, LangTokenType.LessThan], chain.Operators);
        Assert.Equal(2, chain.OperatorPositions.Count);
        Assert.Equal(1, chain.Position.Line);
        Assert.Equal(1, chain.OperatorPositions[0].Line);
        Assert.Equal(code.IndexOf("<=", StringComparison.Ordinal), chain.OperatorPositions[0].Column);
        Assert.Equal(code.IndexOf(" < 10", StringComparison.Ordinal) + 1, chain.OperatorPositions[1].Column);
    }

    [Fact]
    public void TypeAliases_RecordTargetsLiteralsRefinementAndDistinctModifier()
    {
        const string code = """
            type State <- "idle" | "running" | "done"
            type Age <- int where 0 <= value and value <= 150
            distinct OrderId <- int
            """;
        var program = Parse(code);
        var aliases = AllStatements(program).OfType<TypeAliasDeclaration>().ToArray();
        Assert.Equal(3, aliases.Length);

        var state = aliases[0];
        Assert.False(state.IsDistinct);
        Assert.Equal(1, state.Position.Line);
        Assert.Equal(["idle", "running", "done"], state.Literals.Select(item => item.Value));
        Assert.All(state.Literals, item => Assert.Equal(1, item.Position.Line));

        var age = aliases[1];
        Assert.Equal("int", age.TargetType);
        var refinement = Assert.IsType<Operation>(age.Refinement);
        Assert.Equal(LangTokenType.And, refinement.Opera);
        Assert.Equal(2, age.Position.Line);

        var order = aliases[2];
        Assert.True(order.IsDistinct);
        Assert.Equal("int", order.BaseType);
        Assert.Equal(3, order.Position.Line);
    }

    [Theory]
    [InlineData("type Fn <- (int, string) -> bool", "(int,string)->bool")]
    [InlineData("type NullableFn <- ((int) -> int)?", "((int)->int)?")]
    [InlineData("type AsyncFn <- async (int) -> int", "async (int)->int")]
    public void FunctionAndAsyncFunctionTypeAnnotations_Parse(string code, string expected)
    {
        var program = Parse(code);
        var alias = Assert.Single(AllStatements(program).OfType<TypeAliasDeclaration>());
        Assert.Equal(expected, alias.TargetType);
    }

    [Fact]
    public void GenericDefaultTypes_AreStoredOnFunctionAndClassParameters()
    {
        const string code = """
            func identity<T <- string, U <- int>(x:T):T -> x
            class Box<T <- string> {
                public value:T
            }
            """;
        var program = Parse(code);
        var function = Assert.Single(AllStatements(program).OfType<FuncInit>());
        Assert.Equal(2, function.Syntax.GenericParameters!.Count);
        Assert.Equal("string", function.Syntax.GenericParameters[0].DefaultType);
        Assert.Equal("int", function.Syntax.GenericParameters[1].DefaultType);
        var classInit = Assert.Single(AllStatements(program).OfType<ClassInit>());
        Assert.Equal("string", Assert.Single(classInit.Syntax.GenericParameters!).DefaultType);
    }

    [Fact]
    public void ResultPropagation_RecordsOperatorPositionAsExpressionPosition()
    {
        const string code = """
            func read():Result<int, string> {
                return Result<int, string>.Ok(1)
            }
            func bad():Result<int, string> {
                v <-? read()
                return Result<int, string>.Ok(v)
            }
            """;
        var program = Parse(code);
        var bad = AllStatements(program).OfType<FuncInit>()
            .Single(function => function.Syntax.Id?.IdName == "bad");
        var set = Assert.Single(bad.Body.OtherStatements.OfType<SetStatement>());
        var propagation = Assert.IsType<ResultPropagationExpression>(set.Value);
        Assert.Equal(5, propagation.Position.Line);
        var line = code.Replace("\r\n", "\n").Split('\n')[4];
        Assert.Equal(line.IndexOf("<-?", StringComparison.Ordinal), propagation.Position.Column);
    }

    [Fact]
    public void AwaitUsingAndAsyncScope_CaptureAwaitFlagLocationsAndBlock()
    {
        const string code = """
            async func use():int {
                await using r <- make() {
                    return await work()
                }
            }
            async func main():int {
                async scope {
                    a <- child()
                }
                return 1
            }
            """;
        var program = Parse(code);
        var functions = AllStatements(program).OfType<AsyncFuncInit>().ToArray();
        Assert.Equal(2, functions.Length);
        var useStatement = Assert.Single(functions[0].Body.OtherStatements.OfType<UsingStatement>());
        Assert.True(useStatement.IsAwait);
        Assert.Equal("r", useStatement.VariableName);
        Assert.Equal(2, useStatement.Position.Line);
        Assert.Equal(2, useStatement.VariablePosition.Line);
        Assert.NotEmpty(useStatement.BlockStatement.OtherStatements);

        var scope = Assert.Single(functions[1].Body.OtherStatements.OfType<AsyncScopeStatement>());
        Assert.Equal(7, scope.Position.Line);
        Assert.NotEmpty(scope.Block.OtherStatements);
    }

    [Fact]
    public void LoopAndRecordInvariants_AreStoredWithDistinctPositions()
    {
        const string code = """
            record User(name:string, age:int) {
                invariant { this.age >= 0 }
            }
            func loop():int {
                i <- 0
                while i < 3
                    invariant { 0 <= i and i <= 3 }
                {
                    i <- i + 1
                }
                return i
            }
            """;
        var program = Parse(code);
        var record = Assert.Single(AllStatements(program).OfType<ClassInit>());
        Assert.True(record.Syntax.IsRecord);
        Assert.Equal(2, record.Syntax.RecordFields.Count);
        var recordInvariant = Assert.Single(record.Syntax.Invariants);
        Assert.Equal(ContractClauseKind.Invariant, recordInvariant.Kind);
        Assert.Equal(2, recordInvariant.Position.Line);
        Assert.Equal("this.age >= 0", recordInvariant.Text);

        var function = Assert.Single(AllStatements(program).OfType<FuncInit>());
        var loop = Assert.Single(function.Body.OtherStatements.OfType<WhileStatement>());
        var loopInvariant = Assert.Single(loop.Invariants);
        Assert.Equal(ContractClauseKind.Invariant, loopInvariant.Kind);
        Assert.Equal(7, loopInvariant.Position.Line);
        Assert.Equal("0 <= i and i <= 3", loopInvariant.Text);
        Assert.IsType<Operation>(loopInvariant.Predicate);
    }

    [Fact]
    public void ComptimePrefix_ProducesDedicatedNodeAtKeywordPosition()
    {
        const string code = "x <- comptime 16 + 1";
        var program = Parse(code);
        var set = Assert.Single(AllStatements(program).OfType<SetStatement>());
        var comptime = Assert.IsType<ComptimeExpression>(set.Value);
        Assert.Equal(1, comptime.Position.Line);
        Assert.Equal(code.IndexOf("comptime", StringComparison.Ordinal), comptime.Position.Column);
        Assert.IsType<Operation>(comptime.Expression);
    }

    [Theory]
    [InlineData("x <- comptime -1")]
    [InlineData("x <- comptime (1 + 2) * 2")]
    public void ComptimePrefix_AllowsUnaryAndSubExpression(string code)
    {
        var program = Parse(code);
        var set = Assert.Single(AllStatements(program).OfType<SetStatement>());
        var comptime = Assert.IsType<ComptimeExpression>(set.Value);
        Assert.IsType<Operation>(comptime.Expression);
        Assert.Equal(1, set.Position.Line);
    }

    [Fact]
    public void ComptimeRhs_ParsesBinaryOperandAfterOuterOperator()
    {
        var program = Parse("x <- 1 + comptime 2");
        var set = Assert.Single(AllStatements(program).OfType<SetStatement>());
        var operation = Assert.IsType<Operation>(set.Value);
        Assert.Equal(LangTokenType.Plus, operation.Opera);
        Assert.IsType<ComptimeExpression>(operation.Right);
    }

    [Fact]
    public void ResultPropagation_MultiLineTernaryAndTypedDeclarationDisambiguate()
    {
        const string code = """
            func read():Result<int, string> {
                return Result<int, string>.Ok(1)
            }
            func multi(flag:bool):int {
                v <- flag ?
                    1 :
                    2
                return v
            }
            func propagated():Result<int, string> {
                v <-? read()
                typed:int <- 1
                return Result<int, string>.Ok(v + typed)
            }
            """;
        var program = Parse(code);
        var functions = AllStatements(program).OfType<FuncInit>()
            .ToDictionary(function => function.Syntax.Id!.IdName);
        var multiSet = Assert.Single(functions["multi"].Body.OtherStatements.OfType<SetStatement>());
        var ternary = Assert.IsType<TernaryExpression>(multiSet.Value);
        Assert.IsType<LangId>(ternary.Condition);
        Assert.Equal(5, ternary.Position.Line);

        var sets = functions["propagated"].Body.OtherStatements.OfType<SetStatement>().ToArray();
        Assert.Equal(2, sets.Length);
        var propagation = Assert.IsType<ResultPropagationExpression>(sets[0].Value);
        Assert.Equal(11, propagation.Position.Line);
        Assert.Equal("int", sets[1].Id!.AssumptionType);
    }

    [Fact]
    public void Ternary_MissingColonStillReportsSyntaxDiagnostic()
    {
        var error = Assert.Throws<SyntaxError>(() => Parse("x <- flag ? 1 + 2"));
        Assert.Contains("缺少 ':'", error.Message);
    }

    [Theory]
    [InlineData("async scope { PrintLine(\"x\") }", "异步函数")]
    [InlineData("async func f():int { defer { async scope { PrintLine(\"x\") } } return 1 }", "defer")]
    public void AsyncScope_RejectedInNonResumableContexts(string code, string messagePart)
    {
        var error = Assert.Throws<SyntaxError>(() => Parse(code));
        Assert.Contains(messagePart, error.Message);
    }

    [Theory]
    [InlineData("comptime - 1")]
    [InlineData("comptime-1")]
    public void ComptimeIdentifier_SubtractionPreservesLeftOperand(string expression)
    {
        var set = Assert.Single(AllStatements(Parse($"x <- {expression}")).OfType<SetStatement>());
        var subtraction = Assert.IsType<Operation>(set.Value);
        Assert.Equal(LangTokenType.Minus, subtraction.Opera);
        Assert.Equal("comptime", Assert.IsType<LangId>(subtraction.Left).IdName);
    }
}
