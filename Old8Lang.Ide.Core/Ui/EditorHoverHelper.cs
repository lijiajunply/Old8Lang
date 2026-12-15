using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// 编辑器悬浮提示的范围解析与命中判定，用于避免鼠标在同一符号内微动时反复关闭并重开悬浮框。
/// </summary>
public static class EditorHoverHelper
{
    public static LspDiagnostic? DiagnosticAt(IEnumerable<LspDiagnostic> diagnostics, int line, int column)
        => diagnostics.Where(d => ContainsPosition(d.Range, line, column))
            .OrderBy(d => d.Severity ?? 1).FirstOrDefault();


    /// <summary>
    /// 解析本次悬浮的有效范围（0-based 行列，End 为开区间）。
    /// 优先采用 LSP 返回且包含光标位置的 Range；否则回退到光标所在标识符的词边界。
    /// </summary>
    public static LspRange? ResolveEffectiveRange(LspRange? lspRange, string? lineText, int line0, int character0)
    {
        if (lspRange is not null && ContainsPosition(lspRange, line0, character0))
        {
            return lspRange;
        }

        return TryGetIdentifierRange(lineText, line0, character0);
    }

    /// <summary>
    /// 判断 0-based 位置是否位于给定 Range 内（Start 含、End 不含；单点 Range 仅匹配该点）。
    /// </summary>
    public static bool ContainsPosition(LspRange? range, int line0, int character0)
    {
        if (range is null) return false;
        if (line0 < range.Start.Line || line0 > range.End.Line) return false;
        if (line0 == range.Start.Line && character0 < range.Start.Character) return false;

        if (range.Start.Line == range.End.Line && range.Start.Character == range.End.Character)
        {
            return line0 == range.Start.Line && character0 == range.Start.Character;
        }

        if (line0 == range.End.Line && character0 >= range.End.Character) return false;
        return true;
    }

    /// <summary>
    /// 提取单行文本中指定 0-based 列所在的标识符范围（字母/数字/下划线）。
    /// </summary>
    public static LspRange? TryGetIdentifierRange(string? lineText, int line0, int character0)
    {
        if (string.IsNullOrEmpty(lineText) || line0 < 0 || character0 < 0 || character0 >= lineText.Length)
        {
            return null;
        }

        if (!IsIdentifierChar(lineText[character0]))
        {
            return null;
        }

        var start = character0;
        while (start > 0 && IsIdentifierChar(lineText[start - 1]))
        {
            start--;
        }

        var end = character0 + 1;
        while (end < lineText.Length && IsIdentifierChar(lineText[end]))
        {
            end++;
        }

        return new LspRange(new LspPosition(line0, start), new LspPosition(line0, end));
    }

    private static bool IsIdentifierChar(char ch) => char.IsLetterOrDigit(ch) || ch == '_';
}
