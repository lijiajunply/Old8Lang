using System.Text;

namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// 行注释 / 取消行注释操作的结果。
/// </summary>
/// <param name="Text">操作后的整篇文档文本；无变化时与输入文本完全相同。</param>
/// <param name="AnchorOffset">
/// 映射后的选区锚点偏移（UTF-16 码元，与 <see cref="string"/> 索引一致），已夹紧到 <c>[0, Text.Length]</c>。
/// </param>
/// <param name="ActiveOffset">
/// 映射后的选区活动点偏移（UTF-16 码元），已夹紧到 <c>[0, Text.Length]</c>；
/// 与 <see cref="AnchorOffset"/> 的先后关系与操作前一致，用于保留选区方向。
/// </param>
/// <param name="Changed">是否实际修改了文本。为 <c>false</c> 时 <see cref="Text"/> 等于输入文本。</param>
public sealed record LineCommentEditResult(
    string Text,
    int AnchorOffset,
    int ActiveOffset,
    bool Changed);

/// <summary>
/// 在整篇文档文本上执行行注释（<see cref="Comment"/>）与取消行注释（<see cref="Uncomment"/>）的纯逻辑操作。
/// <para>
/// 与桌面 IDE 现有的单行切换逻辑不同，本类提供两个独立操作，支持多行选区，且不依赖任何编辑器控件或 Avalonia 类型。
/// 调用方负责把返回文本与映射后的偏移一次性写回文档（整次操作对应一次撤销）。
/// </para>
/// <para>
/// 选区语义：
/// <list type="bullet">
/// <item><description>
/// 输入 <c>anchorOffset</c> 与 <c>activeOffset</c> 表示选区的两个端点，顺序表达选区方向（<c>anchor</c> 可以大于 <c>active</c>）。
/// 非法（越界或为负）偏移会先夹紧到 <c>[0, text.Length]</c>。
/// </description></item>
/// <item><description>
/// 选区为空（<c>anchor == active</c>）时只作用于光标所在行；文本末尾的光标归属最后一行
/// （若文本以换行结尾，则归属末尾的空行）。
/// </description></item>
/// <item><description>
/// 选区非空时作用于 <c>start</c>（两端较小值）到 <c>end - 1</c>（两端较大值减一）所覆盖的整行。
/// 因此当选区末端恰好位于下一行首列（即选中的最后一个字符是上一行的换行符）时，下一行不会被包含。
/// </description></item>
/// <item><description>
/// 仅包含空白字符的行（空行或仅含空格、制表符等的行，不含换行符）会被跳过，既不添加也不移除注释。
/// 缩进按行首连续的空白字符（<see cref="char.IsWhiteSpace(char)"/>）计算。
/// </description></item>
/// </list>
/// </para>
/// <para>
/// 注释规则：
/// <list type="bullet">
/// <item><description><see cref="Comment"/> 在每行缩进之后插入一层 <c>"// "</c>。</description></item>
/// <item><description>
/// <see cref="Uncomment"/> 在每行缩进之后检查已有的 <c>"//"</c>：若 <c>"//"</c> 后紧跟一个半角空格，
/// 则连同该空格移除 3 个字符；否则只移除 2 个字符。缩进之后不是 <c>"//"</c> 的行保持不变
/// （行内出现的 <c>"//"</c> 不会被当作行首注释处理）。
/// </description></item>
/// </list>
/// </para>
/// <para>
/// 偏移映射规则：端点跟随原文本位置移动。位于插入点及其之后的端点后移插入长度；
/// 位于被删除片段内部的端点收拢到片段起点；其余端点不变。两端使用同一单调映射，故选区方向保持
/// （仅当两端都落入同一被删除片段时才会收拢到同一点）。文本的原始换行符（<c>\r\n</c>、<c>\n</c>、<c>\r</c>）保持不变。
/// </para>
/// </summary>
public static class LineCommentOperations
{
    private const string CommentMarker = "//";
    private const string CommentPrefix = "// ";

