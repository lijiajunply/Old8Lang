using Old8Lang.Syntax;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Tests.Parser.Infrastructure;
using Old8Lang.Error;

namespace Old8Lang.Tests.Parser.Expression;

/// <summary>
/// PrimaryParser 单元测试 - 测试各种字面量和基础表达式解析
/// </summary>
[Collection("Sequential")]
public class PrimaryParserTests
{
    #region 数字字面量测试

    /// <summary>
    /// 测试整数字面量解析 - 123
    /// </summary>
    [Fact]
    public void ParseIntLiteral_ValidInteger_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- 123";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        var intValue = Assert.IsType<ScalarLiteralExpression>(setStmt.Value);
        Assert.Equal(LiteralKind.Int, intValue.Kind);
        Assert.Equal(123, (int)intValue.LiteralValue!);
    }

    /// <summary>
    /// 测试零值整数
    /// </summary>
    [Fact]
    public void ParseIntLiteral_Zero_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- 0";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        var intValue = Assert.IsType<ScalarLiteralExpression>(setStmt.Value);
        Assert.Equal(LiteralKind.Int, intValue.Kind);
        Assert.Equal(0, (int)intValue.LiteralValue!);
    }

    /// <summary>
    /// 测试浮点数字面量解析 - 3.14
    /// </summary>
    [Fact]
    public void ParseDoubleLiteral_ValidDouble_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- 3.14";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        var doubleValue = Assert.IsType<ScalarLiteralExpression>(setStmt.Value);
        Assert.Equal(LiteralKind.Double, doubleValue.Kind);
        Assert.Equal(3.14, (double)doubleValue.LiteralValue!, 2);
    }

    /// <summary>
    /// 测试科学计数法 - 1.23e10
    /// </summary>
    [Fact]
    public void ParseDoubleLiteral_ScientificNotation_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- 1.23e10";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        var doubleValue = Assert.IsType<ScalarLiteralExpression>(setStmt.Value);
        Assert.Equal(LiteralKind.Double, doubleValue.Kind);
        Assert.Equal(1.23e10, (double)doubleValue.LiteralValue!, 2);
    }

    /// <summary>
    /// 测试负指数科学计数法 - 1.23e-5
    /// </summary>
    [Fact]
    public void ParseDoubleLiteral_NegativeExponentScientificNotation_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- 1.23e-5";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        var doubleValue = Assert.IsType<ScalarLiteralExpression>(setStmt.Value);
        Assert.Equal(LiteralKind.Double, doubleValue.Kind);
        Assert.Equal(1.23e-5, (double)doubleValue.LiteralValue!, 10);
    }

    #endregion

    #region 字符串字面量测试

    /// <summary>
    /// 测试字符串字面量解析 - "hello"
    /// </summary>
    [Fact]
    public void ParseStringLiteral_ValidString_ParsesSuccessfully()
    {
        // Arrange
        var code = @"a <- ""hello""";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        var stringValue = Assert.IsType<ScalarLiteralExpression>(setStmt.Value);
        Assert.Equal(LiteralKind.String, stringValue.Kind);
        Assert.Equal("hello", (string)stringValue.LiteralValue!);
    }

    /// <summary>
    /// 测试空字符串
    /// </summary>
    [Fact]
    public void ParseStringLiteral_EmptyString_ParsesSuccessfully()
    {
        // Arrange
        var code = @"a <- """"";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        var stringValue = Assert.IsType<ScalarLiteralExpression>(setStmt.Value);
        Assert.Equal(LiteralKind.String, stringValue.Kind);
        Assert.Equal("", (string)stringValue.LiteralValue!);
    }

    /// <summary>
    /// 测试包含转义序列的字符串 - "hello\nworld"
    /// </summary>
    [Fact]
    public void ParseStringLiteral_WithEscapeSequences_ParsesSuccessfully()
    {
        // Arrange
        var code = @"a <- ""hello\nworld""";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.Equal(LiteralKind.String, Assert.IsType<ScalarLiteralExpression>(setStmt.Value).Kind);
    }

    #endregion

    #region 字符字面量测试

    /// <summary>
    /// 测试字符字面量解析 - 'a'
    /// </summary>
    [Fact]
    public void ParseCharLiteral_ValidChar_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- 'x'";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        var charValue = Assert.IsType<ScalarLiteralExpression>(setStmt.Value);
        Assert.Equal(LiteralKind.Char, charValue.Kind);
        Assert.Equal('x', (char)charValue.LiteralValue!);
    }

    /// <summary>
    /// 测试转义字符 - '\n'
    /// </summary>
    [Fact]
    public void ParseCharLiteral_EscapeChar_ParsesSuccessfully()
    {
        // Arrange
        var code = @"a <- '\n'";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.Equal(LiteralKind.Char, Assert.IsType<ScalarLiteralExpression>(setStmt.Value).Kind);
    }

    #endregion

    #region 布尔字面量测试

    /// <summary>
    /// 测试 true 字面量
    /// </summary>
    [Fact]
    public void ParseBoolLiteral_True_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- true";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        var boolValue = Assert.IsType<ScalarLiteralExpression>(setStmt.Value);
        Assert.Equal(LiteralKind.Bool, boolValue.Kind);
        Assert.True((bool)boolValue.LiteralValue!);
    }

    /// <summary>
    /// 测试 false 字面量
    /// </summary>
    [Fact]
    public void ParseBoolLiteral_False_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- false";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        var boolValue = Assert.IsType<ScalarLiteralExpression>(setStmt.Value);
        Assert.Equal(LiteralKind.Bool, boolValue.Kind);
        Assert.False((bool)boolValue.LiteralValue!);
    }

    #endregion

    #region Null 字面量测试

    /// <summary>
    /// 测试 null 字面量
    /// </summary>
    [Fact]
    public void ParseNullLiteral_Null_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- null";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.Equal(LiteralKind.Null, Assert.IsType<ScalarLiteralExpression>(setStmt.Value).Kind);
    }

    #endregion

    #region 集合字面量测试

    /// <summary>
    /// 测试空列表 - []
    /// </summary>
    [Fact]
    public void ParseList_EmptyList_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- []";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<ArrayLiteralExpression>(setStmt.Value);
    }

    /// <summary>
    /// 测试简单列表 - [1, 2, 3]
    /// </summary>
    [Fact]
    public void ParseList_SimpleList_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- [1, 2, 3]";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<ArrayLiteralExpression>(setStmt.Value);
    }

    /// <summary>
    /// 测试嵌套列表 - [[1, 2], [3, 4]]
    /// </summary>
    [Fact]
    public void ParseList_NestedList_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- [[1, 2], [3, 4]]";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<ArrayLiteralExpression>(setStmt.Value);
    }

    /// <summary>
    /// 测试空列表 - {}
    /// </summary>
    [Fact]
    public void ParseDictionary_EmptyDictionary_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- {}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        // {} 现在解析为空列表而不是空字典
        Assert.IsType<ListLiteralExpression>(setStmt.Value);
    }

    /// <summary>
    /// 测试简单字典 - {"name": "Alice", "age": 30}
    /// </summary>
    [Fact]
    public void ParseDictionary_SimpleDictionary_ParsesSuccessfully()
    {
        // Arrange
        var code = @"a <- {""name"": ""Alice"", ""age"": 30}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<DictionaryLiteralExpression>(setStmt.Value);
    }

    /// <summary>
    /// 测试字典的复杂键 - {1: "one", 2: "two"}
    /// </summary>
    [Fact]
    public void ParseDictionary_ComplexKeys_ParsesSuccessfully()
    {
        // Arrange
        var code = @"a <- {1: ""one"", 2: ""two""}";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<DictionaryLiteralExpression>(setStmt.Value);
    }

    /// <summary>
    /// 测试范围表达式 - [1~10]
    /// </summary>
    [Fact]
    public void ParseArrayOrRange_RangeSyntax_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- [1~10]";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<RangeLiteralExpression>(setStmt.Value);
    }

    /// <summary>
    /// 测试范围表达式（负数）- [-10~10]
    /// </summary>
    [Fact]
    public void ParseArrayOrRange_NegativeRange_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- [-10~10]";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<RangeLiteralExpression>(setStmt.Value);
    }

    [Fact]
    public void ParseArrayOrRange_CharacterBoundsAndStep_PreservesExpressionsAndFlags()
    {
        const string code = "a <- ['Z'>~<'A':2]";
        var parser = new LangParser.LangParser(ParserTestHost.Tokenize(code), code);

        var assignment = Assert.IsType<SetStatement>(Assert.Single(parser.ParseProgram().OtherStatements));
        var range = Assert.IsType<RangeLiteralExpression>(assignment.Value);
        Assert.Equal('Z', Assert.IsType<char>(Assert.IsType<ScalarLiteralExpression>(range.Start).LiteralValue));
        Assert.Equal('A', Assert.IsType<char>(Assert.IsType<ScalarLiteralExpression>(range.End).LiteralValue));
        Assert.Equal(2, Assert.IsType<int>(Assert.IsType<ScalarLiteralExpression>(range.Step).LiteralValue));
        Assert.False(range.IncludeStart);
        Assert.False(range.IncludeEnd);
    }

    [Fact]
    public void ParseArrayOrRange_ColonWithoutStep_ThrowsSyntaxError()
    {
        const string code = "a <- [1~10:]";
        var parser = new LangParser.LangParser(ParserTestHost.Tokenize(code), code);

        Assert.ThrowsAny<SyntaxError>(() => parser.ParseProgram());
    }

    #endregion

    #region 实例化测试

    /// <summary>
    /// 测试简单的类实例化 - MyClass()
    /// </summary>
    [Fact]
    public void ParseInstantiate_SimpleClass_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- MyClass()";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<CallExpression>(setStmt.Value);
    }

    /// <summary>
    /// 测试带参数的类实例化 - MyClass(arg1, arg2)
    /// </summary>
    [Fact]
    public void ParseInstantiate_WithArguments_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- MyClass(10, 20)";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<CallExpression>(setStmt.Value);
    }

    #endregion

    #region 标识符测试

    /// <summary>
    /// 测试简单标识符 - x
    /// </summary>
    [Fact]
    public void ParseIdentifier_SimpleIdentifier_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- x";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<LangId>(setStmt.Value);
    }

    /// <summary>
    /// 测试下划线开头的标识符 - _test
    /// </summary>
    [Fact]
    public void ParseIdentifier_UnderscorePrefix_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- _test";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        var id = Assert.IsType<LangId>(setStmt.Value);
        Assert.Equal("_test", id.IdName);
    }

    /// <summary>
    /// 测试包含数字的标识符 - var123
    /// </summary>
    [Fact]
    public void ParseIdentifier_WithNumbers_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- var123";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        var id = Assert.IsType<LangId>(setStmt.Value);
        Assert.Equal("var123", id.IdName);
    }

    #endregion

    #region 元组测试

    [Fact]
    public void ParseTuple_NestedAssignmentPattern_PreservesStructure()
    {
        const string code = "(a, (b, c)) <- (1, (2, 3))";
        var parser = new LangParser.LangParser(ParserTestHost.Tokenize(code), code);
        var statement = Assert.IsType<SetStatement>(parser.ParseProgram()[0]);
        var pattern = Assert.IsType<TupleLiteralExpression>(statement.LeftExpression);
        Assert.IsType<LangId>(pattern.Elements[0]);
        var nested = Assert.IsType<TupleLiteralExpression>(pattern.Elements[1]);
        Assert.Equal(2, nested.Elements.Count);
    }

    /// <summary>
    /// 测试简单元组 - (1, 2)
    /// </summary>
    [Fact]
    public void ParseTuple_SimpleTuple_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- (1, 2)";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<TupleLiteralExpression>(setStmt.Value);
    }

    /// <summary>
    /// 测试三元组 - (1, 2, 3)
    /// </summary>
    [Fact]
    public void ParseTuple_ThreeElements_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- (1, 2, 3)";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<TupleLiteralExpression>(setStmt.Value);
    }

    /// <summary>
    /// 测试混合类型元组 - (1, "hello", true)
    /// </summary>
    [Fact]
    public void ParseTuple_MixedTypes_ParsesSuccessfully()
    {
        // Arrange
        var code = @"a <- (1, ""hello"", true)";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<TupleLiteralExpression>(setStmt.Value);
    }

    #endregion

    #region 括号表达式测试

    /// <summary>
    /// 测试括号表达式 - (1 + 2)
    /// </summary>
    [Fact]
    public void ParseParenthesizedExpression_SimpleExpression_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- (1 + 2)";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<Operation>(setStmt.Value);
    }

    /// <summary>
    /// 测试嵌套括号表达式 - ((1 + 2) * 3)
    /// </summary>
    [Fact]
    public void ParseParenthesizedExpression_NestedExpression_ParsesSuccessfully()
    {
        // Arrange
        var code = "a <- ((1 + 2) * 3)";
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);

        // Act
        var result = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(result, code);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(1, result.Count);
        var setStmt = Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<Operation>(setStmt.Value);
    }

    #endregion
}
