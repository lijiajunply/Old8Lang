using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Tests.Integration.Ide;

/// <summary>
/// Visual Studio 快捷键方案中“编辑辅助 / 转到行 / 诊断导航”纯逻辑的单元测试。
/// 覆盖多行注释、取消注释、选区偏移映射、诊断首末回绕与转到行解析。
/// </summary>
public class IdeShortcutEditingSupportTests
{
    // ---------- 行注释操作 ----------

    [Fact]
    public void Comment_IndentedLines_InsertsAfterIndent_AndSkipsBlankLines()
    {
        const string text = "  a\n\n\tb";

        var result = LineCommentOperations.Comment(text, 0, text.Length);

        Assert.True(result.Changed);
        Assert.Equal("  // a\n\n\t// b", result.Text);
        Assert.Equal(0, result.AnchorOffset);
        Assert.Equal(13, result.ActiveOffset);
    }

    [Fact]
    public void Comment_BackwardSelection_PreservesDirection_AndCommentsCoveredLines()
    {
        const string text = "a\n  b\nc";

        // 反向选区：anchor 在文档末尾，active 在第二行行首。
        var result = LineCommentOperations.Comment(text, 7, 2);

        Assert.True(result.Changed);
        Assert.Equal("a\n  // b\n// c", result.Text);
        Assert.Equal(13, result.AnchorOffset);
        Assert.Equal(2, result.ActiveOffset);
        Assert.True(result.AnchorOffset > result.ActiveOffset);
    }

    [Fact]
    public void Comment_SingleLineCaret_InsertsAfterIndent_AndMapsSameTextPosition()
    {
        const string text = "  value = 1";

        // 空选区：光标在“va”之后、“l”之前。
        var result = LineCommentOperations.Comment(text, 4, 4);

        Assert.True(result.Changed);
        Assert.Equal("  // value = 1", result.Text);
        Assert.Equal(7, result.AnchorOffset);
        Assert.Equal(7, result.ActiveOffset);
    }

    [Fact]
    public void Comment_SelectionEndingAtNextLineStart_ExcludesThatLine()
    {
        const string text = "a\nb\nc";

        // 选区覆盖“a”及其换行符，末端正好位于第二行首列。
        var result = LineCommentOperations.Comment(text, 0, 2);

        Assert.True(result.Changed);
        Assert.Equal("// a\nb\nc", result.Text);
        Assert.Equal(3, result.AnchorOffset);
        Assert.Equal(5, result.ActiveOffset);
    }

    [Fact]
    public void Comment_PreservesOriginalCrlfAndMixedLineEndings()
    {
        const string crlfText = "a\r\nb\r\n";
        var crlf = LineCommentOperations.Comment(crlfText, 0, crlfText.Length);

        Assert.True(crlf.Changed);
        Assert.Equal("// a\r\n// b\r\n", crlf.Text);
        Assert.Equal(3, crlf.AnchorOffset);
        Assert.Equal(12, crlf.ActiveOffset);
        Assert.DoesNotContain("\n", crlf.Text.Replace("\r\n", ""));

        const string mixedText = "a\rb\nc\r\nd";
        var mixed = LineCommentOperations.Comment(mixedText, 0, mixedText.Length);

        Assert.True(mixed.Changed);
        Assert.Equal("// a\r// b\n// c\r\n// d", mixed.Text);
    }

    [Fact]
    public void Comment_OnlyBlankLinesOrCaretOnBlankLine_ReturnsUnchanged()
    {
        const string blankLines = "  \n\t\n";
        var allBlank = LineCommentOperations.Comment(blankLines, 0, blankLines.Length);

        Assert.False(allBlank.Changed);
        Assert.Equal(blankLines, allBlank.Text);
        Assert.Equal(0, allBlank.AnchorOffset);
        Assert.Equal(blankLines.Length, allBlank.ActiveOffset);

        const string caretOnBlank = "a\n  \nb";
        var caret = LineCommentOperations.Comment(caretOnBlank, 3, 3);

        Assert.False(caret.Changed);
        Assert.Equal(caretOnBlank, caret.Text);
        Assert.Equal(3, caret.AnchorOffset);
        Assert.Equal(3, caret.ActiveOffset);
    }

