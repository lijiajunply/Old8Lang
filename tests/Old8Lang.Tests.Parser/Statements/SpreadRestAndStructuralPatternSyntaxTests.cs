using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Statements;

/// <summary>
/// 集合展开 ...items、剩余解构 [head, ..tail] 与结构模式在解析期的接受/拒绝契约。
/// </summary>
public class SpreadRestAndStructuralPatternSyntaxTests
{
    private static BlockStatement Parse(string code)
    {
        var tokens = LangTokenizer.Tokenize(code);
        return new LangParser.LangParser(tokens, code, "syntax.old8").ParseProgram();
    }

    private static SyntaxError ParseError(string code)
    {
        return Assert.Throws<SyntaxError>(() => Parse(code));
    }

    private static SetStatement FirstSet(BlockStatement program) =>
        Assert.IsType<SetStatement>(program.OtherStatements[0]);

    // ---------- 展开：解析期接受 ----------

    [Fact]
    public void Spread_InArrayLiteral_ParsesAsSpreadElement()
    {
        var program = Parse("a <- [1, ...xs, 2]");

        var value = Assert.IsType<ArrayLiteralExpression>(FirstSet(program).Value);
        Assert.Equal(3, value.Elements.Count);
        Assert.IsType<SpreadElementExpression>(value.Elements[1]);
    }

    [Fact]
    public void Spread_InListLiteral_ParsesAsSpreadElement()
    {
        var program = Parse("l <- {0, ...xs, 4}");

        var value = Assert.IsType<ListLiteralExpression>(FirstSet(program).Value);
        var spread = Assert.IsType<SpreadElementExpression>(value.Elements[1]);
        Assert.IsType<LangId>(spread.Expression);
    }

    [Fact]
    public void Spread_AsOnlyListLiteralElement_IsListNotDictionary()
    {
        var program = Parse("l <- {...xs}");

        var value = Assert.IsType<ListLiteralExpression>(FirstSet(program).Value);
        Assert.IsType<SpreadElementExpression>(Assert.Single(value.Elements));
    }

    [Fact]
    public void Spread_MultipleSources_ParseInOrder()
    {
        var program = Parse("a <- [0, ...[1, 2], ...[3, 4]]");

        var value = Assert.IsType<ArrayLiteralExpression>(FirstSet(program).Value);
        Assert.Equal(3, value.Elements.Count);
        Assert.IsType<SpreadElementExpression>(value.Elements[1]);
        Assert.IsType<SpreadElementExpression>(value.Elements[2]);
    }

    // ---------- 展开：解析期拒绝 ----------

    [Fact]
    public void Spread_InDictionaryLiteral_Parses()
    {
        var program = Parse("d <- {\"a\": 1, ...xs}");
        var statement = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        Assert.IsType<DictionaryLiteralExpression>(statement.Value);
    }

    [Fact]
    public void Spread_AsDictionaryKey_Throws()
    {
        Assert.Throws<SyntaxError>(() => Parse("d <- {...xs: 1}"));
    }

    [Fact]
    public void Spread_InListComprehension_Throws()
    {
        var error = ParseError("ys <- [...xs for x in xs]");
        Assert.Contains("列表推导式不支持展开语法", error.Message);
    }

    [Fact]
    public void Spread_OutsideCollectionLiteral_Throws()
    {
        var error = ParseError("y <- ...xs");
        Assert.Contains("Ellipsis", error.Message);
    }

    [Fact]
    public void Spread_InCallArguments_ParsesAsSpreadElement()
    {
        var program = Parse("f(...xs)");

        var statement = Assert.IsType<FuncRunStatement>(Assert.Single(program.OtherStatements));
        var call = Assert.IsType<CallExpression>(statement.Expression);
        var spread = Assert.IsType<SpreadElementExpression>(Assert.Single(call.Arguments));
        Assert.IsType<LangId>(spread.Expression);
    }

    [Fact]
    public void Spread_InDestructuringTarget_Throws()
    {
        var error = ParseError("[...rest] <- xs");
        Assert.Contains("简单标识符", error.Message);
    }

    // ---------- 剩余解构：解析期接受 ----------

    [Fact]
    public void RestDestructuring_ParsesPatternAndTail()
    {
        var program = Parse("[head, ..tail] <- values");

        var pattern = Assert.IsType<ArrayDestructuringPattern>(FirstSet(program).DestructuringPattern);
        var target = Assert.Single(pattern.Targets);
        Assert.Equal("head", target.Name);
        Assert.False(pattern.Rest.IsDiscard);
        Assert.Equal("tail", pattern.Rest.Name);
    }

    [Fact]
    public void RestDestructuring_DiscardTail_Parses()
    {
        var program = Parse("[head, .._] <- values");

        var pattern = Assert.IsType<ArrayDestructuringPattern>(FirstSet(program).DestructuringPattern);
        Assert.True(pattern.Rest.IsDiscard);
    }

