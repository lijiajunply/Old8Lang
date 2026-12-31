using Old8Lang.Error;

namespace Old8Lang.Tests.Runtime.Values;

public class SourceContextWindowTests
{
    [Fact]
    public void DefaultAndEmptyWindowsHaveUsableEmptyLines()
    {
        foreach (var window in new[] { default(SourceContextWindow), SourceContextWindow.Empty, SourceContextWindow.FromLines(null) })
        {
            Assert.Empty(window.Lines);
            Assert.True(window.IsEmpty);
            Assert.Equal(10, window.ResolveStartLine(10));
        }
    }

    private static readonly string[] expectedLines = [ "first", "second" ];

    [Fact]
    public void ConstructedWindowPreservesLinesAndStartLine()
    {
        var window = new SourceContextWindow(["first", "second"], 4);
        Assert.Equal(expectedLines, window.Lines);
        Assert.False(window.IsEmpty);
        Assert.Equal(4, window.ResolveStartLine(10));
    }
}
