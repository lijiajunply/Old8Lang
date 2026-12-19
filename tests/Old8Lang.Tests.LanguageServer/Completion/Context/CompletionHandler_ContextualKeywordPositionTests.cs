using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

public class CompletionHandler_ContextualKeywordPositionTests
{
    [Fact]
    public async Task BlockExpressionPositionAllowsExpressionContextualKeywords()
    {
        var items = await CompleteAsync("""
            func main() -> void {
                |
            }
            """);

        Assert.Contains(items, item => item.Label == "nameof");
        Assert.Contains(items, item => item.Label == "dsl");
        Assert.DoesNotContain(items, item => item.Label == "union");
    }

    [Fact]
    public async Task ClassBodyNonExpressionPositionOmitsContextualKeywords()
    {
        var items = await CompleteAsync("""
            class Holder {
                |
            }
            """);

        Assert.DoesNotContain(items, item => item.Label is "union" or "nameof" or "dsl");
    }

    [Fact]
    public async Task TopLevelStatementPositionAllowsUnionContextualKeyword()
    {
        var items = await CompleteAsync("""
            |
            func main() -> void {
            }
            """);

        Assert.Contains(items, item => item.Label == "union");
    }

    private static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(string marked)
    {
        var marker = marked.IndexOf('|');
        var before = marked[..marker];
        var text = marked.Remove(marker, 1);
        var position = new Position(
            before.Count(character => character == '\n'),
            before.Length - before.LastIndexOf('\n') - 1);
        const string uri = "file:///contextual-keyword-position.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, text);
        var result = await new CompletionHandler(manager).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = position
        }, CancellationToken.None);
        return result.Items.ToList();
    }
}
