using Old8Lang.Ide.Core.Documents;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeEditPairingTests
{
    [Theory]
    [InlineData('(', ')')]
    [InlineData('[', ']')]
    [InlineData('{', '}')]
    [InlineData('"', '"')]
    public void OpeningSymbolHasMatchingAutoClose(char typed, char expected)
    {
        Assert.Equal(expected, EditPairingRules.GetAutoClosingCharacter(typed));
    }

    [Theory]
    [InlineData(')', "()x")]
    [InlineData(']', "[]x")]
    [InlineData('}', "{}x")]
    [InlineData('"', "\"\"x")]
    public void ClosingSymbolOnlySkipsWhenNextCharacterMatches(char typed, string text)
    {
        Assert.True(EditPairingRules.ShouldSkipClosing(text, 1, typed));
        Assert.False(EditPairingRules.ShouldSkipClosing(text, 1, typed, hasSelection: true));
        Assert.False(EditPairingRules.ShouldSkipClosing("abc", 1, typed));
        Assert.False(EditPairingRules.ShouldSkipClosing("", 0, typed));
        Assert.False(EditPairingRules.ShouldSkipClosing(text, 2, typed));
    }

    [Fact]
    public void NonClosingSymbolNeverSkips()
    {
        Assert.False(EditPairingRules.ShouldSkipClosing("abc", 0, 'a'));
        Assert.False(EditPairingRules.ShouldSkipClosing("((", 0, '('));
    }
}
