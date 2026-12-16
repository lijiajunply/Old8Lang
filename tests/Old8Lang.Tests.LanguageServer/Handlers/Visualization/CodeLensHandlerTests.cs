using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Handlers.Visualization;

/// <summary>
/// CodeLens 处理器测试
/// </summary>
public class CodeLensHandlerTests
{
    private const string Source = """
                                 func greet() -> void {
                                     PrintLine("hi")
                                 }

                                 greet()
                                 greet()

                                 class Greeter {
                                     public func hello() -> void {
                                         PrintLine("hello")
                                     }
                                 }

                                 g <- Greeter()
                                 g.hello()
                                 """;

    private static (CodeLensHandler Handler, string Uri) CreateHandler()
    {
        const string uri = "file:///codelens.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, Source);
        return (new CodeLensHandler(documentManager), uri);
    }

    [Fact]
    public async Task Handle_ProducesLensForFunctionAndClassAndMethod()
    {
        var (handler, uri) = CreateHandler();

        var result = await handler.Handle(new CodeLensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        }, CancellationToken.None);

        Assert.NotNull(result);
        var lenses = result!.ToList();

        Assert.Equal(3, lenses.Count);
        Assert.Single(lenses, lens => lens.Command!.Title == "2 处引用");
        Assert.Equal(2, lenses.Count(lens => lens.Command!.Title == "1 处引用"));
    }

    [Fact]
    public async Task Handle_CommandUsesShowReferencesWithLocations()
    {
        var (handler, uri) = CreateHandler();

        var result = await handler.Handle(new CodeLensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        }, CancellationToken.None);

        var lens = Assert.Single(result!, candidate => candidate.Command?.Title == "2 处引用");
        var arguments = lens.Command!.Arguments;

        Assert.NotNull(arguments);
        Assert.Equal(CodeLensHandler.ShowReferencesCommand, lens.Command!.Name);
        Assert.Equal(uri, arguments![0].ToString());

        var position = (Newtonsoft.Json.Linq.JObject)arguments[1]!;
        Assert.Equal(0, (int)position["line"]!);

        var locations = (Newtonsoft.Json.Linq.JArray)arguments[2]!;
        Assert.Equal(2, locations.Count);
        Assert.All(locations, location => Assert.Equal(uri, location["uri"]!.ToString()));
        Assert.DoesNotContain(locations, location => (int)location["range"]!["start"]!["line"]! == 0);

        var metadata = (Newtonsoft.Json.Linq.JObject)arguments[3]!;
        Assert.Equal(2, (int)metadata["total"]!);
        Assert.False((bool)metadata["truncated"]!);
        Assert.False((bool)metadata["indexIncomplete"]!);
    }

    [Fact]
    public async Task Handle_LensRangeStartsAtDeclaration()
    {
        var (handler, uri) = CreateHandler();

        var result = await handler.Handle(new CodeLensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        }, CancellationToken.None);

        // 三个声明：greet 函数、Greeter 类、hello 方法
        Assert.Equal(3, result!.Count());
        Assert.All(result!, lens => Assert.True(lens.Range.Start.Line >= 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(199)]
    [InlineData(200)]
    [InlineData(205)]
    public async Task Handle_ReferenceBoundaries_CountTitlePositionsAndDeclarationToggleStayConsistent(int callCount)
    {
        const string uri = "file:///boundary.old8";
        var source = "func target() -> int {\n    return 1\n}\n" +
                     string.Concat(Enumerable.Repeat("target()\n", callCount));
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, source);
        var handler = new CodeLensHandler(documentManager);
        var referencesHandler = new ReferencesHandler(documentManager);

        var lenses = (await handler.Handle(new CodeLensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        }, CancellationToken.None))!.ToList();

        var lens = Assert.Single(lenses);
        Assert.Equal($"{callCount} 处引用", lens.Command!.Title);

        var arguments = lens.Command.Arguments!;
        var locations = (Newtonsoft.Json.Linq.JArray)arguments[2]!;
        Assert.Equal(Math.Min(callCount, 200), locations.Count);
        var keys = locations
            .Select(location => $"{location["uri"]}|{location["range"]!["start"]!["line"]}:{location["range"]!["start"]!["character"]}")
            .ToList();
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(locations, location => (int)location["range"]!["start"]!["line"]! == 0);

        var metadata = (Newtonsoft.Json.Linq.JObject)arguments[3]!;
        Assert.Equal(callCount, (int)metadata["total"]!);
        Assert.Equal(callCount > 200, (bool)metadata["truncated"]!);
        Assert.False((bool)metadata["indexIncomplete"]!);
        if (callCount > 0)
        {
            var lastExpectedLine = callCount > 200 ? 202 : callCount + 2;
            Assert.Equal(lastExpectedLine, (int)locations[locations.Count - 1]!["range"]!["start"]!["line"]!);
        }

        ReferenceParams Request(bool includeDeclaration) => new()
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 6),
            Context = new ReferenceContext { IncludeDeclaration = includeDeclaration }
        };

        var withDeclaration = (await referencesHandler.Handle(Request(true), CancellationToken.None))!.ToList();
        var withoutDeclaration = (await referencesHandler.Handle(Request(false), CancellationToken.None))!.ToList();
        Assert.Equal(callCount + 1, withDeclaration.Count);
        Assert.Equal(callCount, withoutDeclaration.Count);
        Assert.Contains(withDeclaration, location => location.Range.Start.Line == 0);
        Assert.DoesNotContain(withoutDeclaration, location => location.Range.Start.Line == 0);
        if (callCount > 0)
        {
            Assert.Equal(callCount + 2, withoutDeclaration[^1].Range.Start.Line);
        }
        var fullKeys = withoutDeclaration
            .Select(location => $"{location.Uri}|{location.Range.Start.Line}:{location.Range.Start.Character}")
            .Take(200)
            .ToList();
        Assert.Equal(fullKeys, keys);
    }

    [Fact]
    public async Task Handle_UnknownDocument_ReturnsEmptyContainer()
    {
        var handler = new CodeLensHandler(new DocumentManager());

        var result = await handler.Handle(new CodeLensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri("file:///missing.old8") }
        }, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Empty(result!);
    }
}
