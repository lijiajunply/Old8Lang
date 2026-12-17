using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Statement;

[Collection("Sequential")]
public class TryStatementS4Tests
{
    [Fact]
    public void ParseCatchUnion_S4_PreservesTypesPositionsBindingFilterAndBody()
    {
        const string code = """
            try {
                PrintLine("body")
            } catch (ValueError | TypeError err) where err.Code == 1 {
                PrintLine("union")
            } catch (KeyError) {
                PrintLine("single")
            } catch (a | b) {
                PrintLine("lower")
            } catch (_) {
                PrintLine("discard")
            }
            """;

        var program = ParserTestHost.Parse(code);
        var tryStmt = Assert.IsType<TryStatement>(program[0]);
        var lines = code.Split('\n');
        Assert.Equal(4, tryStmt.CatchClauses.Count);

        var union = tryStmt.CatchClauses[0];
        Assert.Equal(["ValueError", "TypeError"], union.Types.Select(type => type.Name));
        Assert.Equal(lines[2].IndexOf("ValueError", StringComparison.Ordinal), union.Types[0].Position.Column);
        Assert.Equal(lines[2].IndexOf("TypeError", StringComparison.Ordinal), union.Types[1].Position.Column);
        Assert.Equal(3, union.Types[0].Position.Line);
        Assert.Equal(CatchBindingKind.Named, union.BindingKind);
        Assert.Equal("err", union.Variable?.IdName);
        Assert.Equal(lines[2].IndexOf("err", StringComparison.Ordinal), union.Variable?.Position.Column);
        Assert.NotNull(union.Filter);
        Assert.Contains("err.Code", union.Filter!.ToString(), StringComparison.Ordinal);
        Assert.Equal(3, union.Filter.Position.Line);
        Assert.Equal(1, union.Body.Count);
        Assert.Equal(lines[2].IndexOf("catch", StringComparison.Ordinal), union.Position.Column);
        Assert.Equal(3, union.Position.Line);
        Assert.Equal(5, union.EndPosition.Line);

        var single = tryStmt.CatchClauses[1];
        Assert.Equal("KeyError", single.Types.Single().Name);
        Assert.Equal(lines[4].IndexOf("KeyError", StringComparison.Ordinal), single.Types[0].Position.Column);
        Assert.Equal(CatchBindingKind.Omitted, single.BindingKind);
        Assert.Null(single.Variable);
        Assert.Equal("exception", single.BoundName);
        Assert.Null(single.Filter);
        Assert.Equal(1, single.Body.Count);

        var lower = tryStmt.CatchClauses[2];
        Assert.Equal(["a", "b"], lower.Types.Select(type => type.Name));
        Assert.Equal(CatchBindingKind.Omitted, lower.BindingKind);
        Assert.Equal("exception", lower.BoundName);
        Assert.Null(lower.Variable);

        var discard = tryStmt.CatchClauses[3];
        Assert.Empty(discard.Types);
        Assert.Equal(CatchBindingKind.Discard, discard.BindingKind);
        Assert.Null(discard.Variable);
        Assert.Null(discard.BoundName);
        Assert.Equal(lines[8].IndexOf("catch", StringComparison.Ordinal), discard.Position.Column);
        Assert.Equal(9, discard.Position.Line);
        Assert.Equal(11, discard.EndPosition.Line);
    }

    [Fact]
    public void ParseCatchUnion_S4_TrailingDiscardAndLowercaseTypesWithVariable()
    {
        const string code = """
            try { }
            catch (ValueError | TypeError _) { }
            catch (ValueError | _) { }
            catch (a | b err) where err != null { }
            catch (Exception e) { }
            catch (Exception) { }
            """;

        var program = ParserTestHost.Parse(code);
        var tryStmt = Assert.IsType<TryStatement>(program[0]);
        Assert.Equal(5, tryStmt.CatchClauses.Count);

        var trailingDiscard = tryStmt.CatchClauses[0];
        Assert.Equal(["ValueError", "TypeError"], trailingDiscard.Types.Select(type => type.Name));
        Assert.Equal(CatchBindingKind.Discard, trailingDiscard.BindingKind);
        Assert.Null(trailingDiscard.Variable);
        Assert.Null(trailingDiscard.BoundName);

        var inlineDiscard = tryStmt.CatchClauses[1];
        Assert.Equal("ValueError", inlineDiscard.Types.Single().Name);
        Assert.Equal(CatchBindingKind.Discard, inlineDiscard.BindingKind);
        Assert.Null(inlineDiscard.Variable);

        var lowercase = tryStmt.CatchClauses[2];
        Assert.Equal(["a", "b"], lowercase.Types.Select(type => type.Name));
        Assert.Equal(CatchBindingKind.Named, lowercase.BindingKind);
        Assert.Equal("err", lowercase.Variable?.IdName);
        Assert.NotNull(lowercase.Filter);

        var namedException = tryStmt.CatchClauses[3];
        Assert.Equal("Exception", namedException.Types.Single().Name);
        Assert.Equal(CatchBindingKind.Named, namedException.BindingKind);
        Assert.Equal("e", namedException.Variable?.IdName);

        var omittedException = tryStmt.CatchClauses[4];
        Assert.Equal("Exception", omittedException.Types.Single().Name);
        Assert.Equal(CatchBindingKind.Omitted, omittedException.BindingKind);
        Assert.Equal("exception", omittedException.BoundName);
    }

