using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Xunit.Abstractions;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.Tests.LanguageServer.Services;

public class FormattingServiceTests(ITestOutputHelper testOutputHelper)
{
    private static readonly FormattingOptions Spaces4 = new() { TabSize = 4, InsertSpaces = true };

    private static int GetOffset(string text, Position position)
    {
        var line = (int)position.Line;
        var character = (int)position.Character;
        if (line < 0 || character < 0)
        {
            throw new InvalidOperationException($"无效位置 {position}");
        }

        var index = 0;
        var currentLine = 0;
        while (currentLine < line)
        {
            if (index >= text.Length)
            {
                throw new InvalidOperationException($"行越界 {position}");
            }

            var c = text[index];
            if (c == '\r')
            {
                index += index + 1 < text.Length && text[index + 1] == '\n' ? 2 : 1;
                currentLine++;
            }
            else if (c == '\n')
            {
                index++;
                currentLine++;
            }
            else
            {
                index++;
            }
        }

        var lineEnd = index;
        while (lineEnd < text.Length && text[lineEnd] != '\r' && text[lineEnd] != '\n')
        {
            lineEnd++;
        }

        if (index + character > lineEnd)
        {
            throw new InvalidOperationException($"列越界 {position}，行尾 {lineEnd - index}");
        }

        return index + character;
    }

    private static string Apply(string content, IReadOnlyList<TextEdit> edits)
    {
        var mapped = edits.Select(edit => (
                Start: GetOffset(content, edit.Range.Start),
                End: GetOffset(content, edit.Range.End),
                edit.NewText))
            .OrderByDescending(item => item.Start)
            .ToList();

        var result = content;
        var lastStart = int.MaxValue;
        foreach (var item in mapped)
        {
            if (item.End > lastStart)
            {
                throw new InvalidOperationException("编辑范围重叠");
            }

            result = result[..item.Start] + item.NewText + result[item.End..];
            lastStart = item.Start;
        }

        return result;
    }

    private static string Format(string content, FormattingOptions? options = null)
        => Apply(content, new FormattingService().FormatDocument(content, options ?? Spaces4));

    [Fact]
    public void EmptyText_ReturnsNoEdits()
    {
        Assert.Empty(new FormattingService().FormatDocument("", Spaces4));
    }

    [Fact]
    public void SingleIndentedFreeLine_ReturnsNoEdits()
    {
        Assert.Empty(new FormattingService().FormatDocument("x <- 1", Spaces4));
        Assert.Empty(new FormattingService().FormatDocument("x <- 1\n", Spaces4));
        Assert.Empty(new FormattingService().FormatDocument("x <- 1\r\n", Spaces4));
    }

    [Fact]
    public void HeaderTrailingComment_IndentsNextLineOnlyAndKeepsLegalEof()
    {
        const string code = "func f() -> void { // note\nPrintLine(1)\n}";
        var service = new FormattingService();
        var edits = service.FormatDocument(code, Spaces4);

        var edit = Assert.Single(edits);
        Assert.Equal(new Position(1, 0), edit.Range.Start);
        Assert.Equal(new Position(1, 0), edit.Range.End);
        Assert.Equal("    ", edit.NewText);

        var formatted = Apply(code, edits);
        Assert.Equal("func f() -> void { // note\n    PrintLine(1)\n}", formatted);
        Assert.Empty(service.FormatDocument(formatted, Spaces4));
    }

    [Fact]
    public void NestedBlocks_IndentByDepthAndOutdentLeadingClosers()
    {
        const string code = "func outer() -> void {\nif true {\na <- 10\n} else {\nb <- 20\n}\n}\n";
        var edits = new FormattingService().FormatDocument(code, Spaces4);
        var formatted = Apply(code, edits);
        const string expected =
            "func outer() -> void {\n" +
            "    if true {\n" +
            "        a <- 10\n" +
            "    } else {\n" +
            "        b <- 20\n" +
            "    }\n" +
            "}\n";
        Assert.Equal(expected, formatted);

        // 每一行都在合法 UTF-16 位置，二次格式化零差异
        Assert.Empty(new FormattingService().FormatDocument(formatted, Spaces4));
        foreach (var edit in edits)
        {
            Assert.True(GetOffset(code, edit.Range.Start) <= code.Length);
            Assert.True(GetOffset(code, edit.Range.End) <= code.Length);
        }
    }

