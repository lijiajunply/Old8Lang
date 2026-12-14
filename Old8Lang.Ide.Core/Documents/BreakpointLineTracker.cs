namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// 编辑后调整断点行号：插入/删除只影响断点所在行之后的文本时按行差平移，
/// 删除覆盖断点行时收敛到本次改动的首行。
/// </summary>
public static class BreakpointLineTracker
{
    /// <summary>
    /// 删除跨越多行时，改动区间终点必须覆盖被删掉的旧行；否则被删区间的断点会被当成“改动之后”。
    /// </summary>
    public static int ComputeChangedEndLine(int firstChangedLine, int insertionEndLine, int removedLineCount)
        => Math.Max(insertionEndLine, firstChangedLine + removedLineCount);

    public static int Adjust(
        int breakpointLine,
        int firstChangedLine,
        int changedEndLine,
        int insertedLineCount,
        int removedLineCount,
        bool insertionAtLineStart)
    {
        if (breakpointLine < firstChangedLine)
        {
            return breakpointLine;
        }

        var insertedOnly = insertedLineCount > 0 && removedLineCount == 0;
        if (insertedOnly && insertionAtLineStart)
        {
            return breakpointLine + insertedLineCount;
        }

        if (breakpointLine > changedEndLine)
        {
            return Math.Max(1, breakpointLine + insertedLineCount - removedLineCount);
        }

        if (breakpointLine >= firstChangedLine)
        {
            return firstChangedLine;
        }

        return breakpointLine;
    }
}
