using Old8Lang.AST.Expression;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Syntax;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using DiagnosticSeverity = Old8Lang.LanguageServer.Models.DiagnosticSeverity;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.Tests.LanguageServer.Services;

/// <summary>
/// LSP 对空值合并 `??` 与安全成员访问 `?.` 的支持：
/// 赋值目标诊断、del 专用诊断、成员链导航、类型推断与语义高亮。
/// </summary>
public class NullishSafeAccessLanguageSupportTests
{
    private const string Uri = "file:///nullish-safe-access.old8";

    [Fact]
    public void SafeAccessAssignment_IsReportedAsError()
    {
        const string code = """
            class Box {
                public val: int <- 1
            }

            b <- Box()
            b?.val <- 2
            """;

        var diagnostics = AnalyzeCode(code);
        Assert.Contains(diagnostics,
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                          diagnostic.Message.Contains("不能作为赋值目标"));
    }

    [Fact]
    public void NestedSafeAccessAssignment_IsReportedAsError()
    {
        const string code = """
            class Inner {
                public val: int <- 1
            }

            class Outer {
                public inner: Inner <- Inner()
            }

            o <- Outer()
            o.inner?.val <- 2
            """;

        var diagnostics = AnalyzeCode(code);
        Assert.Contains(diagnostics,
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                          diagnostic.Message.Contains("不能作为赋值目标"));
    }

    [Fact]
    public void DelSafeAccess_ReportsDedicatedDiagnostic()
    {
        const string code = """
            class Box {
                public val: int <- 1
            }

            b <- Box()
            del b?.val
            """;

        var diagnostics = AnalyzeCode(code);
        Assert.Contains(diagnostics,
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                          diagnostic.Message.Contains("del 不支持安全成员访问"));
    }

    [Fact]
    public async Task SafeAccessMember_ResolvesMethodSymbol()
    {
        const string code =
            "class User {\n" +
            "    public func greet(name: string) -> string {\n" +
            "        return name\n" +
            "    }\n" +
            "}\n" +
            "u <- User()\n" +
            "r <- u?.greet(\"x\")\n";

        var manager = new DocumentManager();
        var document = manager.UpdateDocument(Uri, code);

        // 行 6（0-based）`r <- u?.greet("x")` 中 greet 位于第 9 列附近
        var symbol = SymbolFinder.FindSymbolAtPosition(document, 6, 9);

        Assert.NotNull(symbol);
        Assert.Equal("greet", symbol.Name);
        Assert.Equal(SymbolKind.Method, symbol.Kind);
    }

    [Fact]
    public async Task SafeAccessMember_IsCompletedAfterQuestionDot()
    {
        const string code =
            "class User {\n" +
            "    public func greet(name: string) -> string {\n" +
            "        return name\n" +
            "    }\n" +
            "    public age: int <- 1\n" +
            "}\n" +
            "u <- User()\n" +
            "r <- u?.greet(\"x\")\n";

        var manager = new DocumentManager();
        manager.UpdateDocument(Uri, code);
        var completion = new CompletionHandler(manager);

        // 光标落在 `u?.greet` 的 greet 上，应从 User 类型补全成员
        var result = await completion.Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(Uri) },
            Position = new Position(7, 9)
        }, CancellationToken.None);

        var labels = result.Items.Select(item => item.Label).ToList();
        Assert.Contains("greet", labels);
        Assert.Contains("age", labels);
    }

    [Fact]
    public void NullishCoalescing_InfersType()
    {
        var intLiteral = new ScalarLiteralExpression(new LiteralSyntax(LiteralKind.Int, 1, default));
        var nullLiteral = new ScalarLiteralExpression(LiteralSyntax.Null(default));
        var stringLiteral = new ScalarLiteralExpression(new LiteralSyntax(LiteralKind.String, "a", default));

        var nullCoalesceWithNull = new Operation(
            nullLiteral, LangTokenType.NullishCoalescing, intLiteral);
        var nullCoalesceWithInt = new Operation(
            intLiteral, LangTokenType.NullishCoalescing, new ScalarLiteralExpression(new LiteralSyntax(LiteralKind.Int, 2, default)));
        var nullCoalesceMismatch = new Operation(
            stringLiteral, LangTokenType.NullishCoalescing, intLiteral);

        Assert.Equal("int", TypeResolver.InferExpressionType(nullCoalesceWithNull, null, null));
        Assert.Equal("int", TypeResolver.InferExpressionType(nullCoalesceWithInt, null, null));
        Assert.Null(TypeResolver.InferExpressionType(nullCoalesceMismatch, null, null));
    }

    private static List<DiagnosticInfo> AnalyzeCode(string code)
    {
        var manager = new DocumentManager();
        return manager.UpdateDocument(Uri, code).Diagnostics;
    }
}
