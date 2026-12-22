using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Xunit.Abstractions;

namespace Old8Lang.Tests.LanguageServer.Handlers.Visualization;

/// <summary>
/// 测试 SemanticTokensHandler - 语义高亮功能
/// </summary>
public class SemanticTokensHandlerTests(ITestOutputHelper testOutputHelper)
{
    [Fact]
    public async Task TestSemanticTokens_Keywords()
    {
        // Arrange
        var code = @"
func test() -> void {
    if true {
        a <- 10
    }
}
";
        var documentManager = new DocumentManager();
        var uri = "file:///test.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new SemanticTokensHandler(documentManager);
        var request = new SemanticTokensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        };

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert
        Assert.NotNull(result);
        Assert.False(result.Data.IsDefault);
        Assert.NotEmpty(result.Data);

        testOutputHelper.WriteLine($"Semantic tokens count: {result.Data.Length}");
        testOutputHelper.WriteLine("Semantic tokens generated successfully");
    }

    [Fact]
    public async Task TestSemanticTokens_FunctionAndVariable()
    {
        // Arrange
        var code = @"
func calculate(x:int) -> int {
    result <- x * 2
    return result
}
";
        var documentManager = new DocumentManager();
        var uri = "file:///test.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new SemanticTokensHandler(documentManager);
        var request = new SemanticTokensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        };

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert
        Assert.NotNull(result);
        Assert.False(result.Data.IsDefault);
        Assert.NotEmpty(result.Data);

        testOutputHelper.WriteLine($"Generated {result.Data.Length} semantic tokens for function and variables");
    }

    [Fact]
    public async Task TestSemanticTokens_Class()
    {
        // Arrange
        var code = @"
class Person {
    public name:string
    public func getName() -> string {
        return this.name
    }
}
";
        var documentManager = new DocumentManager();
        var uri = "file:///test.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new SemanticTokensHandler(documentManager);
        var request = new SemanticTokensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        };

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert
        Assert.NotNull(result);
        Assert.False(result.Data.IsDefault);
        Assert.NotEmpty(result.Data);

        testOutputHelper.WriteLine($"Generated {result.Data.Length} semantic tokens for class");
    }

    [Fact]
    public async Task TestSemanticTokens_EmptyDocument()
    {
        // Arrange
        var code = "";
        var documentManager = new DocumentManager();
        var uri = "file:///test.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new SemanticTokensHandler(documentManager);
        var request = new SemanticTokensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        };

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert
        Assert.NotNull(result);
        Assert.True(result.Data.IsDefault || result.Data.Length == 0);
    }

    [Fact]
    public async Task TestSemanticTokensRange()
    {
        // Arrange
        var code = @"
func test() -> void {
    a <- 10
    b <- 20
    c <- 30
}
";
        var documentManager = new DocumentManager();
        var uri = "file:///test.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new SemanticTokensHandler(documentManager);
        var request = new SemanticTokensRangeParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                new Position(2, 0),
                new Position(3, 10)
            )
        };

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert
        Assert.NotNull(result);
        Assert.NotEmpty(result.Data);

        testOutputHelper.WriteLine("Semantic tokens range query completed");
    }

    [Fact]
    public async Task TestSemanticTokens_NullishCoalescingAndSafeAccess_AreOperators()
    {
        // Arrange - `??` 与 `?.` 都应高亮为 Operator
        const string code =
            "none <- null\n" +
            "value <- none ?? 1\n" +
            "class User {\n" +
            "    public func greet() -> int {\n" +
            "        return 1\n" +
            "    }\n" +
            "}\n" +
            "u <- User()\n" +
            "r <- u?.greet()\n";

        var documentManager = new DocumentManager();
        var uri = "file:///nullish-operators.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new SemanticTokensHandler(documentManager);
        var request = new SemanticTokensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        };

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert - Legend 中 Operator 的索引为 22
        Assert.NotNull(result);
        Assert.False(result.Data.IsDefault);
        var tokens = Decode(result.Data);
        Assert.Contains(tokens, token => token is { Line: 1, Start: 14, Length: 2, TokenType: 22 });
        Assert.Contains(tokens, token => token is { Line: 8, Start: 6, Length: 2, TokenType: 22 });
    }

    [Fact]
    public async Task TestSemanticTokens_RestAndSpreadOperators()
    {
        var code =
            "values <- [1, 2, 3];\n" +
            "[head, ..tail] <- values;\n" +
            "merged <- [0, ...tail];\n";

        var documentManager = new DocumentManager();
        var uri = "file:///rest-spread-operators.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new SemanticTokensHandler(documentManager);
        var request = new SemanticTokensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        };

        var result = await handler.Handle(request, CancellationToken.None);

        // Assert - Operator 索引为 22，分别定位 `..` 与 `...`
        Assert.NotNull(result);
        var tokens = Decode(result.Data);
        Assert.Contains(tokens, token => token is { Line: 1, Start: 7, Length: 2, TokenType: 22 });
        Assert.Contains(tokens, token => token is { Line: 2, Start: 14, Length: 3, TokenType: 22 });
    }

    private static List<(int Line, int Start, int Length, int TokenType)> Decode(IEnumerable<int> data)
    {
        var values = data.ToArray();
        var tokens = new List<(int, int, int, int)>();
        var line = 0;
        var start = 0;
        for (var i = 0; i + 4 < values.Length; i += 5)
        {
            line += values[i];
            start = values[i] == 0 ? start + values[i + 1] : values[i + 1];
            tokens.Add((line, start, values[i + 2], values[i + 3]));
        }

        return tokens;
    }

    [Fact]
    public async Task TestLegendConfiguration()
    {
        // Arrange
        var documentManager = new DocumentManager();
        var uri = "file:///legend.old8";
        documentManager.UpdateDocument(uri, "if true {\n    x <- 1\n}\n");
        var handler = new SemanticTokensHandler(documentManager);

        // Act
        var result = await handler.Handle(new SemanticTokensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        }, CancellationToken.None);

        // Assert - keyword 在 legend 中索引为 16
        Assert.NotNull(result);
        var tokens = Decode(result.Data);
        Assert.Contains(tokens, token => token.TokenType == 16);
    }
}
