using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

public class CompletionHandler_RecoveryAndContextTests
{
    [Fact]
    public async Task UnclosedFunctionBlockStillOffersCurrentParametersAndLocals()
    {
        var text = "func greet(userName:string) -> void {\n    userAge <- 2\n    PrintLine(us";
        var items = await CompleteAsync(text, 2, "    PrintLine(us".Length);

        Assert.Contains(items, item => item.Label == "userName");
        Assert.Contains(items, item => item.Label == "userAge");
        Assert.DoesNotContain(items, item => item.Label.Contains("__old8_complete__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnclosedFunctionBlockSingleIdentifierLineOffersLocalsNotOnlyGlobals()
    {
        var text = "func greet(userName:string) -> void {\n    userAge <- 2\n    us";
        var items = await CompleteAsync(text, 2, "    us".Length);

        Assert.Contains(items, item => item.Label == "userName");
        Assert.Contains(items, item => item.Label == "userAge");
        Assert.Contains(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Label.Contains("__old8_complete__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnclosedFunctionBlockMemberPrefixRecoversReceiverMembers()
    {
        const string text = "class User {\n    name: string\n}\nfunc run() -> void {\n    user <- User()\n    user.na";

        var items = await CompleteAsync(text, 5, "    user.na".Length);

        Assert.Contains(items, item => item.Label == "name");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Label.Contains("__old8_complete__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RecoveryDoesNotMutateCachedDocumentResult()
    {
        const string uri = "file:///recovery-cache.old8";
        var text = "func greet(userName:string) -> void {\n    userAge <- 2\n    PrintLine(us";
        var manager = new DocumentManager();
        var original = manager.UpdateDocument(uri, text);
        var handler = new CompletionHandler(manager);

        var items = await CompleteAsync(manager, uri, text, 2, "    PrintLine(us".Length);

        Assert.Contains(items, item => item.Label == "userName");
        Assert.Same(original, manager.GetDocument(uri));
        Assert.Null(original!.Ast);
        Assert.Equal(text, original.Text);
    }

    [Fact]
    public async Task RecentValidSnapshotKeepsUnchangedBindingsAndDropsDeletedDeclaration()
    {
        const string uri = "file:///recent-snapshot.old8";
        const string valid = "func greet(userName:string, userAge:int) -> void {\n    localValue <- 2\n    PrintLine(localValue)\n}\n";
        const string invalid = "func greet(userName:string, userAge:int) -> void {\n    localValue <- 2\n    @\n}\n";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, valid);
        var current = manager.UpdateDocument(uri, invalid);
        Assert.Null(current.Ast);
        Assert.NotNull(current.LastValidSnapshot);

        var items = await CompleteAsync(manager, uri, invalid, 2, 5);

        Assert.Contains(items, item => item.Label == "userName");
        Assert.Contains(items, item => item.Label == "userAge");
        Assert.Contains(items, item => item.Label == "localValue");
        Assert.DoesNotContain(items, item => item.Label.Contains("__old8_complete__", StringComparison.Ordinal));
        Assert.Same(current, manager.GetDocument(uri));
    }

    [Fact]
    public async Task RecentValidSnapshotDropsDeclarationDeletedInCurrentText()
    {
        const string uri = "file:///recent-snapshot-delete.old8";
        const string valid = "func greet(userName:string, userAge:int) -> void {\n    localValue <- 2\n    PrintLine(localValue)\n}\n";
        const string invalid = "func greet(userName:string, userAge:int) -> void {\n    @\n}\n";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, valid);
        manager.UpdateDocument(uri, invalid);

        var items = await CompleteAsync(manager, uri, invalid, 1, 5);

        Assert.Contains(items, item => item.Label == "userName");
        Assert.Contains(items, item => item.Label == "userAge");
        Assert.DoesNotContain(items, item => item.Label == "localValue");
    }

    [Fact]
    public async Task RecentValidSnapshotKeepsNewShadowingLocalInsteadOfStaleBinding()
    {
        const string uri = "file:///recent-snapshot-shadow.old8";
        const string valid = "func greet(userName:string, userAge:int) -> void {\n    localValue <- 2\n    PrintLine(localValue)\n}\n";
        const string invalid = "func greet(userName:string, userAge:int) -> void {\n    localValue <- 9\n    @\n}\n";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, valid);
        manager.UpdateDocument(uri, invalid);

        var items = await CompleteAsync(manager, uri, invalid, 2, 5);
        var localItems = items.Where(item => item.Label == "localValue").ToList();

        Assert.Single(localItems);
        Assert.Equal(CompletionItemKind.Variable, localItems[0].Kind);
    }

    [Fact]
    public async Task RecentValidSnapshotDropsBindingsAfterMovingCursorToAnotherFunction()
    {
        const string uri = "file:///recent-snapshot-move.old8";
        const string valid = "func greet(userName:string, userAge:int) -> void {\n    localValue <- 2\n    PrintLine(localValue)\n}\n";
        const string invalid = "func greet(userName:string, userAge:int) -> void {\n    localValue <- 2\n}\nfunc other() -> void {\n    @\n}\n";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, valid);
        manager.UpdateDocument(uri, invalid);

        var items = await CompleteAsync(manager, uri, invalid, 4, 5);

        Assert.DoesNotContain(items, item => item.Label == "localValue");
        Assert.DoesNotContain(items, item => item.Label == "userName");
        Assert.DoesNotContain(items, item => item.Label == "userAge");
    }

    [Fact]
    public async Task ClassBodyCompletionKeepsMemberModifiersButOmitsControlFlowAndSnippets()
    {
        const string text = "class C {\n    |\n}";

        var items = await CompleteAsync(text, 1, 4);

        Assert.Contains(items, item => item.Label is "public" or "func" && item.Kind == CompletionItemKind.Keyword);
        Assert.DoesNotContain(items, item => item.Label is "if" or "for" or "while" or "return" or "try");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Operator);
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Snippet &&
                                             item.Label is "if" or "for" or "while" or "return" or "try");
    }

    [Fact]
    public async Task StatementStartKeywordsRankAheadOfOrdinaryFunctionsButExpressionDoesNot()
    {
        const string statementText = "func main() -> void {\n    \n}";
        var statementItems = await CompleteAsync(statementText, 1, 4);
        var statementIf = statementItems.Single(item => item.Label == "if" && item.Kind == CompletionItemKind.Keyword);
        var statementPrint = statementItems.Single(item => item.Label == "PrintLine");
        Assert.True(string.CompareOrdinal(statementIf.SortText, statementPrint.SortText) < 0);

        const string expressionText = "func main() -> void {\n    value <- \n}";
        var expressionItems = await CompleteAsync(expressionText, 1, "    value <- ".Length);
        var expressionIf = expressionItems.Single(item => item.Label == "if" && item.Kind == CompletionItemKind.Keyword);
        var expressionPrint = expressionItems.Single(item => item.Label == "PrintLine");
        Assert.True(string.CompareOrdinal(expressionIf.SortText, expressionPrint.SortText) > 0);
        Assert.Contains(expressionItems, item => item.Label == "value");
    }

    [Fact]
    public async Task RepeatedOpenEditCancelAndCloseReleasesRecoveryCacheAndNeverLeaksClosedSnapshot()
    {
        const string valid = "func greet(userName:string, userAge:int) -> void {\n    localValue <- 2\n    PrintLine(localValue)\n}\n";
        const string invalid = "func greet(userName:string, userAge:int) -> void {\n    @\n}\n";
        var manager = new DocumentManager();
        var handler = new CompletionHandler(manager);

        for (var index = 0; index < 150; index++)
        {
            var uri = $"file:///stress-cache-{index}.old8";
            var param = new CompletionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
                Position = new Position(1, 5)
            };
            manager.UpdateDocument(uri, valid);
            manager.UpdateDocument(uri, invalid);

            using (var canceled = new CancellationTokenSource())
            {
                await canceled.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    handler.Handle(param, canceled.Token));
            }

            var items = await handler.Handle(param, CancellationToken.None);
            Assert.Contains(items.Items, item => item.Label == "userName");
            manager.CloseDocument(uri);
        }

        Assert.Empty(manager.GetAllDocuments());

        // 关闭后重用同一 URI 时不得复活关闭前文档的最近有效快照。
        const string closedUri = "file:///stress-cache-0.old8";
        var reopenedText = "func other() -> void {\n    @\n}\n";
        manager.UpdateDocument(closedUri, reopenedText);
        var reopened = await handler.Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(closedUri) },
            Position = new Position(1, 5)
        }, CancellationToken.None);
        Assert.DoesNotContain(reopened.Items, item => item.Label is "userName" or "userAge" or "localValue");
        manager.CloseDocument(closedUri);
        Assert.Empty(manager.GetAllDocuments());
    }

    private static Task<IReadOnlyList<CompletionItem>> CompleteAsync(string text, int line, int character)
    {
        var uri = $"file:///recovery-{Guid.NewGuid():N}.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, text);
        return CompleteAsync(manager, uri, text, line, character);
    }

    private static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(
        DocumentManager manager,
        string uri,
        string text,
        int line,
        int character)
    {
        var handler = new CompletionHandler(manager);
        var result = await handler.Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(line, character)
        }, CancellationToken.None);
        Assert.Equal(text, manager.GetDocument(uri)!.Text);
        return result.Items.ToList();
    }
}
