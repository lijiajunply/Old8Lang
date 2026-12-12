using System.Text;

namespace Old8Lang.Tests.Shared.Diagnostics;

/// <summary>逐行差异展示，保留原始内容与行尾信息。</summary>
public static class OutputDiff
{
    public static string Describe(string expected, string actual, string label = "output")
    {
        if (string.Equals(expected, actual, StringComparison.Ordinal))
            return $"{label}: identical ({expected.Length} chars)";

        var builder = new StringBuilder();
        builder.AppendLine($"{label} mismatch: expected {expected.Length} chars, actual {actual.Length} chars");
        var expectedLines = SplitKeepEnds(expected);
        var actualLines = SplitKeepEnds(actual);
        var count = Math.Max(expectedLines.Count, actualLines.Count);
        for (var i = 0; i < count; i++)
        {
            var exp = i < expectedLines.Count ? expectedLines[i] : "<missing>";
            var act = i < actualLines.Count ? actualLines[i] : "<missing>";
            if (string.Equals(exp, act, StringComparison.Ordinal)) continue;
            builder.AppendLine($"  line {i + 1}: expected={Escape(exp)} actual={Escape(act)}");
        }

        return builder.ToString();
    }

    private static List<string> SplitKeepEnds(string text)
    {
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n') continue;
            lines.Add(text[start..(i + 1)]);
            start = i + 1;
        }

        if (start < text.Length) lines.Add(text[start..]);
        return lines;
    }

    private static string Escape(string line) =>
        line.Replace("\r", "\\r").Replace("\n", "\\n");
}