    [Fact]
    public void Comment_ThenUncomment_RoundTripsLinesInOneOperationEach()
    {
        const string text = "  a\n\n    b\nc";

        var commented = LineCommentOperations.Comment(text, 0, text.Length);
        Assert.True(commented.Changed);
        Assert.Equal("  // a\n\n    // b\n// c", commented.Text);

        var restored = LineCommentOperations.Uncomment(
            commented.Text,
            commented.AnchorOffset,
            commented.ActiveOffset);
        Assert.True(restored.Changed);
        Assert.Equal(text, restored.Text);
        Assert.Equal(0, restored.AnchorOffset);
        Assert.Equal(text.Length, restored.ActiveOffset);
    }

    [Fact]
    public void Uncomment_RemovesOneLayer_FromSlashSlashAndSlashSlashSlash()
    {
        const string text = "// foo\n// // bar\n//baz\nplain";

        var first = LineCommentOperations.Uncomment(text, 0, text.Length);

        Assert.True(first.Changed);
        Assert.Equal("foo\n// bar\nbaz\nplain", first.Text);
        Assert.Equal(0, first.AnchorOffset);
        Assert.Equal(20, first.ActiveOffset);

        // “// // bar”只取消一层，再次取消才移除第二层。
        var second = LineCommentOperations.Uncomment(first.Text, first.AnchorOffset, first.ActiveOffset);

        Assert.True(second.Changed);
        Assert.Equal("foo\nbar\nbaz\nplain", second.Text);
    }

    [Fact]
    public void Uncomment_RemovesMarkerAfterIndent_AndLeavesLinesWithoutLeadingMarker()
    {
        const string text = "  // x\n\t//y\n  code // tail\nplain";

        var result = LineCommentOperations.Uncomment(text, 0, text.Length);

        Assert.True(result.Changed);
        Assert.Equal("  x\n\ty\n  code // tail\nplain", result.Text);
    }

    [Fact]
    public void Uncomment_LinesWithoutCommentMarker_ReturnsUnchanged()
    {
        const string text = "plain\n  value // tail\n";

        var result = LineCommentOperations.Uncomment(text, 0, text.Length);

        Assert.False(result.Changed);
        Assert.Equal(text, result.Text);
        Assert.Equal(0, result.AnchorOffset);
        Assert.Equal(text.Length, result.ActiveOffset);
    }

    [Fact]
    public void Uncomment_SelectionInsideRemovedMarker_ClampsEndpoint()
    {
        const string text = "// foo";

        // 选区 [1, 4) 横跨被移除的“// ”。
        var result = LineCommentOperations.Uncomment(text, 1, 4);

        Assert.True(result.Changed);
        Assert.Equal("foo", result.Text);
        Assert.Equal(0, result.AnchorOffset);
        Assert.Equal(1, result.ActiveOffset);
    }

    [Fact]
    public void Uncomment_BackwardSelection_PreservesDirection_AndSkipsBlankLines()
    {
        const string text = "// a\n\n// b";

        var result = LineCommentOperations.Uncomment(text, text.Length, 0);

        Assert.True(result.Changed);
        Assert.Equal("a\n\nb", result.Text);
        Assert.Equal(4, result.AnchorOffset);
        Assert.Equal(0, result.ActiveOffset);
        Assert.True(result.AnchorOffset > result.ActiveOffset);
    }

    // ---------- 诊断导航 ----------

    private static DiagnosticLocation MakeLocation(
        string filePath,
        int line,
        int column,
        string title,
        string severity = "错误") =>
        new(filePath, line, column, title, $"{title} 的详细信息", severity);