    /// <summary>
    /// 对选区覆盖的整行添加一层行注释：在每行缩进之后插入 <c>"// "</c>，跳过空白行。
    /// </summary>
    /// <param name="text">整篇文档文本，不能为 <c>null</c>。</param>
    /// <param name="anchorOffset">选区锚点偏移（UTF-16 码元）；越界时夹紧到文档范围。</param>
    /// <param name="activeOffset">选区活动点偏移（UTF-16 码元）；越界时夹紧到文档范围。</param>
    /// <returns>
    /// 新文本、映射后的锚点与活动点偏移以及 <see cref="LineCommentEditResult.Changed"/> 标志；
    /// 没有可修改的行时原样返回文本与（夹紧后的）偏移，且 <c>Changed</c> 为 <c>false</c>。
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> 为 <c>null</c>。</exception>
    public static LineCommentEditResult Comment(string text, int anchorOffset, int activeOffset)
    {
        ArgumentNullException.ThrowIfNull(text);

        var (anchor, active) = ClampSelection(text, anchorOffset, activeOffset);
        var lines = SplitLines(text);
        var (firstLine, lastLine) = ResolveAffectedLineRange(lines, anchor, active);

        var edits = new List<TextEdit>();
        for (var lineIndex = firstLine; lineIndex <= lastLine; lineIndex++)
        {
            var line = lines[lineIndex];
            if (IsBlankLine(text, line))
            {
                continue;
            }

            var indent = GetIndentLength(text, line);
            edits.Add(new TextEdit(line.Start + indent, 0, CommentPrefix));
        }

        return Apply(text, edits, anchor, active);
    }

    /// <summary>
    /// 对选区覆盖的整行取消一层行注释：移除每行缩进之后的一层 <c>"//"</c>，
    /// 若 <c>"//"</c> 后紧跟一个半角空格则连同该空格移除（共 3 个字符），否则移除 2 个字符。
    /// 跳过空白行，缩进之后没有 <c>"//"</c> 的行保持不变。
    /// </summary>
    /// <param name="text">整篇文档文本，不能为 <c>null</c>。</param>
    /// <param name="anchorOffset">选区锚点偏移（UTF-16 码元）；越界时夹紧到文档范围。</param>
    /// <param name="activeOffset">选区活动点偏移（UTF-16 码元）；越界时夹紧到文档范围。</param>
    /// <returns>
    /// 新文本、映射后的锚点与活动点偏移以及 <see cref="LineCommentEditResult.Changed"/> 标志；
    /// 没有行带有可移除的行首注释时原样返回文本与（夹紧后的）偏移，且 <c>Changed</c> 为 <c>false</c>。
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> 为 <c>null</c>。</exception>
    public static LineCommentEditResult Uncomment(string text, int anchorOffset, int activeOffset)
    {
        ArgumentNullException.ThrowIfNull(text);

        var (anchor, active) = ClampSelection(text, anchorOffset, activeOffset);
        var lines = SplitLines(text);
        var (firstLine, lastLine) = ResolveAffectedLineRange(lines, anchor, active);

        var edits = new List<TextEdit>();
        for (var lineIndex = firstLine; lineIndex <= lastLine; lineIndex++)
        {
            var line = lines[lineIndex];
            if (IsBlankLine(text, line))
            {
                continue;
            }

            var indent = GetIndentLength(text, line);
            if (line.ContentLength - indent < CommentMarker.Length)
            {
                continue;
            }

            var markerPosition = line.Start + indent;
            if (text[markerPosition] != CommentMarker[0] || text[markerPosition + 1] != CommentMarker[1])
            {
                continue;
            }

            var removeLength =
                indent + CommentMarker.Length < line.ContentLength &&
                text[markerPosition + CommentMarker.Length] == ' '
                    ? CommentMarker.Length + 1
                    : CommentMarker.Length;
            edits.Add(new TextEdit(markerPosition, removeLength, ""));
        }

        return Apply(text, edits, anchor, active);
    }

    private static (int Anchor, int Active) ClampSelection(string text, int anchorOffset, int activeOffset) =>
        (Math.Clamp(anchorOffset, 0, text.Length), Math.Clamp(activeOffset, 0, text.Length));

    private static (int First, int Last) ResolveAffectedLineRange(
        IReadOnlyList<LineInfo> lines,
        int anchor,
        int active)
    {
        var start = Math.Min(anchor, active);
        var end = Math.Max(anchor, active);
        if (start == end)
        {
            var lineIndex = FindLineIndex(lines, start);
            return (lineIndex, lineIndex);
        }

        return (FindLineIndex(lines, start), FindLineIndex(lines, end - 1));
    }

