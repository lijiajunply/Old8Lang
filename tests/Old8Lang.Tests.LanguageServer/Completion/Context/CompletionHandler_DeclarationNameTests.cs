using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

public class CompletionHandler_DeclarationNameTests
{
    [Theory]
    [InlineData("func |")]
    [InlineData("class |")]
    [InlineData("interface |")]
    [InlineData("enum |")]
    [InlineData("record |")]
    [InlineData("struct |")]
    [InlineData("    func |")]
    [InlineData("        class |")]
    public async Task NewDeclarationNamePositionIsQuiet(string prefix)
    {
        var items = await CompleteAsync(prefix);

        Assert.Empty(items);
    }

    [Fact]
    public async Task OrdinaryVariableExpressionStillOffersCandidates()
    {
        var items = await CompleteAsync(
            "func main() -> void {\n    value <- 1\n    result <- val|\n}");

        Assert.Contains(items, item => item.Label == "value");
        Assert.NotEmpty(items);
    }

    private static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(string marked)
    {
        var marker = marked.IndexOf('|');
        var before = marked[..marker];
        var text = marked.Remove(marker, 1);
        var position = new Position(
            before.Count(character => character == '\n'),
            before.Length - before.LastIndexOf('\n') - 1);
        const string uri = "file:///declaration-name.old8";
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