    [Fact]
    public void TabsOption_UsesTabs()
    {
        const string code = "func f() -> void {\na <- 1\n}\n";
        var options = new FormattingOptions { TabSize = 4, InsertSpaces = false };
        Assert.Equal("func f() -> void {\n\ta <- 1\n}\n", Format(code, options));
    }

    [Theory]
    [InlineData(2, "  ")]
    [InlineData(4, "    ")]
    [InlineData(8, "        ")]
    public void TabSize_ControlsIndentWidth(int tabSize, string indent)
    {
        const string code = "func f() -> void {\na <- 1\n}\n";
        var options = new FormattingOptions { TabSize = tabSize, InsertSpaces = true };
        Assert.Equal($"func f() -> void {{\n{indent}a <- 1\n}}\n", Format(code, options));
    }

    [Fact]
    public void CrlfAndFinalNewline_ArePreserved()
    {
        const string code = "func f() -> void {\r\nPrintLine(1)\r\n}\r\n";
        var formatted = Format(code, Spaces4);
        Assert.Equal("func f() -> void {\r\n    PrintLine(1)\r\n}\r\n", formatted);
        Assert.Empty(new FormattingService().FormatDocument(formatted, Spaces4));
    }

    [Fact]
    public void MixedLineEndings_ArePreservedPerLine()
    {
        const string code = "func f() -> void {\r\nPrintLine(1)\nPrintLine(2)\r\n}\n";
        var formatted = Format(code, Spaces4);
        Assert.Equal("func f() -> void {\r\n    PrintLine(1)\n    PrintLine(2)\r\n}\n", formatted);
    }

    [Fact]
    public void StringBracesAndComments_AreProtectedAndPreserved()
    {
        const string code =
            "func f() -> void {\n" +
            "message <- \"{ not a brace }\" // } trailing\n" +
            "PrintLine(message)\n" +
            "}\n";
        var formatted = Format(code, Spaces4);
        Assert.Equal(
            "func f() -> void {\n" +
            "    message <- \"{ not a brace }\" // } trailing\n" +
            "    PrintLine(message)\n" +
            "}\n",
            formatted);
        Assert.Empty(new FormattingService().FormatDocument(formatted, Spaces4));
    }

    [Fact]
    public void BlockCommentContents_DoNotAffectDepthOrGetModified()
    {
        const string code =
            "func f() -> void {\n" +
            "/*\n" +
            "{\n" +
            "  keep this exactly\n" +
            "*/\n" +
            "PrintLine(1)\n" +
            "}\n";
        var formatted = Format(code, Spaces4);
        Assert.Contains("  keep this exactly", formatted);
        Assert.Equal(1, CountOccurrences(formatted, "  keep this exactly"));
        Assert.EndsWith("    PrintLine(1)\n}\n", formatted);
        Assert.Empty(new FormattingService().FormatDocument(formatted, Spaces4));
    }

    [Fact]
    public void MultilineString_LeadingWhitespaceIsNotChangedInside()
    {
        const string code =
            "func f() -> void {\n" +
            "text <- \"line one\n" +
            "   line two  \n" +
            "line three\"\n" +
            "PrintLine(text)\n" +
            "}\n";
        var formatted = Format(code, Spaces4);
        Assert.Contains("   line two  \nline three\"", formatted);
        Assert.Contains("    PrintLine(text)\n", formatted);
    }

    [Fact]
    public void PreprocessorLines_AreProtected()
    {
        const string code = "#if DEBUG\nfunc f() -> void {\na <- 1\n}\n#endif\n";
        var formatted = Format(code, Spaces4);
        Assert.StartsWith("#if DEBUG\nfunc f() -> void {\n    a <- 1\n}\n#endif\n", formatted);
    }

    [Fact]
    public void UnreliableRegions_ReturnNoEdits()
    {
        var service = new FormattingService();
        Assert.Empty(service.FormatDocument("func f() -> void {\na <- \"unterminated\n}\n", Spaces4));
        Assert.Empty(service.FormatDocument("func f() -> void {\n/* unterminated\na <- 1\n}\n", Spaces4));
        Assert.Empty(service.FormatDocument("func f() -> void {\n}\n}\n", Spaces4));
        Assert.Empty(service.FormatDocument("a <- 'x\n", Spaces4));
    }

