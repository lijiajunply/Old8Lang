using System.Text;

namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// 供表单差异预览使用的轻量逐行差异（LCS），调用方负责先把敏感值脱敏。
/// 超过行数上限时退化为“内容不同”提示，避免大文件卡顿。
/// </summary>
public static class SimpleLineDiff
{
    private const int MaxLines = 1500;

    public static string Build(string? oldText, string newText)
    {
        var oldLines = SplitLines(oldText ?? "");
        var newLines = SplitLines(newText);
        if (oldLines.Length > MaxLines || newLines.Length > MaxLines)
        {
            return string.Equals(oldText, newText, StringComparison.Ordinal)
                ? "无差异"
                : "内容不同（文件过大，已跳过逐行比较）";
        }

        var table = new int[oldLines.Length + 1, newLines.Length + 1];
        for (var i = oldLines.Length - 1; i >= 0; i--)
        {
            for (var j = newLines.Length - 1; j >= 0; j--)
            {
                table[i, j] = oldLines[i] == newLines[j]
                    ? table[i + 1, j + 1] + 1
                    : Math.Max(table[i + 1, j], table[i, j + 1]);
            }
        }

        var sb = new StringBuilder();
        int x = 0, y = 0;
        while (x < oldLines.Length && y < newLines.Length)
        {
            if (oldLines[x] == newLines[y])
            {
                sb.Append("  ").Append(oldLines[x]).Append('\n');
                x++;
                y++;
            }
            else if (table[x + 1, y] >= table[x, y + 1])
            {
                sb.Append("- ").Append(oldLines[x]).Append('\n');
                x++;
            }
            else
            {
                sb.Append("+ ").Append(newLines[y]).Append('\n');
                y++;
            }
        }

        while (x < oldLines.Length) sb.Append("- ").Append(oldLines[x++]).Append('\n');
        while (y < newLines.Length) sb.Append("+ ").Append(newLines[y++]).Append('\n');

        var hasChange = false;
        foreach (var line in sb.ToString().Split('\n'))
        {
            if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("+ ", StringComparison.Ordinal))
            {
                hasChange = true;
                break;
            }
        }

        return hasChange ? sb.ToString().TrimEnd('\n') : "无差异";
    }

    private static string[] SplitLines(string text)
        => text.Replace("\r\n", "\n").Split('\n');
}
