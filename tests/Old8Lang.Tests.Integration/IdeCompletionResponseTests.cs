using System.Text.Json;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Tests.Integration;

public class IdeCompletionResponseTests
{
    [Fact]
    public void CompletionResponseParsesArrayAndListWithIncompleteFlag()
    {
        using var array = JsonDocument.Parse("""[{"label":"funcA","insertTextFormat":2}]""");
        var list = LspClient.ParseCompletionResponse(array.RootElement);
        Assert.Single(list.Items);
        Assert.False(list.IsIncomplete);

        using var completionList = JsonDocument.Parse(
            """{"isIncomplete":true,"items":[{"label":"funcB"},{"label":"snippetB","kind":15}]}""");
        var parsed = LspClient.ParseCompletionResponse(completionList.RootElement);
        Assert.True(parsed.IsIncomplete);
        Assert.Equal(2, parsed.Items.Count);
    }

    [Fact]
    public void AutomaticModeHidesSnippetsButKeepsFunctionsWithPlaceholderEdits()
    {
        var items = new[]
        {
            new LspCompletionItem("functionWithPlaceholder", Kind: 3, InsertTextFormat: 2),
            new LspCompletionItem("snippet", Kind: 15, InsertTextFormat: 2)
        };

        var automatic = CompletionCandidatePolicy.Filter(items, includeSnippets: false);
        var manual = CompletionCandidatePolicy.Filter(items, includeSnippets: true);

        Assert.Equal(["functionWithPlaceholder"], automatic.Select(item => item.Label));
        Assert.Equal(["functionWithPlaceholder", "snippet"], manual.Select(item => item.Label));
    }

    [Fact]
    public void CompletionStatusPolicyDistinguishesCancelNoResultNotReadyAndFailure()
    {
        var noResult = CompletionRequestOutcome.Success(new LspCompletionList([], false));

        Assert.Null(CompletionStatusPresenter.ForOutcome(CompletionRequestOutcome.Canceled, manual: true));
        Assert.Null(CompletionStatusPresenter.ForOutcome(noResult, manual: false));
        Assert.Equal(CompletionStatusPresenter.NoResultMessage,
            CompletionStatusPresenter.ForOutcome(noResult, manual: true));
        Assert.Equal(CompletionStatusPresenter.NotReadyMessage,
            CompletionStatusPresenter.ForOutcome(CompletionRequestOutcome.NotReady, manual: true));
        Assert.Equal(CompletionStatusPresenter.FailedMessage,
            CompletionStatusPresenter.ForOutcome(CompletionRequestOutcome.Failed, manual: true));
        Assert.Null(CompletionStatusPresenter.ForOutcome(CompletionRequestOutcome.NotReady, manual: false));
        Assert.Null(CompletionStatusPresenter.ForOutcome(CompletionRequestOutcome.Failed, manual: false));
        Assert.Null(CompletionStatusPresenter.ForOutcome(noResult, manual: true, hasLocalSnippets: true));
        Assert.DoesNotContain("source", CompletionStatusPresenter.FailedMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CompletionAcceptancePolicyRequiresExplicitSelectionForEnter()
    {
        Assert.False(CompletionAcceptancePolicy.ShouldAcceptEnter(hasExplicitSelection: false));
        Assert.True(CompletionAcceptancePolicy.ShouldAcceptEnter(hasExplicitSelection: true));
        Assert.True(CompletionAcceptancePolicy.MarksExplicitSelection("Down"));
        Assert.True(CompletionAcceptancePolicy.MarksExplicitSelection("PageUp"));
        Assert.False(CompletionAcceptancePolicy.MarksExplicitSelection("Enter"));
        Assert.False(CompletionAcceptancePolicy.MarksExplicitSelection("Tab"));
    }

    [Fact]
    public void LocalSnippetsReplaceOnlySnippetKindWithSameLabel()
    {
        var items = new[]
        {
            new LspCompletionItem("func", Kind: CompletionCandidatePolicy.SnippetKind, InsertTextFormat: 2),
            new LspCompletionItem("fn", Kind: CompletionCandidatePolicy.SnippetKind, InsertTextFormat: 2),
            new LspCompletionItem("func", Kind: 3),
            new LspCompletionItem("func", Kind: 14)
        };

        var filtered = CompletionCandidatePolicy.RemoveLocalSnippetDuplicates(items, ["func", "class"]);

        Assert.Equal(3, filtered.Count);
        Assert.DoesNotContain(filtered, item =>
            item.Kind == CompletionCandidatePolicy.SnippetKind && item.Label == "func");
        Assert.Contains(filtered, item =>
            item.Kind == CompletionCandidatePolicy.SnippetKind && item.Label == "fn");
        Assert.Contains(filtered, item => item.Kind == 3 && item.Label == "func");
        Assert.Contains(filtered, item => item.Kind == 14 && item.Label == "func");
    }

    [Fact]
    public void DocumentationTextReadsStringAndMarkupContent()
    {
        using var plainDoc = JsonDocument.Parse("""
        {"label":"a","documentation":"plain docs"}
        """);
        using var markupDoc = JsonDocument.Parse("""
        {"label":"b","documentation":{"kind":"markdown","value":"**markdown** docs"}}
        """);

        Assert.Equal("plain docs", CompletionItemOrdering.ReadDocumentationText(
            new LspCompletionItem("a", Documentation: plainDoc.RootElement.GetProperty("documentation").Clone())));
        Assert.Equal("**markdown** docs", CompletionItemOrdering.ReadDocumentationText(
            new LspCompletionItem("b", Documentation: markupDoc.RootElement.GetProperty("documentation").Clone())));
        Assert.Equal("", CompletionItemOrdering.ReadDocumentationText(new LspCompletionItem("c")));
    }
}
