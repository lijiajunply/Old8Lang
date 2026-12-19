using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

public class CompletionHandler_LexicalContextTests
{
    [Fact]
    public async Task AsTextInsideStringDoesNotFilterAsTypePosition()
    {
        var items = await CompleteAsync("result <- \"see as |\"");

        Assert.Contains(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task ImportTextInsideStringDoesNotReturnModuleCandidates()
    {
        var items = await CompleteAsync("result <- \"see import |\"");

        Assert.Contains(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Module);
    }

    [Fact]
    public async Task ClassTextInsideLineCommentDoesNotSilenceCompletion()
    {
        var items = await CompleteAsync("// see class |");

        Assert.Contains(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task ImportTextInsideRawStringDoesNotReturnModuleCandidates()
    {
        var items = await CompleteAsync("note <- \"\"\"\nsee import \"li|\n\"\"\"");

        Assert.Contains(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task TypePositionAfterRawStringWithUnbalancedQuoteOnlyOffersTypes()
    {
        var items = await CompleteAsync("note <- \"\"\"\nsee \" import\n\"\"\"\nvalue: |");

        Assert.Contains(items, item => item.Label == "string" && item.Kind == CompletionItemKind.Keyword);
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    private static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(string marked)
    {
        var marker = marked.IndexOf('|');
        var before = marked[..marker];
        var text = marked.Remove(marker, 1);
        var position = new Position(
            before.Count(character => character == '\n'),
            before.Length - before.LastIndexOf('\n') - 1);
        const string uri = "file:///lexical-context.old8";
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
