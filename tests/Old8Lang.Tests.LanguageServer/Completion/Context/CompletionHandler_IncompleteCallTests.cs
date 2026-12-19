using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

public class CompletionHandler_IncompleteCallTests
{
    [Theory]
    [InlineData("PrintLine(us|")]
    [InlineData("PrintLine(PrintLine(us|")]
    [InlineData("PrintLine(u|serName")]
    public async Task UnclosedCallReturnsCurrentParametersAndLocalsWithoutChangingDocument(string call)
    {
        const string uri = "file:///incomplete-call.old8";
        var marked = "func greet(userName:string) -> void {\n    userAge <- 2\n    " + call + "\n}";
        var marker = marked.IndexOf('|');
        var before = marked[..marker];
        var text = marked.Remove(marker, 1);
        var manager = new DocumentManager();
        var original = manager.UpdateDocument(uri, text);
        var result = await new CompletionHandler(manager).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(before.Count(c => c == '\n'), before.Length - before.LastIndexOf('\n') - 1)
        }, CancellationToken.None);

        Assert.Contains(result.Items, item => item.Label == "userName");
        Assert.Contains(result.Items, item => item.Label == "userAge");
        Assert.DoesNotContain(result.Items, item => item.Label.Contains("__old8_complete__"));
        Assert.Same(original, manager.GetDocument(uri));
        Assert.Null(original.Ast);
        Assert.Equal(text, original.Text);
    }

    [Fact]
    public async Task RecoveryUsesCurrentVersionInsteadOfDeletedDeclarationsInPreviousSnapshot()
    {
        const string uri = "file:///changed-call.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, "func greet(userName:string) -> void {\n    deleted <- 1\n    PrintLine(userName)\n}");
        var text = "func greet(userName:string) -> void {\n    current <- 2\n    PrintLine(us\n}";
        manager.UpdateDocument(uri, text);
        var result = await new CompletionHandler(manager).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(2, "    PrintLine(us".Length)
        }, CancellationToken.None);

        Assert.Contains(result.Items, item => item.Label == "current");
        Assert.Contains(result.Items, item => item.Label == "userName");
        Assert.DoesNotContain(result.Items, item => item.Label == "deleted");
    }

    [Fact]
    public async Task CancelledRecoveryLeavesDocumentCacheAndNextQueryIntact()
    {
        const string uri = "file:///cancelled-recovery.old8";
        var marked = "func greet(userName:string) -> void {\n    userAge <- 2\n    PrintLine(us|\n}";
        var marker = marked.IndexOf('|');
        var before = marked[..marker];
        var text = marked.Remove(marker, 1);
        var manager = new DocumentManager();
        var original = manager.UpdateDocument(uri, text);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(
                before.Count(character => character == '\n'),
                before.Length - before.LastIndexOf('\n') - 1)
        };
        var handler = new CompletionHandler(manager);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => handler.Handle(request, cts.Token));

        var afterCancel = manager.GetDocument(uri);
        Assert.Same(original, afterCancel);
        Assert.Equal(text, afterCancel!.Text);
        Assert.Null(afterCancel.Ast);

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.Contains(result.Items, item => item.Label == "userName");
        Assert.Contains(result.Items, item => item.Label == "userAge");
        Assert.Same(original, manager.GetDocument(uri));
    }
}
