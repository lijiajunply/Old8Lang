using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Tests.Integration.Ide;

public class EditorHoverHelperTests
{
    [Fact]
    public void DiagnosticAt_PrioritizesErrorAndSupportsEmptyRange()
    {
        var pos = new LspPosition(0, 3);
        var error = new LspDiagnostic(new LspRange(pos, pos), 1, "缺少表达式");
        var warning = new LspDiagnostic(new LspRange(new(0, 0), new(0, 4)), 2, "警告");
        Assert.Same(error, EditorHoverHelper.DiagnosticAt([warning, error], 0, 3));
        Assert.Same(warning, EditorHoverHelper.DiagnosticAt([warning, error], 0, 2));
        Assert.Null(EditorHoverHelper.DiagnosticAt([warning, error], 0, 4));
    }

    [Fact]
    public void ResolveEffectiveRange_PrefersValidLspRange()
    {
        var lspRange = new LspRange(new LspPosition(2, 0), new LspPosition(2, 8));
        var resolved = EditorHoverHelper.ResolveEffectiveRange(lspRange, "myLogger.Info(\"hi\")", 2, 3);

        Assert.Equal(lspRange, resolved);
        Assert.Equal(true, EditorHoverHelper.ContainsPosition(resolved, 2, 0));
        Assert.Equal(true, EditorHoverHelper.ContainsPosition(resolved, 2, 7));
        Assert.Equal(false, EditorHoverHelper.ContainsPosition(resolved, 2, 8));
        Assert.Equal(false, EditorHoverHelper.ContainsPosition(resolved, 1, 3));
    }

    [Fact]
    public void ResolveEffectiveRange_FallsBackToIdentifierWhenLspRangeMissing()
    {
        var lineText = "myLogger.Info(\"使用别名导入的 Logger\")";

        var loggerRange = EditorHoverHelper.ResolveEffectiveRange(null, lineText, 1, 4);
        Assert.Equal(new LspRange(new LspPosition(1, 0), new LspPosition(1, 8)), loggerRange);

        var infoRange = EditorHoverHelper.ResolveEffectiveRange(null, lineText, 1, 10);
        Assert.Equal(new LspRange(new LspPosition(1, 9), new LspPosition(1, 13)), infoRange);

        // 点号等非标识符字符不扩展范围，回退为 null（按单字符判断）。
        var dotRange = EditorHoverHelper.ResolveEffectiveRange(null, lineText, 1, 8);
        Assert.Null(dotRange);
    }

    [Fact]
    public void ResolveEffectiveRange_IgnoresStaleLspRangeNotContainingCursor()
    {
        var unrelated = new LspRange(new LspPosition(5, 0), new LspPosition(5, 4));
        var resolved = EditorHoverHelper.ResolveEffectiveRange(unrelated, "myLogger.Warn(\"x\")", 2, 10);

        Assert.Equal(new LspRange(new LspPosition(2, 9), new LspPosition(2, 13)), resolved);
    }

    [Fact]
    public void ContainsPosition_HandlesMultiLineAndEmptyRange()
    {
        var multiLine = new LspRange(new LspPosition(1, 5), new LspPosition(3, 2));
        Assert.Equal(false, EditorHoverHelper.ContainsPosition(multiLine, 1, 4));
        Assert.Equal(true, EditorHoverHelper.ContainsPosition(multiLine, 1, 5));
        Assert.Equal(true, EditorHoverHelper.ContainsPosition(multiLine, 2, 0));
        Assert.Equal(true, EditorHoverHelper.ContainsPosition(multiLine, 3, 1));
        Assert.Equal(false, EditorHoverHelper.ContainsPosition(multiLine, 3, 2));

        var singlePoint = new LspRange(new LspPosition(4, 3), new LspPosition(4, 3));
        Assert.Equal(true, EditorHoverHelper.ContainsPosition(singlePoint, 4, 3));
        Assert.Equal(false, EditorHoverHelper.ContainsPosition(singlePoint, 4, 4));
    }
}
