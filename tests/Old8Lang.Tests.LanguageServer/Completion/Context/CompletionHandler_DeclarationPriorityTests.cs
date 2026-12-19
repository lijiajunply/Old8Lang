using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

public class CompletionHandler_DeclarationPriorityTests
{
    [Fact]
    public async Task ParameterShadowsGlobalSameNameWithoutDuplicateItems()
    {
        var (items, _) = await CompleteAsync("""
            value <- 1
            func test(value: string) -> void {
                PrintLine(|
            }
            """);

        var visibleValue = items.Where(item => item.Label == "value").ToList();
        Assert.Single(visibleValue);
        Assert.Contains("string", visibleValue[0].Detail ?? "");
    }

    [Fact]
    public async Task ClosedSiblingBlockVariableIsNotVisible()
    {
        var (items, _) = await CompleteAsync("""
            func test() -> void {
                if (true) {
                    siblingOnly <- 1
                }
                PrintLine(|
            }
            """);

        Assert.DoesNotContain(items, item => item.Label == "siblingOnly");
    }

    private static async Task<(IReadOnlyList<CompletionItem> Items, Position Position)> CompleteAsync(
        string marked)
    {
        var marker = marked.IndexOf('|');
        var before = marked[..marker];
        var text = marked.Remove(marker, 1);
        var position = new Position(
            before.Count(character => character == '\n'),
            before.Length - before.LastIndexOf('\n') - 1);
        const string uri = "file:///declaration-priority.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, text);
        var result = await new CompletionHandler(manager).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = position
        }, CancellationToken.None);
        return (result.Items.ToList(), position);
    }
}
