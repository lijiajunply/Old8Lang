using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Statement;

/// <summary>
/// Try-Catch-Finally 语句解析测试
/// </summary>
[Collection("Sequential")]
public class TryStatementTests
{
    #region 基本 Try-Catch 测试

    /// <summary>
    /// 测试简单的 try-catch 语句
    /// </summary>
    [Fact]
    public void ParseTryStatement_SimpleTryCatch_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    a <- 10
} catch (e) {
    b <- 20
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    /// <summary>
    /// 测试带有异常过滤器 (where 子句) 的 catch 块
    /// </summary>
    [Fact]
    public void ParseTryStatement_CatchWithFilter_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    a <- 10 / 0
} catch (e) where e.Code == 404 {
    PrintLine(""Not Found"")
} catch (e) {
    PrintLine(""Other Error"")
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
        var tryStmt = (TryStatement)result[0];
        Assert.Equal(2, tryStmt.CatchClauses.Count);
        
        // 检查第一个 catch 块的过滤器
        var filter1 = tryStmt.CatchClauses[0].Filter;
        Assert.NotNull(filter1);
        
        // 检查第二个 catch 块的过滤器（应该为 null）
        var filter2 = tryStmt.CatchClauses[1].Filter;
        Assert.Null(filter2);
    }

    /// <summary>
    /// 测试不带括号的 catch 块（应该成功，因为括号是可选的）
    /// </summary>
    [Fact]
    public void ParseTryStatement_CatchWithoutParentheses_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    a <- 10
} catch {
    b <- 20
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    #endregion

    #region Try-Catch-Finally 测试

    /// <summary>
    /// 测试 try-catch-finally 语句
    /// </summary>
    [Fact]
    public void ParseTryStatement_TryCatchFinally_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    a <- 10
} catch (e) {
    b <- 20
} finally {
    c <- 30
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    /// <summary>
    /// 测试只有 try-finally（没有 catch）
    /// </summary>
    [Fact]
    public void ParseTryStatement_TryFinally_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    a <- 10
} finally {
    b <- 20
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    /// <summary>
    /// 测试 finally 块中的单行语句
    /// </summary>
    [Fact]
    public void ParseTryStatement_FinallyWithSingleStatement_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    a <- 10
} catch (e) {
    b <- 20
} finally
    c <- 30";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    #endregion

    #region 多个 Catch 块测试

    /// <summary>
    /// 测试多个 catch 块
    /// </summary>
    [Fact]
    public void ParseTryStatement_MultipleCatchBlocks_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    a <- 10 / 0
} catch (SyntaxError e) {
    PrintLine(""Syntax Error"")
} catch (RuntimeError e) {
    PrintLine(""Runtime Error"")
} catch (e) {
    PrintLine(""Other Error"")
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    /// <summary>
    /// 测试多个 catch 块加 finally
    /// </summary>
    [Fact]
    public void ParseTryStatement_MultipleCatchBlocksWithFinally_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    a <- 10
} catch (TypeError e) {
    b <- 1
} catch (ValueError e) {
    b <- 2
} catch (Exception e) {
    b <- 3
} finally {
    c <- 100
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    #endregion

    #region 嵌套 Try-Catch 测试

    /// <summary>
    /// 测试嵌套的 try-catch 语句
    /// </summary>
    [Fact]
    public void ParseTryStatement_NestedTryCatch_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    try {
        a <- 10 / 0
    } catch (innerE) {
        PrintLine(innerE)
    }
} catch (outerE) {
    PrintLine(outerE)
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    /// <summary>
    /// 测试嵌套的 try-catch-finally
    /// </summary>
    [Fact]
    public void ParseTryStatement_NestedTryCatchFinally_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    try {
        a <- 10
    } catch (e1) {
        b <- 20
    } finally {
        c <- 30
    }
} catch (e2) {
    d <- 40
} finally {
    e <- 50
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    #endregion

    #region 错误场景测试

    /// <summary>
    /// 测试缺少 try 块 - 应该抛出语法错误
    /// </summary>
    [Fact]
    public void ParseTryStatement_MissingTryBlock_ThrowsSyntaxError()
    {
        // Arrange
        var code = @"
try
catch (e) {
    a <- 10
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act & Assert
        Assert.ThrowsAny<SyntaxError>(() => parser.ParseProgram());
    }

    /// <summary>
    /// 测试缺少 catch 块中的右括号
    /// </summary>
    [Fact]
    public void ParseTryStatement_MissingCatchRightParen_ThrowsSyntaxError()
    {
        // Arrange
        var code = @"
try {
    a <- 10
} catch (e {
    b <- 20
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act & Assert
        Assert.ThrowsAny<SyntaxError>(() => parser.ParseProgram());
    }

    /// <summary>
    /// 测试缺少 catch 块的左括号
    /// </summary>
    [Fact]
    public void ParseTryStatement_MissingCatchLeftParen_ThrowsSyntaxError()
    {
        // Arrange
        var code = @"
try {
    a <- 10
} catch e) {
    b <- 20
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act & Assert
        Assert.ThrowsAny<SyntaxError>(() => parser.ParseProgram());
    }

    /// <summary>
    /// 测试缺少 catch 块体
    /// </summary>
    [Fact]
    public void ParseTryStatement_MissingCatchBlock_ThrowsSyntaxError()
    {
        // Arrange
        var code = @"
try {
    a <- 10
} catch (e)";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act & Assert
        Assert.ThrowsAny<SyntaxError>(() => parser.ParseProgram());
    }

    /// <summary>
    /// 测试缺少 finally 块体
    /// </summary>
    [Fact]
    public void ParseTryStatement_MissingFinallyBlock_ThrowsSyntaxError()
    {
        // Arrange
        var code = @"
try {
    a <- 10
} catch (e) {
    b <- 20
} finally";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act & Assert
        Assert.ThrowsAny<SyntaxError>(() => parser.ParseProgram());
    }

    /// <summary>
    /// 测试空的 try 块
    /// </summary>
    [Fact]
    public void ParseTryStatement_EmptyTryBlock_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
} catch (e) {
    a <- 10
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    /// <summary>
    /// 测试空的 catch 块
    /// </summary>
    [Fact]
    public void ParseTryStatement_EmptyCatchBlock_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    a <- 10
} catch (e) {
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    /// <summary>
    /// 测试空的 finally 块
    /// </summary>
    [Fact]
    public void ParseTryStatement_EmptyFinallyBlock_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    a <- 10
} catch (e) {
    b <- 20
} finally {
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    #endregion

    #region Try-Catch 与其他语句结合测试

    /// <summary>
    /// 测试 try-catch 中包含 if 语句
    /// </summary>
    [Fact]
    public void ParseTryStatement_WithIfStatement_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    if x > 0 {
        a <- 10
    }
} catch (e) {
    if y > 0 {
        b <- 20
    }
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    /// <summary>
    /// 测试 try-catch 中包含循环
    /// </summary>
    [Fact]
    public void ParseTryStatement_WithLoop_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    for i <- 0, i < 10, i <- i + 1 {
        PrintLine(i)
    }
} catch (e) {
    while true {
        break
    }
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    /// <summary>
    /// 测试 try-catch 中包含 throw 语句
    /// </summary>
    [Fact]
    public void ParseTryStatement_WithThrowStatement_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    throw ""Error message""
} catch (e) {
    PrintLine(e)
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    /// <summary>
    /// 测试 catch 块中重新抛出异常
    /// </summary>
    [Fact]
    public void ParseTryStatement_RethrowInCatch_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
try {
    a <- 10 / 0
} catch (e) {
    PrintLine(e)
    throw e
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        Assert.IsType<TryStatement>(result[0]);
    }

    #endregion

    #region 函数中的 Try-Catch 测试

    /// <summary>
    /// 测试函数中的 try-catch-finally 与 return
    /// </summary>
    [Fact]
    public void ParseTryStatement_InFunctionWithReturn_ParsesSuccessfully()
    {
        // Arrange
        var code = @"
func test() {
    try {
        return 10
    } catch (e) {
        return 20
    }
}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        // 函数声明不计入 Count
        Assert.True(result.Count >= 0);
    }

    #endregion

    #region S0 基线特征

    [Fact]
    public void ParseTryStatement_S0_CatchHeadsDisambiguateSingleNameAndDiscard()
    {
        var program = ParserTestHost.Parse("""
            try { } catch (e) { }
            try { } catch (_) { }
            try { } catch () { }
            try { } catch { }
            try { } catch (ValueError) { }
            try { } catch (ValueError e) { }
            try { } catch (e) where e == "x" { }
            try { } catch (Exception) { }
            """);

        Assert.Equal(8, program.Count);
        var statements = Enumerable.Range(0, 8)
            .Select(index => Assert.IsType<TryStatement>(program[index]))
            .ToArray();

        foreach (var statement in statements)
        {
            Assert.Single(statement.CatchClauses);
            Assert.Equal(2, statement.Count);
        }

        var single = statements[0].CatchClauses[0];
        Assert.Empty(single.Types);
        Assert.Equal(CatchBindingKind.Named, single.BindingKind);
        Assert.Equal("e", single.Variable?.IdName);
        Assert.Null(single.Filter);

        var discard = statements[1].CatchClauses[0];
        Assert.Empty(discard.Types);
        Assert.Equal(CatchBindingKind.Discard, discard.BindingKind);
        Assert.Null(discard.Variable);

        var emptyHead = statements[2].CatchClauses[0];
        Assert.Empty(emptyHead.Types);
        Assert.Equal(CatchBindingKind.Omitted, emptyHead.BindingKind);
        Assert.Null(emptyHead.Variable);

        var bare = statements[3].CatchClauses[0];
        Assert.Empty(bare.Types);
        Assert.Equal(CatchBindingKind.Omitted, bare.BindingKind);
        Assert.Null(bare.Variable);

        var typeOnly = statements[4].CatchClauses[0];
        Assert.Equal("ValueError", typeOnly.Types.Single().Name);
        Assert.Equal(CatchBindingKind.Omitted, typeOnly.BindingKind);
        Assert.Null(typeOnly.Variable);

        var typed = statements[5].CatchClauses[0];
        Assert.Equal("ValueError", typed.Types.Single().Name);
        Assert.Equal(CatchBindingKind.Named, typed.BindingKind);
        Assert.Equal("e", typed.Variable?.IdName);

        var filtered = statements[6].CatchClauses[0];
        Assert.Empty(filtered.Types);
        Assert.Equal(CatchBindingKind.Named, filtered.BindingKind);
        Assert.Equal("e", filtered.Variable?.IdName);
        Assert.NotNull(filtered.Filter);

        var exceptionWildcard = statements[7].CatchClauses[0];
        Assert.Equal("Exception", exceptionWildcard.Types.Single().Name);
        Assert.Equal(CatchBindingKind.Omitted, exceptionWildcard.BindingKind);
        Assert.Null(exceptionWildcard.Variable);
    }

    [Fact]
    public void ParseTryStatement_S0_SingleStatementFinallyAndOrphanTryParse()
    {
        var program = ParserTestHost.Parse("""
            try { PrintLine("a") } finally PrintLine("b")
            try { PrintLine("orphan") }
            try { PrintLine("c") } finally { PrintLine("d") }
            """);

        Assert.Equal(3, program.Count);
        var first = Assert.IsType<TryStatement>(program[0]);
        Assert.Empty(first.CatchClauses);
        Assert.NotNull(first.FinallyBlock);
        Assert.Equal(1, first.FinallyBlock!.Count);
        Assert.Equal(2, first.Count);

        var orphan = Assert.IsType<TryStatement>(program[1]);
        Assert.Empty(orphan.CatchClauses);
        Assert.Null(orphan.FinallyBlock);
        Assert.Equal(1, orphan.Count);

        var blockFinally = Assert.IsType<TryStatement>(program[2]);
        Assert.NotNull(blockFinally.FinallyBlock);
        Assert.Equal(1, blockFinally.FinallyBlock!.Count);
        Assert.Equal(2, blockFinally.Count);
    }

    [Fact]
    public void ParseThrowStatement_S0_MultilineExpressionParsesAndBareThrowRejects()
    {
        var program = ParserTestHost.Parse("""
            try {
                throw
                    "multiline"
            } catch (e) { }
            """);

        var statement = Assert.IsType<TryStatement>(program[0]);
        var thrown = Assert.IsType<ThrowStatement>(statement.TryBlock[0]);
        Assert.Equal(2, thrown.Position.Line);
        Assert.Equal("throw \"multiline\"", thrown.ToString());
        Assert.Equal("multiline", thrown.Expression!.ToString()?.Trim('"'));

        // S3 起裸 throw 仅能在 catch 处理体内使用，错误定位到 throw 本身（第 2 行）。
        var error = Assert.Throws<SyntaxError>(() =>
            ParserTestHost.Parse("try {\n    throw\n} catch (e) { }"));
        Assert.Equal(2, error.Position.Line);
        Assert.Equal(SyntaxError.ErrorCode, ((Old8Exception)error).ErrorCode);
        Assert.Contains("裸 throw", error.Message);
    }

    #endregion
}
