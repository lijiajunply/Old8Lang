using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

public class CompletionHandler_EditingMemberTests
{
    [Theory]
    [InlineData("unknown.|\n}")]
    [InlineData("unknown.Na|\n}")]
    [InlineData("unknown?.Na|\n}")]
    [InlineData("unknown.|\n")]
    public async Task UnknownReceiverDoesNotFallBackToGlobals(string tail)
    {
        var items = await CompleteAsync("func main() -> void {\n    value <- " + tail);
        Assert.Empty(items);
    }

    [Fact]
    public async Task NormalExpressionAfterMemberAccessStillOffersGlobals()
    {
        var items = await CompleteAsync("func main() -> void {\n    value <- unknown.name\n    Pri|\n}");
        Assert.Contains(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task SameLineExpressionAfterKnownMemberDoesNotStayInMemberContext()
    {
        var items = await CompleteAsync("class User {\n    public name <- \"\"\n}\nfunc main() -> void {\n    user <- User()\n    value <- user.name + Pri|\n}");
        Assert.Contains(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task KnownReceiverKeepsItsAccessibleMembersWhileTypingPrefix()
    {
        var items = await CompleteAsync("class User {\n    public name <- \"\"\n}\nfunc main() -> void {\n    user <- User()\n    value <- user.na|\n}");
        Assert.Contains(items, item => item.Label == "name");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task KnownReceiverOptionalAccessKeepsItsMembersWhileTypingPrefix()
    {
        var items = await CompleteAsync("class User {\n    public name <- \"\"\n}\nfunc main() -> void {\n    user <- User()\n    value <- user?.na|\n}");
        Assert.Contains(items, item => item.Label == "name");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    private static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(string markedText)
    {
        var offset = markedText.IndexOf('|');
        var before = markedText[..offset];
        var line = before.Count(c => c == '\n');
        var column = before.Length - before.LastIndexOf('\n') - 1;
        var text = markedText.Remove(offset, 1);
        const string uri = "file:///editing-members.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, text);
        var result = await new CompletionHandler(manager).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(line, column)
        }, CancellationToken.None);
        return result.Items.ToList();
    }
}
