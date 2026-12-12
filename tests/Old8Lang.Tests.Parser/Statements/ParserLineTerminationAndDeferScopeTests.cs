using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Statement;

/// <summary>
/// 行终止与作用域相关的解析契约：
/// 1. 换行开头的 '[' 是新语句（数组字面量/数组解构），不是上一行的索引访问；
/// 2. '|>' 的右侧目标必须与它同行；
/// 3. defer 只能出现在函数/方法/lambda 的函数体内。
/// </summary>
[Collection("Sequential")]
public class ParserLineTerminationAndDeferScopeTests
{
    #region 换行开头的 '['

    [Fact]
    public void NewLineBracketAfterCall_StartsNewDestructuringStatement()
    {
        var code = """
            arr <- [1, 2, 3]
            x <- 5
            PrintLine(x.ToStr())
            [head, ..tail] <- [4, 5, 6]
            PrintLine(head.ToStr())
            """;

        var result = ParserTestHost.Parse(code);

        Assert.Equal(5, result.Count);
        Assert.IsType<SetStatement>(result[0]);
        Assert.IsType<SetStatement>(result[1]);
        Assert.IsType<FuncRunStatement>(result[2]);
        var destructuring = Assert.IsType<SetStatement>(result[3]);
        Assert.NotNull(destructuring.DestructuringPattern);
        Assert.IsType<FuncRunStatement>(result[4]);
    }

    [Fact]
    public void NewLineBracketAfterIdentifier_EndsPreviousExpression()
    {
        var code = """
            arr <- [1, 2, 3]
            y <- arr
            [head] <- [9]
            """;

        var result = ParserTestHost.Parse(code);

        Assert.Equal(3, result.Count);
        // 第二行必须解析成 `y <- arr`（右值是标识符），而不是 `y <- arr[head]`
        var assignment = Assert.IsType<SetStatement>(result[1]);
        Assert.IsType<LangId>(assignment.Value);
        var destructuring = Assert.IsType<SetStatement>(result[2]);
        Assert.Null(destructuring.Id);
        var pattern = Assert.IsType<Operation>(destructuring.LeftExpression);
        Assert.Equal(LangTokenType.LeftBracket, pattern.Opera);
    }

    [Fact]
    public void SameLineBracket_StillParsesAsIndexing()
    {
        var code = """
            arr <- [1, 2, 3]
            y <- arr[0]
            """;

        var result = ParserTestHost.Parse(code);

        Assert.Equal(2, result.Count);
        var assignment = Assert.IsType<SetStatement>(result[1]);
        Assert.IsType<IndexExpression>(assignment.Value);
    }

    #endregion

    #region 换行开头的 '('

    [Fact]
    public void NewLineParenAfterStatement_StartsNestedTupleDestructuring()
    {
        // 顶层在前置语句之后的 (x, (y, z)) <- ... 必须按解构目标解析，
        // 不能被当成上一行表达式的调用实参。
        var code = """
            a <- 1
            (x, (y, z)) <- (1, (2, 3))
            PrintLine(x.ToStr())
            """;

        var result = ParserTestHost.Parse(code);

        Assert.Equal(3, result.Count);
        var destructuring = Assert.IsType<SetStatement>(result[1]);
        var target = Assert.IsType<TupleLiteralExpression>(destructuring.LeftExpression);
        Assert.Equal(2, target.Elements.Count);
        Assert.IsType<LangId>(target.Elements[0]);
        Assert.IsType<TupleLiteralExpression>(target.Elements[1]);
        Assert.IsType<TupleLiteralExpression>(destructuring.Value);
    }

    [Fact]
    public void NewLineParenAfterStatement_StartsDeepNestedTupleDestructuring()
    {
        var code = """
            a <- 1
            (p, (q, (r, s))) <- (1, (2, (3, 4)))
            """;

        var result = ParserTestHost.Parse(code);

        Assert.Equal(2, result.Count);
        var destructuring = Assert.IsType<SetStatement>(result[1]);
        var target = Assert.IsType<TupleLiteralExpression>(destructuring.LeftExpression);
        Assert.Equal(2, target.Elements.Count);
        var second = Assert.IsType<TupleLiteralExpression>(target.Elements[1]);
        Assert.Equal(2, second.Elements.Count);
        Assert.IsType<TupleLiteralExpression>(second.Elements[1]);
    }

    #endregion

    #region 悬空管道

    [Fact]
    public void DanglingPipeline_TargetOnNextLine_ThrowsSyntaxError()
    {
        var code = "r <- 5 |>\nPrintLine(\"x\")";

        var error = Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Contains("同一行", error.Message);
    }

    [Fact]
    public void Pipeline_TargetOnSameLine_StillParses()
    {
        var code = """
            func twice(x:int) -> int {
                return x * 2
            }
            r <- 5 |> twice
            """;

        var result = ParserTestHost.Parse(code);
        Assert.Equal(2, result.Total);
    }

    #endregion

    #region defer 的函数级作用域

    [Fact]
    public void TopLevelDefer_ThrowsSyntaxError()
    {
        var code = "defer PrintLine(\"d\")\nPrintLine(\"body\")";

        var error = Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Contains("defer", error.Message);
    }

    [Fact]
    public void DeferInsidePlainBlockAtTopLevel_ThrowsSyntaxError()
    {
        var code = """
            {
                defer PrintLine("d")
            }
            """;

        var error = Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Contains("defer", error.Message);
    }

    [Fact]
    public void DeferInsideFunctionMethodAndLambda_ParsesSuccessfully()
    {
        var code = """
            func f() {
                defer PrintLine("f")
            }

            class C {
                func run() {
                    defer PrintLine("m")
                }
            }

            g <- () -> {
                defer PrintLine("l")
            }
            """;

        var result = ParserTestHost.Parse(code);

        Assert.Equal(3, result.Total);
        var func = Assert.IsType<FuncInit>(result.ImportStatements[0]);
        Assert.IsType<DeferStatement>(func.Syntax.Body[0]);
        var lambdaAssignment = Assert.IsType<SetStatement>(result.OtherStatements.Single());
        Assert.IsType<LambdaExpression>(lambdaAssignment.Value);
    }

    #endregion
}