    private static LineCommentEditResult Apply(
        string text,
        IReadOnlyList<TextEdit> edits,
        int anchor,
        int active)
    {
        if (edits.Count == 0)
        {
            return new LineCommentEditResult(text, anchor, active, false);
        }

        var builder = new StringBuilder(text.Length + edits.Count * CommentPrefix.Length);
        var cursor = 0;
        foreach (var edit in edits)
        {
            builder.Append(text, cursor, edit.Position - cursor);
            if (edit.InsertText.Length > 0)
            {
                builder.Append(edit.InsertText);
            }

            cursor = edit.Position + edit.RemoveLength;
        }

        builder.Append(text, cursor, text.Length - cursor);

        return new LineCommentEditResult(
            builder.ToString(),
            MapOffset(anchor, edits),
            MapOffset(active, edits),
            true);
    }

    /// <summary>
    /// 把原文本中的偏移映射到修改后的文本。编辑按位置升序排列且互不重叠。
    /// </summary>
    private static int MapOffset(int offset, IReadOnlyList<TextEdit> edits)
    {
        var delta = 0;
        foreach (var edit in edits)
        {
            // 该编辑位于端点之后，后续编辑也都在其后。
            if (offset < edit.Position)
            {
                break;
            }

            // 端点落入被删除片段内部（不含片段起点）时收拢到片段起点在结果文本中的位置。
            if (edit.RemoveLength > 0 && offset < edit.Position + edit.RemoveLength)
            {
                return edit.Position + delta;
            }

            delta += edit.InsertText.Length - edit.RemoveLength;
        }

        return offset + delta;
    }

    private static bool IsBlankLine(string text, LineInfo line)
    {
        for (var i = 0; i < line.ContentLength; i++)
        {
            if (!char.IsWhiteSpace(text[line.Start + i]))
            {
                return false;
            }
        }

        return true;
    }

    private static int GetIndentLength(string text, LineInfo line)
    {
        var indent = 0;
        while (indent < line.ContentLength && char.IsWhiteSpace(text[line.Start + indent]))
        {
            indent++;
        }

        return indent;
    }

    /// <summary>
    /// 把文档拆成行，记录每行内容起点、内容长度（不含换行）与换行长度。
    /// 若文本以换行结尾，追加一个起点等于文本长度的末尾空行，使文档末尾的光标归属该空行。
    /// </summary>
    private static List<LineInfo> SplitLines(string text)
    {
        var lines = new List<LineInfo>();
        var position = 0;
        while (true)
        {
            var lineStart = position;
            while (position < text.Length && text[position] != '\r' && text[position] != '\n')
            {
                position++;
            }

            var contentEnd = position;
            var breakLength = 0;
            if (position < text.Length)
            {
                if (text[position] == '\r' && position + 1 < text.Length && text[position + 1] == '\n')
                {
                    breakLength = 2;
                }
                else
                {
                    breakLength = 1;
                }

                position += breakLength;
            }

            lines.Add(new LineInfo(lineStart, contentEnd - lineStart, breakLength));
            if (position >= text.Length)
            {
                if (breakLength > 0)
                {
                    lines.Add(new LineInfo(text.Length, 0, 0));
                }

                break;
            }
        }

        return lines;
    }

    /// <summary>
    /// 查找包含给定偏移的行：满足 <c>line.Start &lt;= offset</c> 的最后一行。
    /// 换行符归属其所在行；下一行首列归属下一行。
    /// </summary>
    private static int FindLineIndex(IReadOnlyList<LineInfo> lines, int offset)
    {
        var low = 0;
        var high = lines.Count - 1;
        var result = 0;
        while (low <= high)
        {
            var middle = low + ((high - low) >> 1);
            if (lines[middle].Start <= offset)
            {
                result = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return result;
    }

    private readonly record struct LineInfo(int Start, int ContentLength, int BreakLength);

    private readonly record struct TextEdit(int Position, int RemoveLength, string InsertText)
    {
        public int InsertLength => InsertText.Length;
    }
}
