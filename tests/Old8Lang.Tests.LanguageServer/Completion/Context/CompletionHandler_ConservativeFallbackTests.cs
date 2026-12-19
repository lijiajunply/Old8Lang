using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

public class CompletionHandler_ConservativeFallbackTests
{
    private const string Uri = "file:///conservative-completion.old8";

    private static async Task<(DocumentParseResult Document, CompletionList Result, Position Position)> CompleteAsync(string marked)
    {
        var marker = marked.IndexOf('|');
        var before = marked[..marker];
        var text = marked.Remove(marker, 1);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(Uri, text);
        var position = new Position(
            before.Count(c => c == '\n'),
            before.Length - before.LastIndexOf('\n') - 1);
        var result = await new CompletionHandler(manager).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(Uri) },
            Position = position
        }, CancellationToken.None);
        return (document, result, position);
    }

    [Fact]
    public async Task BrokenDocumentOnlyReturnsCurrentParametersAndLocalsFromActiveBlock()
    {
        var (document, result, position) = await CompleteAsync("""
            <-
            func greet(userName:string) -> void {
                userAge <- 2
                if (true) {
                    siblingOnly <- 3
                }
                result <- |
                afterCursor <- 4
            }
            """);

        Assert.Null(document.Ast);
        Assert.True(
            document.Diagnostics.Any(diagnostic =>
                diagnostic.Severity == Old8Lang.LanguageServer.Models.DiagnosticSeverity.Error &&
                diagnostic.Line > 0 &&
                diagnostic.Line - 1 < position.Line),
            string.Join(" | ", document.Diagnostics.Select(d => $"{d.Severity}:{d.Line}:{d.Column}:{d.Message}")) +
            $" at {position.Line}:{position.Character}");
        Assert.Contains(result.Items, item => item.Label == "userName");
        Assert.Contains(result.Items, item => item.Label == "userAge");
        Assert.DoesNotContain(result.Items, item => item.Label == "siblingOnly");
        Assert.DoesNotContain(result.Items, item => item.Label == "afterCursor");
        Assert.DoesNotContain(result.Items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(result.Items, item => item.Label == "if");
        Assert.All(result.Items, item =>
            Assert.True(item.AdditionalTextEdits is null || !item.AdditionalTextEdits.Any()));
    }

    [Fact]
    public async Task ConservativeFallbackIncludesEnclosingBlocksButExcludesOtherFunctions()
    {
        var (document, result, _) = await CompleteAsync("""
            <-
            func first(firstParam:string) -> void {
                firstLocal <- 1
            }
            func second(secondParam:string) -> void {
                outer <- 1
                if (true) {
                    inner <- 2
                    result <- |
                }
            }
            """);

        Assert.Null(document.Ast);
        Assert.Contains(result.Items, item => item.Label == "secondParam");
        Assert.Contains(result.Items, item => item.Label == "outer");
        Assert.Contains(result.Items, item => item.Label == "inner");
        Assert.DoesNotContain(result.Items, item => item.Label == "firstParam");
        Assert.DoesNotContain(result.Items, item => item.Label == "firstLocal");
    }

    [Fact]
    public async Task ConservativeFallbackIncludesTypedLocalsAndLoopScopedVariablesOnlyInsideLoop()
    {
        var (_, insideLoop, _) = await CompleteAsync("""
            <-
            func greet(userName:string) -> void {
                userAge: int <- 2
                for index <- 0, index < 3, index <- index + 1 {
                    loopLocal <- index
                    result <- |
                }
            }
            """);

        Assert.Contains(insideLoop.Items, item => item.Label == "userAge");
        Assert.Contains(insideLoop.Items, item => item.Label == "index");
        Assert.Contains(insideLoop.Items, item => item.Label == "loopLocal");
        Assert.DoesNotContain(insideLoop.Items, item => item.Label == "int");

        var (_, afterLoop, _) = await CompleteAsync("""
            <-
            func greet(userName:string) -> void {
                userAge: int <- 2
                for index <- 0, index < 3, index <- index + 1 {
                    loopLocal <- index
                }
                result <- |
            }
            """);

        Assert.Contains(afterLoop.Items, item => item.Label == "userAge");
        Assert.DoesNotContain(afterLoop.Items, item => item.Label == "index");
        Assert.DoesNotContain(afterLoop.Items, item => item.Label == "loopLocal");

        var (_, forIn, _) = await CompleteAsync("""
            <-
            func consume(source:string) -> void {
                for item in source {
                    result <- |
                }
            }
            """);

        Assert.Contains(forIn.Items, item => item.Label == "item");
        Assert.Contains(forIn.Items, item => item.Label == "source");
    }

    [Fact]
    public async Task BrokenEarlierFunctionWithNoReliableLocalDoesNotHideLaterContextCompletion()
    {
        var (document, result, _) = await CompleteAsync("""
            <-
            func earlier() -> void {
                value <-
            }
            func later() -> void {
                |
            }
            """);

        Assert.Null(document.Ast);
        Assert.NotEmpty(result.Items);
        Assert.Contains(result.Items, item => item.Kind == CompletionItemKind.Keyword);
    }
}