    [Fact]
    public void ProxyPairAndCjkPositions_UseUtf16Offsets()
    {
        const string code = "func f() -> void {\nname <- \"😀汉字\"\nPrintLine(name)\n}\n";
        var formatted = Format(code, Spaces4);
        Assert.Equal("func f() -> void {\n    name <- \"😀汉字\"\n    PrintLine(name)\n}\n", formatted);
        Assert.Empty(new FormattingService().FormatDocument(formatted, Spaces4));
    }

    [Fact]
    public void RangeFormatting_EmptySelectionReturnsNoEdits()
    {
        const string code = "func f() -> void {\na <- 1\nb <- 2\n}\n";
        var service = new FormattingService();
        Assert.Empty(service.FormatRange(code, new Range(new Position(1, 2), new Position(1, 2)), Spaces4));
    }

    [Fact]
    public void RangeFormatting_EndCharacterZeroExcludesLastLine()
    {
        const string code = "func f() -> void {\na <- 1\nb <- 2\n}\n";
        var service = new FormattingService();
        var edits = service.FormatRange(code, new Range(new Position(1, 0), new Position(2, 0)), Spaces4);
        Assert.All(edits, edit => Assert.Equal(1, edit.Range.Start.Line));
        var edit = Assert.Single(edits);
        Assert.Equal("    ", edit.NewText);
    }

    [Fact]
    public void RangeFormatting_OnlySelectedLinesChanged()
    {
        const string code = "func f() -> void {\na <- 1\nb <- 2\nc <- 3\n}\n";
        var service = new FormattingService();
        var edits = service.FormatRange(code, new Range(new Position(1, 0), new Position(2, 5)), Spaces4);
        Assert.Equal(2, edits.Count);
        Assert.Equal(new[] { 1, 2 }, edits.Select(edit => (int)edit.Range.Start.Line).ToArray());
        var updated = Apply(code, edits);
        Assert.Equal("func f() -> void {\n    a <- 1\n    b <- 2\nc <- 3\n}\n", updated);
    }

    [Fact]
    public void Formatting_ValidatesEditsStayWithinDocumentBounds()
    {
        const string code = "func f() -> void {\nPrintLine(1)\n}";
        var edits = new FormattingService().FormatDocument(code, Spaces4);
        Assert.NotEmpty(edits);
        foreach (var edit in edits)
        {
            var start = GetOffset(code, edit.Range.Start);
            var end = GetOffset(code, edit.Range.End);
            Assert.InRange(start, 0, code.Length);
            Assert.InRange(end, start, code.Length);
        }

        testOutputHelper.WriteLine($"Proxy-covered document length={code.Length}");
    }

    [Fact]
    public void MultilineDotChain_ContinuationLinesIndentOneLevelAndAreIdempotent()
    {
        const string code =
            "func main() -> void {\n" +
            "x <- values\n" +
            ".AsLazy()\n" +
            ".Where(f)\n" +
            "// note\n" +
            ".Select(g)\n" +
            ".ToList()\n" +
            "}\n";
        var service = new FormattingService();
        var formatted = Format(code);
        const string expected =
            "func main() -> void {\n" +
            "    x <- values\n" +
            "        .AsLazy()\n" +
            "        .Where(f)\n" +
            "    // note\n" +
            "        .Select(g)\n" +
            "        .ToList()\n" +
            "}\n";
        Assert.Equal(expected, formatted);
        Assert.Empty(service.FormatDocument(formatted, Spaces4));
    }

    [Fact]
    public void ChainContinuation_DoesNotCatchNumericOrNonChainLines()
    {
        const string code =
            "func main() -> void {\n" +
            "x <- .5\n" +
            "y <- 1\n" +
            "}\n";
        var formatted = Format(code);
        const string expected =
            "func main() -> void {\n" +
            "    x <- .5\n" +
            "    y <- 1\n" +
            "}\n";
        Assert.Equal(expected, formatted);
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