    public static IEnumerable<object[]> MalformedHeaders()
    {
        yield return ["catch (| ValueError) { PrintLine(\"bad\") }", "|", 0, "缺少异常类型"];
        yield return ["catch (ValueError |) { PrintLine(\"bad\") }", "|", 0, "缺少类型"];
        yield return ["catch (ValueError || TypeError) { PrintLine(\"bad\") }", "||", 0, "||"];
        yield return ["catch (ValueError e | TypeError f) { PrintLine(\"bad\") }", "|", 0, "不能为每项分别写变量"];
        yield return ["catch (ValueError | TypeError | KeyError |) { PrintLine(\"bad\") }", "|", 2, "缺少类型"];
        yield return ["catch (ValueError | TypeError { PrintLine(\"bad\") }", "{", 0, "意外的标记"];
        yield return ["catch (ValueError | TypeError where true { PrintLine(\"bad\") }", "where", 0, "缺少右括号"];
    }

    [Theory]
    [MemberData(nameof(MalformedHeaders))]
    public void ParseCatchUnion_S4_RejectsMalformedHeaderAndRecoversToNextCatch(
        string malformedHeader, string offendingToken, int tokenOccurrence, string messagePart)
    {
        var code = $$"""
            try { PrintLine("body") }
            {{malformedHeader}}
            catch (KeyError e) { PrintLine("next") }
            finally { PrintLine("fin") }
            """;

        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        var error = Assert.Throws<SyntaxError>(() => parser.ParseProgram());
        Assert.Equal(SyntaxError.ErrorCode, ((Old8Exception)error).ErrorCode);
        Assert.Single(parser.SyntaxErrors);
        var lines = code.Split('\n');
        Assert.Equal(2, error.Position.Line);
        var searchFrom = 0;
        var column = -1;
        for (var i = 0; i <= tokenOccurrence; i++)
        {
            column = lines[1].IndexOf(offendingToken, searchFrom, StringComparison.Ordinal);
            searchFrom = column + offendingToken.Length;
        }
        Assert.Equal(column, error.Position.Column);
        Assert.Contains(messagePart, error.Message);
        Assert.Equal(offendingToken, error.Position.TokenValue);
    }

    [Theory]
    [InlineData("await f()", "await", "catch 过滤条件内不支持直接 await")]
    [InlineData("yield 1", "yield", "catch 过滤条件内不支持直接 yield")]
    public void ParseCatchFilter_S4_RejectsDirectAwaitAndYieldAtFilterPosition(
        string filterExpression, string offendingToken, string messagePart)
    {
        var code = $$"""
            async func f() -> bool { return true }
            async func g() {
                try { throw "x" } catch (e) where {{filterExpression}} {
                    PrintLine("bad")
                }
            }
            """;

        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        var error = Assert.Throws<SyntaxError>(() => parser.ParseProgram());
        Assert.Equal(SyntaxError.ErrorCode, ((Old8Exception)error).ErrorCode);
        Assert.Equal(3, error.Position.Line);
        var lines = code.Split('\n');
        Assert.Equal(lines[2].IndexOf(offendingToken, StringComparison.Ordinal), error.Position.Column);
        Assert.Contains(messagePart, error.Message);
    }

    [Fact]
    public void ParseCatchFilter_S4_AllowsAwaitInNestedLambdaAndYieldInHandler()
    {
        const string code = """
            async func f() -> bool { return true }
            async func g() {
                try { throw "x" } catch (e) where (() -> {
                    r <- await f()
                    return r
                })() {
                    PrintLine("ok")
                }
            }
            func gen() {
                try { throw "x" } catch (e) where e != "" {
                    yield 1
                }
            }
            """;

        var program = ParserTestHost.Parse(code);
        Assert.Equal(3, program.ImportStatements.Count);
        var asyncFunc = Assert.IsType<AsyncFuncInit>(program.GetImportStatement(1));
        var asyncTry = Assert.IsType<TryStatement>(asyncFunc.Body[0]);
        Assert.NotNull(asyncTry.CatchClauses[0].Filter);

        var generator = Assert.IsType<FuncInit>(program.GetImportStatement(2));
        var generatorTry = Assert.IsType<TryStatement>(generator.Body[0]);
        var handlerBody = generatorTry.CatchClauses[0].Body;
        Assert.Equal(1, handlerBody.Count);
        Assert.IsType<YieldStatement>(handlerBody[0]);
    }

    [Fact]
    public void ParseCatchUnion_S4_RecoversAndKeepsReportingLaterMalformedClause()
    {
        const string code = """
            try { PrintLine("body") }
            catch (ValueError |) { PrintLine("bad-1") }
            catch (| TypeError) { PrintLine("bad-2") }
            finally { PrintLine("fin") }
            """;

        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        var error = Assert.Throws<SyntaxError>(() => parser.ParseProgram());
        Assert.Equal(2, error.Position.Line);
        Assert.Equal(2, parser.SyntaxErrors.Count);
        Assert.Contains("缺少类型", parser.SyntaxErrors[0].Message);
        Assert.Contains("缺少异常类型", parser.SyntaxErrors[1].Message);
    }
}
