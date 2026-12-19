using System.Text;

namespace Old8Lang.Ide.Core.Lsp;

/// <summary>
/// LSP 零起始 UTF-16 坐标与文本编辑应用工具（支持 CRLF/LF、中文、emoji 代理对）。
/// </summary>
public static class TextEditApplier
{
    public static int GetOffsetFromPosition(string text, int line, int utf16Character)
    {
        if (string.IsNullOrEmpty(text) || line <= 0 && utf16Character <= 0)
        {
            return 0;
        }

        int currentLine = 0;
        int index = 0;
        while (index < text.Length && currentLine < line)
        {
            if (text[index] == '\r')
            {
                if (index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index += 2;
                }
                else
                {
                    index++;
                }
                currentLine++;
            }
            else if (text[index] == '\n')
            {
                index++;
                currentLine++;
            }
            else
            {
                index++;
            }
        }

        // C# string 本身以 UTF-16 码元索引，只需防止越过当前行尾
        int lineEnd = index;
        while (lineEnd < text.Length && text[lineEnd] != '\r' && text[lineEnd] != '\n')
        {
            lineEnd++;
        }

        int target = index + Math.Max(0, utf16Character);
        return Math.Clamp(target, index, lineEnd);
    }

    public static (int Line, int Character) GetPositionFromOffset(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        int line = 0;
        int lineStart = 0;
        for (int i = 0; i < offset; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < offset && text[i + 1] == '\n')
                {
                    i++;
                }
                line++;
                lineStart = i + 1;
            }
            else if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return (line, offset - lineStart);
    }

    /// <summary>
    /// 严格解析 LSP 范围：拒绝越界、反向范围、拆分 CRLF 与代理对。
    /// </summary>
    public static bool TryGetOffsets(
        string text,
        LspRange? range,
        out int start,
        out int end,
        out string? error)
    {
        start = 0;
        end = 0;
        error = null;

        if (range is null || range.Start is null || range.End is null)
        {
            error = "编辑范围缺失。";
            return false;
        }

        if (!TryResolvePosition(text, range.Start, out start, out error) ||
            !TryResolvePosition(text, range.End, out end, out error))
        {
            return false;
        }

        if (start > end)
        {
            error = "编辑范围无效：起点晚于终点。";
            return false;
        }

        return true;
    }

    /// <summary>
    /// 严格校验并应用一组非重叠编辑；遇到越界、反向、重叠或代理对拆分时返回 false 且不产生结果。
    /// </summary>
    public static bool TryApplyEdits(
        string originalText,
        IReadOnlyList<LspTextEdit> edits,
        out string updatedText,
        out string? error)
    {
        updatedText = originalText;
        error = null;

        if (edits.Count == 0)
        {
            return true;
        }

        var resolved = new List<(int Start, int End, string NewText, int Index)>(edits.Count);
        for (var i = 0; i < edits.Count; i++)
        {
            var edit = edits[i];
            if (edit is null)
            {
                error = $"编辑 #{i + 1} 为空。";
                return false;
            }

            if (!TryGetOffsets(originalText, edit.Range, out var start, out var end, out var rangeError))
            {
                error = $"编辑 #{i + 1} 范围无效：{rangeError}";
                return false;
            }

            resolved.Add((start, end, edit.NewText ?? "", i));
        }

        var ordered = resolved
            .OrderBy(item => item.Start)
            .ThenBy(item => item.End)
            .ToList();

        for (var i = 1; i < ordered.Count; i++)
        {
            var previous = ordered[i - 1];
            var current = ordered[i];
            var overlap = previous.End > current.Start;
            var duplicateInsertion = previous.Start == previous.End &&
                                     current.Start == current.End &&
                                     previous.Start == current.Start;
            if (overlap || duplicateInsertion)
            {
                error = $"编辑范围重叠（编辑 #{previous.Index + 1} 与 #{current.Index + 1}）。";
                return false;
            }
        }

        var builder = new StringBuilder(originalText);
        foreach (var item in resolved
                     .OrderByDescending(entry => entry.Start)
                     .ThenByDescending(entry => entry.End))
        {
            builder.Remove(item.Start, item.End - item.Start);
            builder.Insert(item.Start, item.NewText);
        }

        updatedText = builder.ToString();
        return true;
    }

    /// <summary>
    /// 应用一组非重叠 <see cref="LspTextEdit"/>，保证前序编辑不会漂移后续编辑偏移。
    /// 范围非法或重叠时抛出 <see cref="ArgumentException"/>，调用方原有的文档保持不变。
    /// </summary>
    public static string ApplyEdits(string originalText, IReadOnlyList<LspTextEdit> edits)
    {
        if (!TryApplyEdits(originalText, edits, out var updated, out var error))
        {
            throw new ArgumentException(error ?? "编辑范围无效。", nameof(edits));
        }

        return updated;
    }

    /// <summary>
    /// 主补全编辑与附加编辑（如自动导入）合并为一次完整文档替换，并返回应用后的光标偏移。
    /// 任一范围非法、重叠或拆分代理对时返回 false，调用方不得修改文档。
    /// </summary>
    public static bool TryApplyCompletionEdits(
        string originalText,
        int mainStartOffset,
        int mainEndOffset,
        string mainNewText,
        int mainCaretOffsetInNewText,
        IReadOnlyList<LspTextEdit>? additionalEdits,
        out string updatedText,
        out int caretOffset,
        out string? error,
        int trailingRemoval = 0)
    {
        updatedText = originalText;
        caretOffset = mainStartOffset;
        error = null;

        if (mainStartOffset < 0 || mainEndOffset < 0 ||
            mainStartOffset > mainEndOffset || mainEndOffset > originalText.Length)
        {
            error = "主补全范围无效：偏移越界或起止顺序错误。";
            return false;
        }

        if (IsInsideSurrogatePair(originalText, mainStartOffset) ||
            IsInsideSurrogatePair(originalText, mainEndOffset))
        {
            error = "主补全范围切断了代理对字符。";
            return false;
        }

        if (IsCrLfSplit(originalText, mainStartOffset) || IsCrLfSplit(originalText, mainEndOffset))
        {
            error = "主补全范围不能拆分 CRLF 换行符。";
            return false;
        }

        var mainStart = GetPositionFromOffset(originalText, mainStartOffset);
        var mainEnd = GetPositionFromOffset(originalText, mainEndOffset);
        var combined = new List<LspTextEdit>
        {
            new(new LspRange(
                new LspPosition(mainStart.Line, mainStart.Character),
                new LspPosition(mainEnd.Line, mainEnd.Character)),
                mainNewText)
        };

        if (additionalEdits is not null)
        {
            combined.AddRange(additionalEdits);
        }

        if (trailingRemoval > 0)
        {
            var removalEnd = mainEndOffset + trailingRemoval;
            if (removalEnd > originalText.Length ||
                IsInsideSurrogatePair(originalText, mainEndOffset) ||
                IsInsideSurrogatePair(originalText, removalEnd) ||
                IsCrLfSplit(originalText, mainEndOffset) ||
                IsCrLfSplit(originalText, removalEnd))
            {
                error = "补全尾部删除范围无效。";
                return false;
            }

            var removalStart = GetPositionFromOffset(originalText, mainEndOffset);
            var removalStop = GetPositionFromOffset(originalText, removalEnd);
            combined.Add(new LspTextEdit(
                new LspRange(
                    new LspPosition(removalStart.Line, removalStart.Character),
                    new LspPosition(removalStop.Line, removalStop.Character)),
                ""));
        }

        if (!TryApplyEdits(originalText, combined, out updatedText, out error))
        {
            updatedText = originalText;
            error = $"补全编辑校验失败：{error}";
            return false;
        }

        var updatedMainStartOffset = GetUpdatedMainStartOffset(
            originalText,
            mainStartOffset,
            additionalEdits);

        var caretInsideMain = mainCaretOffsetInNewText < 0
            ? mainNewText.Length
            : Math.Clamp(mainCaretOffsetInNewText, 0, mainNewText.Length);
        caretOffset = Math.Clamp(
            updatedMainStartOffset + caretInsideMain,
            0,
            updatedText.Length);
        return true;
    }

    public static int GetUpdatedMainStartOffset(
        string originalText,
        int mainStartOffset,
        IReadOnlyList<LspTextEdit>? additionalEdits)
    {
        var updatedStart = mainStartOffset;
        if (additionalEdits is null)
        {
            return updatedStart;
        }

        foreach (var edit in additionalEdits)
        {
            if (edit is null ||
                !TryGetOffsets(originalText, edit.Range, out var start, out var end, out _))
            {
                continue;
            }

            if (end <= mainStartOffset)
            {
                updatedStart += (edit.NewText ?? "").Length - (end - start);
            }
        }

        return updatedStart;
    }

    private static bool TryResolvePosition(
        string text,
        LspPosition? position,
        out int offset,
        out string? error)
    {
        offset = 0;
        error = null;

        if (position is null || position.Line < 0 || position.Character < 0)
        {
            error = "位置越界（行号或列号为负）。";
            return false;
        }

        var currentLine = 0;
        var index = 0;
        while (currentLine < position.Line)
        {
            if (index >= text.Length)
            {
                error = "位置越界（行号超过文档末尾）。";
                return false;
            }

            if (text[index] == '\r')
            {
                index++;
                if (index < text.Length && text[index] == '\n')
                {
                    index++;
                }
                currentLine++;
            }
            else if (text[index] == '\n')
            {
                index++;
                currentLine++;
            }
            else
            {
                index++;
            }
        }

        var lineStart = index;
        var lineEnd = lineStart;
        while (lineEnd < text.Length && text[lineEnd] != '\r' && text[lineEnd] != '\n')
        {
            lineEnd++;
        }

        if (position.Character > lineEnd - lineStart)
        {
            error = "位置越界（列号超过当前行长度）。";
            return false;
        }

        var target = lineStart + position.Character;
        if (target > lineStart && target < lineEnd &&
            char.IsLowSurrogate(text[target]) && char.IsHighSurrogate(text[target - 1]))
        {
            error = "位置切断了代理对字符。";
            return false;
        }

        offset = target;
        return true;
    }

    private static bool IsInsideSurrogatePair(string text, int offset)
        => offset > 0 && offset < text.Length &&
           char.IsLowSurrogate(text[offset]) && char.IsHighSurrogate(text[offset - 1]);

    private static bool IsCrLfSplit(string text, int offset)
        => offset > 0 && offset < text.Length &&
           text[offset] == '\n' && text[offset - 1] == '\r';
}