    [Fact]
    public void DiagnosticNavigation_EmptyOrAllUnlocatable_ReturnsNoTarget()
    {
        var emptyNext = DiagnosticNavigation.Next(new List<DiagnosticLocation>());
        Assert.Equal(-1, emptyNext.Index);
        Assert.Null(emptyNext.Target);
        Assert.False(emptyNext.Wrapped);
        Assert.Equal("没有问题可定位", emptyNext.Message);

        var emptyPrevious = DiagnosticNavigation.Previous(new List<DiagnosticLocation>());
        Assert.Equal(-1, emptyPrevious.Index);
        Assert.Null(emptyPrevious.Target);
        Assert.False(emptyPrevious.Wrapped);
        Assert.Equal("没有问题可定位", emptyPrevious.Message);

        var allUnlocatable = new[]
        {
            MakeLocation("", 1, 1, "无文件"),
            MakeLocation("   ", 2, 1, "空白文件"),
            MakeLocation("/tmp/a.old8", 0, 1, "零行号"),
            MakeLocation("/tmp/a.old8", -3, 1, "负行号")
        };

        Assert.Empty(DiagnosticNavigation.FilterLocatable(allUnlocatable));

        var noTarget = DiagnosticNavigation.Next(allUnlocatable, 0);
        Assert.Equal(-1, noTarget.Index);
        Assert.Null(noTarget.Target);
        Assert.False(noTarget.Wrapped);
        Assert.Equal("没有问题可定位", noTarget.Message);

        var noTargetPrevious = DiagnosticNavigation.Previous(allUnlocatable, 3);
        Assert.Equal(-1, noTargetPrevious.Index);
        Assert.Null(noTargetPrevious.Target);
        Assert.Equal("没有问题可定位", noTargetPrevious.Message);
    }

    [Fact]
    public void DiagnosticNavigation_NextAndPrevious_FollowPanelOrder_AndWrapAtBoundaries()
    {
        var items = new[]
        {
            MakeLocation("/tmp/a.old8", 3, 2, "标题A"),
            MakeLocation("/tmp/a.old8", 7, 1, "标题B"),
            MakeLocation("/tmp/b.old8", 9, 4, "标题C")
        };

        // 非回绕：从首条到下一条。
        var next = DiagnosticNavigation.Next(items, 0);
        Assert.Equal(1, next.Index);
        Assert.Same(items[1], next.Target);
        Assert.False(next.Wrapped);
        Assert.Contains("2/3", next.Message);
        Assert.Contains("标题B", next.Message);

        // 从末尾继续 Next 回绕到首条。
        var nextWrapped = DiagnosticNavigation.Next(items, 2);
        Assert.Equal(0, nextWrapped.Index);
        Assert.Same(items[0], nextWrapped.Target);
        Assert.True(nextWrapped.Wrapped);
        Assert.Contains("回绕", nextWrapped.Message);
        Assert.Contains("末尾", nextWrapped.Message);
        Assert.Contains("1/3", nextWrapped.Message);
        Assert.Contains("标题A", nextWrapped.Message);

        // 非回绕：从末条到上一条。
        var previous = DiagnosticNavigation.Previous(items, 2);
        Assert.Equal(1, previous.Index);
        Assert.Same(items[1], previous.Target);
        Assert.False(previous.Wrapped);
        Assert.Contains("2/3", previous.Message);
        Assert.Contains("标题B", previous.Message);

        // 从首条 Previous 回绕到末条。
        var previousWrapped = DiagnosticNavigation.Previous(items, 0);
        Assert.Equal(2, previousWrapped.Index);
        Assert.Same(items[2], previousWrapped.Target);
        Assert.True(previousWrapped.Wrapped);
        Assert.Contains("回绕", previousWrapped.Message);
        Assert.Contains("开头", previousWrapped.Message);
        Assert.Contains("3/3", previousWrapped.Message);
        Assert.Contains("标题C", previousWrapped.Message);
    }

