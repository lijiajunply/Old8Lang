using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeSnippetPlaceholderTests
{
    [Fact]
    public void SnippetExpansionRecordsPlaceholderRangesWithoutChangingExistingCaretResult()
    {
        var expansion = SnippetExpander.Expand("Func ${1:name}($2) {\n\t$0\n}");

        Assert.Equal("Func name() {\n\t\n}", expansion.Text);
        Assert.Equal(15, expansion.CaretOffset);
        Assert.Contains(expansion.Placeholders, placeholder =>
            placeholder.Index == 1 && placeholder.Start == 5 && placeholder.End == 9);
        Assert.Contains(expansion.Placeholders, placeholder =>
            placeholder.Index == 2 && placeholder.Start == 10 && placeholder.End == 10);
        Assert.Contains(expansion.Placeholders, placeholder =>
            placeholder.Index == 0 && placeholder.Start == 15 && placeholder.End == 15);
    }

    [Fact]
    public void SessionMovesThroughPlaceholdersThenEndsAtFinalTabstop()
    {
        var expansion = SnippetExpander.Expand("if ${1:cond} {\n\t${2:body}\n}");
        var session = SnippetPlaceholderSession.FromExpansion(
            expansion,
            baseOffset: 100,
            initialCaretOffset: 100 + expansion.CaretOffset);
        Assert.NotNull(session); Assert.NotNull(session);

        // 片段展开后光标已在首个占位符起点，第一次 Tab 应进入下一个占位符。
        var second = session.Move(100 + expansion.CaretOffset, backward: false);
        Assert.True(second.Handled);
        Assert.False(second.Ended);
        Assert.Equal(100 + expansion.Placeholders.First(p => p.Index == 2).Start, second.SelectionStart);
        Assert.True(second.SelectionLength > 0);

        var ended = session.Move(second.SelectionStart, backward: false);
        Assert.True(ended.Handled);
        Assert.True(ended.Ended);
        Assert.Equal(100 + expansion.Text.Length, ended.SelectionStart);
        Assert.Equal(0, ended.SelectionLength);
    }

    [Fact]
    public void SessionBackwardTabFromFinalTabstopSelectsLastPlaceholderThenEarlierOnes()
    {
        var expansion = SnippetExpander.Expand("if ${1:cond} {\n\t${2:body}\n}");
        var finalOffset = 10 + expansion.Text.Length;
        var session = SnippetPlaceholderSession.FromExpansion(
            expansion,
            baseOffset: 10,
            initialCaretOffset: finalOffset);
        Assert.NotNull(session); Assert.NotNull(session);

        var last = session.Move(finalOffset, backward: true);
        Assert.True(last.Handled);
        Assert.False(last.Ended);
        var secondPlaceholder = expansion.Placeholders.First(p => p.Index == 2);
        Assert.Equal(10 + secondPlaceholder.Start, last.SelectionStart);
        Assert.Equal(secondPlaceholder.End - secondPlaceholder.Start, last.SelectionLength);

        var first = session.Move(last.SelectionStart, backward: true);
        Assert.True(first.Handled);
        Assert.False(first.Ended);
        var firstPlaceholder = expansion.Placeholders.First(p => p.Index == 1);
        Assert.Equal(10 + firstPlaceholder.Start, first.SelectionStart);
        Assert.Equal(firstPlaceholder.End - firstPlaceholder.Start, first.SelectionLength);

        var atStart = session.Move(first.SelectionStart, backward: true);
        Assert.True(atStart.Handled);
        Assert.False(atStart.Ended);
        Assert.Equal(0, atStart.SelectionLength);

        var forward = session.Move(first.SelectionStart, backward: false);
        Assert.True(forward.Handled);
        Assert.Equal(10 + secondPlaceholder.Start, forward.SelectionStart);
    }

    [Fact]
    public void SessionTracksReplacementInsideFirstPlaceholderAndShiftsLaterRanges()
    {
        var expansion = SnippetExpander.Expand("let ${1:name} = ${2:value}");
        var session = SnippetPlaceholderSession.FromExpansion(expansion, 0, expansion.CaretOffset);
        Assert.NotNull(session); Assert.NotNull(session);

        Assert.True(session.OnDocumentChanged(4, 4, 3));
        var ranges = session.Snapshot();
        Assert.Equal((4, 7), (ranges[0].Start, ranges[0].End));
        Assert.Equal((10, 15), (ranges[1].Start, ranges[1].End));

        var next = session.Move(7, backward: false);
        Assert.Equal(10, next.SelectionStart);
        Assert.Equal(5, next.SelectionLength);
    }

    [Fact]
    public void SessionDeactivatesWhenDeletionCrossesPlaceholderBoundary()
    {
        var expansion = SnippetExpander.Expand("let ${1:name} = ${2:value}");
        var session = SnippetPlaceholderSession.FromExpansion(expansion, 0, expansion.CaretOffset);
        Assert.NotNull(session); Assert.NotNull(session);

        Assert.False(session.OnDocumentChanged(6, 8, 0));
        Assert.Equal(0, session.Count);
    }

    [Fact]
    public void SessionIsNotCreatedWithoutNavigablePlaceholders()
    {
        var expansion = SnippetExpander.Expand("plain text $0");
        Assert.Null(SnippetPlaceholderSession.FromExpansion(expansion, 0, 0));
    }

    [Fact]
    public void LeavingAllPlaceholderRangesEndsTheSession()
    {
        var expansion = SnippetExpander.Expand("let ${1:name} = ${2:value}\nnext");
        var session = SnippetPlaceholderSession.FromExpansion(
            expansion,
            0,
            expansion.CaretOffset);
        Assert.NotNull(session); Assert.NotNull(session);
        var nextPlaceholder = expansion.Placeholders.First(placeholder => placeholder.Index == 2);

        Assert.True(session.ContainsCaret(expansion.CaretOffset));
        Assert.True(session.ContainsCaret(nextPlaceholder.Start));
        Assert.True(session.ContainsCaret(nextPlaceholder.End));
        Assert.True(session.ContainsCaret(expansion.Text.Length));
        Assert.False(session.ContainsCaret(0));
        Assert.False(session.ContainsCaret(nextPlaceholder.End + 1));
    }

    [Fact]
    public void InitialPlaceholderRangeIsSelectableWhenCaretStartsInsideIt()
    {
        var withoutFinalTabstop = SnippetExpander.Expand("let ${1:name} = ${2:value}");
        var first = SnippetPlaceholderSession.FromExpansion(
            withoutFinalTabstop,
            0,
            withoutFinalTabstop.CaretOffset);
        Assert.NotNull(first); Assert.NotNull(first);
        Assert.True(first.TryGetCurrentRange(out var start, out var length));
        Assert.Equal(4, start);
        Assert.Equal(4, length);

        var withFinalTabstop = SnippetExpander.Expand("if ${1:cond} {\n\t$0\n}");
        var finalCaret = SnippetPlaceholderSession.FromExpansion(
            withFinalTabstop,
            0,
            withFinalTabstop.CaretOffset);
        Assert.NotNull(finalCaret); Assert.NotNull(finalCaret);
        Assert.False(finalCaret.TryGetCurrentRange(out _, out _));
    }

    [Fact]
    public void LocalSnippetResourceLoadsArrayPrefixesAndPreservesPlaceholders()
    {
        var snippets = Old8Lang.Ide.Editor.Old8SnippetLoader.LoadSnippets();

        Assert.NotEmpty(snippets);
        Assert.Contains(snippets, snippet => snippet.Prefix == "func");
        Assert.Contains(snippets, snippet => snippet.Prefix == "fn");
        Assert.Contains(snippets, snippet => snippet.Prefix == "class");
        var functionSnippet = snippets.First(snippet => snippet.Prefix == "func");
        Assert.Contains("${1:name}", functionSnippet.Body, StringComparison.Ordinal);
        Assert.Contains("$0", functionSnippet.Body, StringComparison.Ordinal);

        var expansion = SnippetExpander.Expand(functionSnippet.Body);
        Assert.Contains(expansion.Placeholders, placeholder => placeholder.Index == 1);
        Assert.Contains(expansion.Placeholders, placeholder => placeholder.Index == 0);
        var session = SnippetPlaceholderSession.FromExpansion(expansion, 0, expansion.CaretOffset);
        Assert.NotNull(session); Assert.NotNull(session);
        Assert.True(session.IsActive);
    }

    [Fact]
    public void SessionOffsetsFollowCombinedSnippetInsertionAfterEarlierAdditionalEdit()
    {
        var expansion = SnippetExpander.Expand("if ${1:cond} {\n\t${2:body}\n}");
        var additionalEdits = new[]
        {
            new LspTextEdit(
                new LspRange(new LspPosition(0, 0), new LspPosition(0, 3)),
                "abcdef")
        };
        const string originalText = "abc\n";

        Assert.Equal(7, TextEditApplier.GetUpdatedMainStartOffset(originalText, 4, additionalEdits));
        Assert.True(TextEditApplier.TryApplyCompletionEdits(
            originalText,
            4,
            4,
            expansion.Text,
            expansion.CaretOffset,
            additionalEdits,
            out var updatedText,
            out var caretOffset,
            out var error));
        Assert.Null(error);
        Assert.Equal(7, TextEditApplier.GetUpdatedMainStartOffset(originalText, 4, additionalEdits));
        Assert.Equal(expansion.Text, updatedText.Substring(7, expansion.Text.Length));

        var session = SnippetPlaceholderSession.FromExpansion(expansion, 7, caretOffset);
        Assert.NotNull(session); Assert.NotNull(session);
        var next = session.Move(caretOffset, backward: false);
        Assert.True(next.Handled);
        Assert.Equal(
            7 + expansion.Placeholders.First(placeholder => placeholder.Index == 2).Start,
            next.SelectionStart);
    }
}
