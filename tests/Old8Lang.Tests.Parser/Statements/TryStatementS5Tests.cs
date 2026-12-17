using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Statement;

/// <summary>
/// S5 成功分支：else 的语法位置、孤立/重复/次序错误，以及 AST Count 与索引遍历顺序。
/// </summary>
[Collection("Sequential")]
public class TryStatementS5Tests
{
    [Fact]
    public void ParseTryElse_S5_KeepsCountAndIndexOrderTryCatchesElseFinally()
    {
        const string code = """
            try {
                PrintLine("try")
            } catch (ValueError e) {
                PrintLine("catch-1")
            } catch (KeyError) {
                PrintLine("catch-2")
            } else {
                PrintLine("else")
            } finally {
                PrintLine("finally")
            }
            """;

        var program = ParserTestHost.Parse(code);
        var tryStmt = Assert.IsType<TryStatement>(program[0]);
        Assert.Equal(2, tryStmt.CatchClauses.Count);
        Assert.NotNull(tryStmt.ElseBlock);
        Assert.NotNull(tryStmt.FinallyBlock);
        Assert.Equal(5, tryStmt.Count);

        Assert.Same(tryStmt.TryBlock, tryStmt[0]);
        Assert.Same(tryStmt.CatchClauses[0].Body, tryStmt[1]);
        Assert.Same(tryStmt.CatchClauses[1].Body, tryStmt[2]);
        Assert.Same(tryStmt.ElseBlock, tryStmt[3]);
        Assert.Same(tryStmt.FinallyBlock, tryStmt[4]);
    }

    [Fact]
    public void ParseTryElse_S5_AllowsSharedFinallyBodyWithoutElse()
    {
        const string code = """
            try {
                PrintLine("try")
            } catch (ValueError e) {
                PrintLine("catch")
            } finally {
                PrintLine("finally")
            }
            """;

        var program = ParserTestHost.Parse(code);
        var tryStmt = Assert.IsType<TryStatement>(program[0]);
        Assert.Null(tryStmt.ElseBlock);
        Assert.NotNull(tryStmt.FinallyBlock);
        Assert.Equal(3, tryStmt.Count);
        Assert.Same(tryStmt.FinallyBlock, tryStmt[2]);
    }

    [Theory]
    [InlineData("else { PrintLine(\"else\") }", 2, "else", "至少一个 catch")]
    [InlineData("catch (KeyError) { }\nelse { }\nelse { }", 4, "else", "只能有一个 else")]
    [InlineData("catch (KeyError) { }\nelse { }\ncatch (ValueError) { }", 4, "catch", "必须位于所有 catch 子句之后")]
    public void ParseTryElse_S5_RejectsIllegalPlacementAtOffendingClause(
        string clauses, int expectedLine, string offendingToken, string messagePart)
    {
        var code = $$"""
            try { PrintLine("body") }
            {{clauses}}
            """;

        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        var error = Assert.Throws<SyntaxError>(() => parser.ParseProgram());
        var lines = code.Split('\n');
        var offendingLine = lines[expectedLine - 1];
        Assert.Equal(expectedLine, error.Position.Line);
        Assert.Equal(offendingLine.IndexOf(offendingToken, StringComparison.Ordinal), error.Position.Column);
        Assert.Contains(messagePart, error.Message);
    }

    [Fact]
    public void ParseTryElse_S5_RejectsElseAfterFinally()
    {
        const string code = """
            try { PrintLine("body") }
            catch (ValueError e) { PrintLine("catch") }
            finally { PrintLine("finally") }
            else { PrintLine("else") }
            """;

        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        var error = Assert.Throws<SyntaxError>(() => parser.ParseProgram());
        Assert.Equal(4, error.Position.Line);
        Assert.Equal(0, error.Position.Column);
        Assert.Contains("必须位于 finally 之前", error.Message);
    }

    [Fact]
    public void ParseTryElse_S5_RejectsOrphanElseAfterBareTry()
    {
        const string code = """
            try { PrintLine("body") }
            else { PrintLine("else") }
            """;

        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        var error = Assert.Throws<SyntaxError>(() => parser.ParseProgram());
        Assert.Equal(2, error.Position.Line);
        Assert.Equal(0, error.Position.Column);
        Assert.Contains("至少一个 catch", error.Message);
    }
}