    [Fact]
    public void DiagnosticNavigation_DefaultIndex_StartsAtFirstForNext_AndLastForPrevious()
    {
        var items = new[]
        {
            MakeLocation("/tmp/a.old8", 2, 1, "标题A"),
            MakeLocation("/tmp/a.old8", 5, 1, "标题B")
        };

        var next = DiagnosticNavigation.Next(items);
        Assert.Equal(0, next.Index);
        Assert.Same(items[0], next.Target);
        Assert.False(next.Wrapped);
        Assert.Contains("1/2", next.Message);
        Assert.Contains("标题A", next.Message);

        var previous = DiagnosticNavigation.Previous(items);
        Assert.Equal(1, previous.Index);
        Assert.Same(items[1], previous.Target);
        Assert.False(previous.Wrapped);
        Assert.Contains("2/2", previous.Message);
        Assert.Contains("标题B", previous.Message);
    }

    [Fact]
    public void DiagnosticNavigation_FilterLocatable_DropsUnlocatableItems()
    {
        var items = new[]
        {
            MakeLocation("", 1, 1, "无文件"),
            MakeLocation("/tmp/a.old8", 0, 1, "零行"),
            MakeLocation("/tmp/a.old8", 3, 2, "标题A"),
            MakeLocation("   ", 5, 1, "空白文件"),
            MakeLocation("/tmp/a.old8", -2, 1, "负行"),
            MakeLocation("/tmp/b.old8", 8, 0, "标题B", "警告")
        };

        var filtered = DiagnosticNavigation.FilterLocatable(items);

        Assert.Equal(2, filtered.Count);
        Assert.Same(items[2], filtered[0]);
        // Column 为 0 表示未知列，不影响可定位性。
        Assert.Same(items[5], filtered[1]);
    }

    [Fact]
    public void DiagnosticNavigation_SkipsUnlocatableItems_AndReportsOriginalPanelIndex()
    {
        var items = new[]
        {
            MakeLocation("", 1, 1, "无文件"),
            MakeLocation("/tmp/a.old8", 4, 1, "标题A"),
            MakeLocation("/tmp/a.old8", 0, 1, "零行"),
            MakeLocation("/tmp/b.old8", 7, 2, "标题B")
        };

        // 尚无当前项：Next 定位首条可定位项，并报告它在原列表中的索引。
        var first = DiagnosticNavigation.Next(items);
        Assert.Equal(1, first.Index);
        Assert.Same(items[1], first.Target);
        Assert.False(first.Wrapped);
        Assert.Contains("2/4", first.Message);
        Assert.Contains("标题A", first.Message);

        // 跳过不可定位项，定位下一条可定位项。
        var second = DiagnosticNavigation.Next(items, first.Index);
        Assert.Equal(3, second.Index);
        Assert.Same(items[3], second.Target);
        Assert.False(second.Wrapped);
        Assert.Contains("4/4", second.Message);
        Assert.Contains("标题B", second.Message);

        // 从末尾继续 Next 回绕到首条可定位项。
        var wrapped = DiagnosticNavigation.Next(items, second.Index);
        Assert.Equal(1, wrapped.Index);
        Assert.Same(items[1], wrapped.Target);
        Assert.True(wrapped.Wrapped);
        Assert.Contains("回绕", wrapped.Message);

        // 从首条可定位项 Previous 回绕到末条可定位项。
        var previousWrapped = DiagnosticNavigation.Previous(items, first.Index);
        Assert.Equal(3, previousWrapped.Index);
        Assert.Same(items[3], previousWrapped.Target);
        Assert.True(previousWrapped.Wrapped);
        Assert.Contains("开头", previousWrapped.Message);

        // 当前索引指向不可定位项时，向后（Next）/向前（Previous）寻找可定位项。
        var nextFromUnlocatable = DiagnosticNavigation.Next(items, 0);
        Assert.Equal(1, nextFromUnlocatable.Index);
        Assert.Same(items[1], nextFromUnlocatable.Target);
        Assert.False(nextFromUnlocatable.Wrapped);

        var previousFromUnlocatable = DiagnosticNavigation.Previous(items, 2);
        Assert.Equal(1, previousFromUnlocatable.Index);
        Assert.Same(items[1], previousFromUnlocatable.Target);
        Assert.False(previousFromUnlocatable.Wrapped);
    }