    [Fact]
    public void RestDestructuring_PureTail_Parses()
    {
        var program = Parse("[..all] <- values");

        var pattern = Assert.IsType<ArrayDestructuringPattern>(FirstSet(program).DestructuringPattern);
        Assert.Empty(pattern.Targets);
        Assert.Equal("all", pattern.Rest.Name);
    }

    // ---------- 剩余解构：解析期拒绝 ----------

    [Fact]
    public void RestDestructuring_RestNotLast_Throws()
    {
        var error = ParseError("[a, ..rest, b] <- values");
        Assert.Contains("剩余捕获", error.Message);
        Assert.Contains("必须位于末尾", error.Message);
    }

    [Fact]
    public void RestDestructuring_RepeatedTarget_Throws()
    {
        var error = ParseError("[a, a, ..rest] <- values");
        Assert.Contains("重复绑定变量", error.Message);
    }

    [Fact]
    public void RestDestructuring_RepeatedRest_Throws()
    {
        var error = ParseError("[a, ..first, ..second] <- values");
        Assert.Contains("必须位于末尾", error.Message);
    }

    [Fact]
    public void RestDestructuring_MissingCommaBetweenTargets_Throws()
    {
        var error = ParseError("[a ..tail] <- values");
        Assert.Contains("期望 ',' 或 ']'", error.Message);
    }

    [Fact]
    public void RestDestructuring_MissingCommaBetweenTargets_NotSilentlyAccepted()
    {
        // 缺逗号的写法不得被当成 [a, ..tail] 静默接受
        Assert.Throws<SyntaxError>(() => Parse("[head ..tail] <- values"));
    }

    // ---------- 结构模式：解析期接受 ----------

    [Fact]
    public void StructuralMatch_ListObjectAndGuard_Parse()
    {
        const string code = """
            r <- switch value {
                case [head, ..tail] -> head
                case {name: n} if n != "" -> n
                default -> 0
            }
            """;

        var program = Parse(code);
        var match = Assert.IsType<MatchExpression>(FirstSet(program).Value);

        Assert.Equal(PatternType.List, match.Cases[0].Type);
        var listPattern = Assert.IsType<StructuralListPattern>(match.Cases[0].ListPattern);
        Assert.NotNull(listPattern.Rest);
        Assert.Equal("tail", listPattern.Rest!.Name);

        Assert.Equal(PatternType.Object, match.Cases[1].Type);
        var objectPattern = Assert.IsType<StructuralObjectPattern>(match.Cases[1].ObjectPattern);
        Assert.Single(objectPattern.Fields);
        Assert.NotNull(match.Cases[1].GuardCondition);
    }

    [Fact]
    public void StructuralMatch_RangePattern_StillParsesAsRange()
    {
        const string code = """
            r <- switch value {
                case [0~3] -> "low"
                default -> "other"
            }
            """;

        var program = Parse(code);
        var match = Assert.IsType<MatchExpression>(FirstSet(program).Value);
        Assert.Equal(PatternType.Range, match.Cases[0].Type);
    }

    // ---------- 结构模式：解析期拒绝 ----------

    [Fact]
    public void StructuralMatch_ListRestNotLast_Throws()
    {
        var error = ParseError("""
            r <- switch value {
                case [a, ..rest, b] -> a
                default -> 0
            }
            """);
        Assert.Contains("列表模式的剩余捕获", error.Message);
    }

    [Fact]
    public void StructuralMatch_RepeatedListRest_Throws()
    {
        var error = ParseError("""
            r <- switch value {
                case [a, ..first, ..second] -> a
                default -> 0
            }
            """);
        Assert.Contains("必须位于末尾", error.Message);
    }

    [Fact]
    public void StructuralMatch_DuplicateListBinding_Throws()
    {
        var error = ParseError("""
            r <- switch value {
                case [a, a] -> a
                default -> 0
            }
            """);
        Assert.Contains("结构模式中重复绑定变量", error.Message);
    }

    [Fact]
    public void StructuralMatch_DuplicateObjectBinding_Throws()
    {
        var error = ParseError("""
            r <- switch value {
                case {x: a, y: a} -> a
                default -> 0
            }
            """);
        Assert.Contains("结构模式中重复绑定变量", error.Message);
    }

    [Fact]
    public void StructuralMatch_NestedListRestNotLast_ReportsPatternError()
    {
        // 嵌套模式内部的非法剩余捕获必须给出模式错误，不得被“回退成表达式”吞掉
        var error = ParseError("""
            r <- switch value {
                case {a: [..x, y]} -> 1
                default -> 0
            }
            """);
        Assert.Contains("列表模式的剩余捕获", error.Message);
        Assert.Contains("必须位于末尾", error.Message);
    }

    [Fact]
    public void StructuralMatch_LiteralKeyBrace_StillParsesAsValuePattern()
    {
        // 字面量键的花括号是字典值匹配，不是对象模式
        var program = Parse("""
            r <- switch value {
                case {"a": 1} -> 1
                default -> 0
            }
            """);
        var match = Assert.IsType<MatchExpression>(FirstSet(program).Value);
        Assert.Equal(PatternType.Value, match.Cases[0].Type);
        Assert.Null(match.Cases[0].ObjectPattern);
    }
}
