using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Xunit.Abstractions;

namespace Old8Lang.Tests.LanguageServer.Handlers.Editing;

/// <summary>
/// 测试 DocumentFormattingHandler - 文档格式化功能
/// </summary>
public class DocumentFormattingHandlerTests(ITestOutputHelper testOutputHelper)
{
    [Fact]
    public async Task TestFullDocumentFormatting()
    {
        // Arrange
        var code = @"
func test() -> void {
a <- 10
b <- 20
}
";
        var documentManager = new DocumentManager();
        var formattingService = new FormattingService();
        var uri = "file:///test.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new DocumentFormattingHandler(documentManager, formattingService);
        var request = new DocumentFormattingParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Options = new FormattingOptions
            {
                TabSize = 4,
                InsertSpaces = true
            }
        };

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
        var edits = result.ToList();

        testOutputHelper.WriteLine($"Found {edits.Count} formatting edits");

        foreach (var edit in edits)
        {
            testOutputHelper.WriteLine($"Edit at {edit.Range}:'{edit.NewText}'");
        }

        Assert.Equal(2, edits.Count);
        Assert.All(edits, edit =>
        {
            Assert.Equal(edit.Range.Start.Line, edit.Range.End.Line);
            Assert.Equal(0, edit.Range.Start.Character);
            Assert.Equal(0, edit.Range.End.Character);
            Assert.Equal("    ", edit.NewText);
        });
        Assert.Equal([2, 3], [.. edits.Select(edit => (int)edit.Range.Start.Line)]);
        Assert.All(edits, edit => Assert.True(edit.Range.End.Line <= code.Split('\n').Length - 1));
    }

    [Fact]
    public async Task TestRangeFormatting()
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
        var formattingService = new FormattingService();
        var uri = "file:///test.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new DocumentFormattingHandler(documentManager, formattingService);
        var request = new DocumentRangeFormattingParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                new Position(2, 0),
                new Position(3, 10)
            ),
            Options = new FormattingOptions
            {
                TabSize = 4,
                InsertSpaces = true
            }
        };

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
        var edits = result.ToList();

        testOutputHelper.WriteLine($"Found {edits.Count} range formatting edits");

        foreach (var edit in edits)
        {
            testOutputHelper.WriteLine($"Edit at {edit.Range}:'{edit.NewText}'");
        }

        Assert.Equal(2, edits.Count);
        Assert.Equal([2, 3], [.. edits.Select(edit => (int)edit.Range.Start.Line)]);
        Assert.All(edits, edit => Assert.Equal("    ", edit.NewText));
    }

    [Fact]
    public async Task TestFormatting_WithTabs()
    {
        // Arrange
        var code = @"
func test() -> void {
a <- 10
}
";
        var documentManager = new DocumentManager();
        var formattingService = new FormattingService();
        var uri = "file:///test.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new DocumentFormattingHandler(documentManager, formattingService);
        var request = new DocumentFormattingParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Options = new FormattingOptions
            {
                TabSize = 1,
                InsertSpaces = false // 使用制表符
            }
        };

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
        var edits = result.ToList();

        testOutputHelper.WriteLine($"Found {edits.Count} edits with tabs");
        var edit = Assert.Single(edits);
        Assert.Equal("\t", edit.NewText);
    }

    [Fact]
    public async Task TestFormatting_EmptyDocument()
    {
        // Arrange
        var code = "";
        var documentManager = new DocumentManager();
        var formattingService = new FormattingService();
        var uri = "file:///test.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new DocumentFormattingHandler(documentManager, formattingService);
        var request = new DocumentFormattingParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Options = new FormattingOptions
            {
                TabSize = 4,
                InsertSpaces = true
            }
        };

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert - 空文档返回空编辑列表
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
        Assert.Empty(result.ToList());
    }

    [Fact]
    public async Task TestFormatting_NestedBlocks()
    {
        // Arrange
        var code = @"
class Test {
public func method() -> void {
if true {
a <- 10
}
}
}
";
        var documentManager = new DocumentManager();
        var formattingService = new FormattingService();
        var uri = "file:///test.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new DocumentFormattingHandler(documentManager, formattingService);
        var request = new DocumentFormattingParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Options = new FormattingOptions
            {
                TabSize = 4,
                InsertSpaces = true
            }
        };

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
        var edits = result.ToList();

        testOutputHelper.WriteLine($"Found {edits.Count} edits for nested blocks");

        foreach (var edit in edits)
        {
            testOutputHelper.WriteLine($"Edit: {edit.NewText.Replace("\n", "\\n")}");
        }

        var byLine = edits.ToDictionary(edit => (int)edit.Range.Start.Line, edit => edit.NewText);
        Assert.Equal(4, byLine[2].Length);
        Assert.Equal(8, byLine[3].Length);
        Assert.Equal(12, byLine[4].Length);
        Assert.Equal(8, byLine[5].Length);
        Assert.Equal(4, byLine[6].Length);
        Assert.False(byLine.ContainsKey(7));
        Assert.All(edits, edit => Assert.True(edit.Range.End.Line <= 7));
    }

    [Fact]
    public async Task TestRegistrationOptions_FullDocument()
    {
        // Arrange
        var documentManager = new DocumentManager();
        var formattingService = new FormattingService();
        var handler = new DocumentFormattingHandler(documentManager, formattingService);

        // Act
        var options = handler.GetRegistrationOptions(
            new DocumentFormattingCapability(),
            new ClientCapabilities()
        );

        // Assert
        Assert.NotNull(options); Assert.IsAssignableFrom<object>(options);
        Assert.NotNull(options.DocumentSelector); Assert.IsAssignableFrom<object>(options.DocumentSelector);

        testOutputHelper.WriteLine($"Full document formatting options: {options.DocumentSelector}");
    }

    [Fact]
    public async Task TestRegistrationOptions_Range()
    {
        // Arrange
        var documentManager = new DocumentManager();
        var formattingService = new FormattingService();
        var handler = new DocumentFormattingHandler(documentManager, formattingService);

        // Act
        var options = handler.GetRegistrationOptions(
            new DocumentRangeFormattingCapability(),
            new ClientCapabilities()
        );

        // Assert
        Assert.NotNull(options); Assert.IsAssignableFrom<object>(options);
        Assert.NotNull(options.DocumentSelector); Assert.IsAssignableFrom<object>(options.DocumentSelector);

        testOutputHelper.WriteLine($"Range formatting options: {options.DocumentSelector}");
    }

    [Fact]
    public async Task TestFormatting_PreservesContent()
    {
        // Arrange
        var code = @"
func add(a:int, b:int) -> int {
return a + b
}
";
        var documentManager = new DocumentManager();
        var formattingService = new FormattingService();
        var uri = "file:///test.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new DocumentFormattingHandler(documentManager, formattingService);
        var request = new DocumentFormattingParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Options = new FormattingOptions
            {
                TabSize = 4,
                InsertSpaces = true
            }
        };

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
        var edits = result.ToList();

        testOutputHelper.WriteLine($"Found {edits.Count} edits");

        Assert.Single(edits);
        Assert.All(edits, edit => Assert.True(string.IsNullOrWhiteSpace(edit.NewText)
            ? true
            : edit.NewText.All(c => c is ' ' or '\t')));
        Assert.Equal("    ", edits[0].NewText);
        Assert.Equal(new Position(2, 0), edits[0].Range.Start);
        Assert.Equal(new Position(2, 0), edits[0].Range.End);
    }
}