    // ---------- 转到行 ----------

    [Fact]
    public void GoToLine_EmptyInput_ReturnsError()
    {
        foreach (var input in new string?[] { null, "", "   ", "\t" })
        {
            var result = GoToLineNavigation.Parse(input, 10);

            Assert.Null(result.Line);
            Assert.Null(result.Notice);
            Assert.False(string.IsNullOrWhiteSpace(result.Error));
            Assert.Contains("行号", result.Error);
        }
    }

    [Fact]
    public void GoToLine_NonIntegerInput_ReturnsError()
    {
        foreach (var input in new[] { "abc", "1.5", "1 2", "1a", "一" })
        {
            var result = GoToLineNavigation.Parse(input, 10);

            Assert.Null(result.Line);
            Assert.Null(result.Notice);
            Assert.False(string.IsNullOrWhiteSpace(result.Error));
        }
    }

    [Fact]
    public void GoToLine_ZeroOrNegative_ReturnsError()
    {
        foreach (var input in new[] { "0", "-1", "-10" })
        {
            var result = GoToLineNavigation.Parse(input, 10);

            Assert.Null(result.Line);
            Assert.Null(result.Notice);
            Assert.NotNull(result.Error);
            Assert.Contains("大于 0", result.Error);
        }
    }

    [Fact]
    public void GoToLine_OutOfRange_ReturnsErrorContainingRange()
    {
        var result = GoToLineNavigation.Parse("11", 10);

        Assert.Null(result.Line);
        Assert.Null(result.Notice);
        Assert.NotNull(result.Error);
        Assert.Contains("超", result.Error);
        Assert.Contains("1–10", result.Error);

        // 超出 long 范围的正数字串同样按超范围处理。
        var overflow = GoToLineNavigation.Parse("999999999999999999999999999999", 10);
        Assert.Null(overflow.Line);
        Assert.NotNull(overflow.Error);
        Assert.Contains("1–10", overflow.Error);

        var negativeOverflow = GoToLineNavigation.Parse("-999999999999999999999999999999", 10);
        Assert.Null(negativeOverflow.Line);
        Assert.NotNull(negativeOverflow.Error);
        Assert.Contains("大于 0", negativeOverflow.Error);
    }

    [Fact]
    public void GoToLine_FirstAndLastLine_SucceedWithNotice()
    {
        var first = GoToLineNavigation.Parse("1", 10);
        Assert.Equal(1, first.Line);
        Assert.Null(first.Error);
        Assert.NotNull(first.Notice);
        Assert.Contains("1", first.Notice);
        Assert.Contains("跳转", first.Notice);

        var last = GoToLineNavigation.Parse(" 10 ", 10);
        Assert.Equal(10, last.Line);
        Assert.Null(last.Error);
        Assert.NotNull(last.Notice);
        Assert.Contains("10", last.Notice);

        // 单行文档首行即末行。
        var singleLine = GoToLineNavigation.Parse("1", 1);
        Assert.Equal(1, singleLine.Line);
        Assert.Null(singleLine.Error);
        Assert.NotNull(singleLine.Notice);

        // 允许前导正号。
        var withPlus = GoToLineNavigation.Parse("+5", 10);
        Assert.Equal(5, withPlus.Line);
        Assert.Null(withPlus.Error);
        Assert.NotNull(withPlus.Notice);
    }

    [Fact]
    public void GoToLine_DocumentWithNoLines_ReturnsError()
    {
        var zero = GoToLineNavigation.Parse("1", 0);
        Assert.Null(zero.Line);
        Assert.Null(zero.Notice);
        Assert.False(string.IsNullOrWhiteSpace(zero.Error));

        var negative = GoToLineNavigation.Parse("", -3);
        Assert.Null(negative.Line);
        Assert.Null(negative.Notice);
        Assert.False(string.IsNullOrWhiteSpace(negative.Error));
    }
}
