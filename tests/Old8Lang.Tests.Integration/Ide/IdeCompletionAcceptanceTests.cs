using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeCompletionAcceptanceTests
{
    [Fact]
    public void ExactSnapshotUsesServerEditRange()
    {
        const string text = "value <- helper";
        var version = new object();
        var snapshot = new CompletionEditSnapshot(text, version, 15, 9, "helper");
        var edit = new LspTextEdit(
            new LspRange(new LspPosition(0, 9), new LspPosition(0, 15)),
            "helperValue");

        Assert.True(CompletionInsertionGuard.TryResolveRange(
            text, 15, version, snapshot, edit, false, out var start, out var end, out var mode, out var error));

        Assert.Null(error);
        Assert.Equal(9, start);
        Assert.Equal(15, end);
        Assert.Equal(CompletionInsertionRangeMode.ExactSnapshot, mode);

        Assert.True(CompletionInsertionGuard.TryResolveRange(
            text, 15, version, snapshot, null, false, out start, out end, out mode, out error));
        Assert.Null(error);
        Assert.Equal(9, start);
        Assert.Equal(15, end);
    }

    [Fact]
    public void PrefixExtensionMapsStalePrefixEditToCurrentIdentifier()
    {
        const string before = "value <- us";
        const string after = "value <- userName";
        var snapshot = new CompletionEditSnapshot(before, new object(), 11, 9, "us");
        var oldEdit = new LspTextEdit(
            new LspRange(new LspPosition(0, 9), new LspPosition(0, 11)),
            "userName");

        Assert.True(CompletionInsertionGuard.TryResolveRange(
            after, 17, new object(), snapshot, oldEdit, false, out var start, out var end, out var mode, out var error));

        Assert.Null(error);
        Assert.Equal(9, start);
        Assert.Equal(17, end);
        Assert.Equal(CompletionInsertionRangeMode.ExtendedPrefix, mode);
    }

    [Fact]
    public void AdditionalEditsRequireAResponseForTheCurrentDocument()
    {
        const string before = "value <- us";
        var snapshot = new CompletionEditSnapshot(before, new object(), 11, 9, "us");

        Assert.False(CompletionInsertionGuard.TryResolveRange(
            "value <- user", 13, new object(), snapshot, null, true, out _, out _, out _, out var error));

        Assert.Contains("重新请求", error);
    }

    [Theory]
    [InlineData("value <- u", 10)]
    [InlineData("vaxel <- us", 11)]
    [InlineData("value <- us\nother", 11)]
    public void ShortenedPrefixOrEditsOutsidePrefixAreRejected(string current, int caret)
    {
        var snapshot = new CompletionEditSnapshot("value <- us", new object(), 11, 9, "us");

        Assert.False(CompletionInsertionGuard.TryResolveRange(
            current, caret, new object(), snapshot, null, false, out _, out _, out _, out var error));

        Assert.Contains("重新请求", error);
    }

    [Fact]
    public void ComplexServerRangeCannotBeMappedAfterTextChanges()
    {
        var snapshot = new CompletionEditSnapshot("value <- us", new object(), 11, 9, "us");
        var complexEdit = new LspTextEdit(
            new LspRange(new LspPosition(0, 0), new LspPosition(0, 11)),
            "print(userName)");

        Assert.False(CompletionInsertionGuard.TryResolveRange(
            "value <- user", 13, new object(), snapshot, complexEdit, false, out _, out _, out _, out var error));

        Assert.Contains("重新请求", error);
    }
}
