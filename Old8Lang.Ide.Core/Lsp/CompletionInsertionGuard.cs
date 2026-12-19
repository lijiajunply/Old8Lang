using Old8Lang.Ide.Core.Documents;

namespace Old8Lang.Ide.Core.Lsp;

public sealed record CompletionEditSnapshot(
    string Text,
    object Version,
    int CaretOffset,
    int PrefixStart,
    string Prefix);

public enum CompletionInsertionRangeMode
{
    ExactSnapshot,
    ExtendedPrefix
}

/// <summary>
/// 接受补全前核对文档版本与编辑范围。完整快照一致时使用服务端 textEdit；
/// 仅当前标识符前缀延长且其余文本未变时，才允许把旧候选范围映射到当前前缀。
/// 其他变化、附加编辑或无法映射的服务端范围都整体拒绝。
/// </summary>
public static class CompletionInsertionGuard
{
    public static bool TryResolveRange(
        string currentText,
        int currentCaretOffset,
        object currentVersion,
        CompletionEditSnapshot snapshot,
        LspTextEdit? textEdit,
        bool hasAdditionalEdits,
        out int start,
        out int end,
        out CompletionInsertionRangeMode mode,
        out string? error)
    {
        start = 0;
        end = 0;
        mode = CompletionInsertionRangeMode.ExactSnapshot;
        error = null;

        if (!IsValidSnapshot(snapshot))
        {
            error = "补全快照无效，请重新请求补全。";
            return false;
        }

        if (currentCaretOffset < 0 || currentCaretOffset > currentText.Length)
        {
            error = "当前光标位置越界，请重新请求补全。";
            return false;
        }

        if (Equals(currentVersion, snapshot.Version) &&
            string.Equals(currentText, snapshot.Text, StringComparison.Ordinal))
        {
            if (textEdit is not null)
            {
                if (!TextEditApplier.TryGetOffsets(
                        currentText,
                        textEdit.Range,
                        out start,
                        out end,
                        out var rangeError))
                {
                    error = $"补全编辑范围无效：{rangeError}";
                    return false;
                }
            }
            else
            {
                start = snapshot.PrefixStart;
                end = snapshot.CaretOffset;
            }

            return true;
        }

        if (hasAdditionalEdits)
        {
            error = "文档在候选生成后已变化，请重新请求补全后再接受自动导入。";
            return false;
        }

        var currentPrefix = Old8EditContext.GetIdentifierPrefix(currentText, currentCaretOffset);
        if (currentPrefix.StartOffset != snapshot.PrefixStart ||
            currentPrefix.Text.Length <= snapshot.Prefix.Length ||
            !currentPrefix.Text.StartsWith(snapshot.Prefix, StringComparison.Ordinal))
        {
            error = "补全候选已过期，请重新请求补全。";
            return false;
        }

        if (!string.Equals(
                snapshot.Text[..snapshot.PrefixStart],
                currentText[..currentPrefix.StartOffset],
                StringComparison.Ordinal) ||
            !string.Equals(
                snapshot.Text[snapshot.CaretOffset..],
                currentText[currentCaretOffset..],
                StringComparison.Ordinal))
        {
            error = "文档在候选生成后已有其他修改，请重新请求补全。";
            return false;
        }

        if (textEdit is not null)
        {
            if (!TextEditApplier.TryGetOffsets(
                    snapshot.Text,
                    textEdit.Range,
                    out var editStart,
                    out var editEnd,
                    out var rangeError))
            {
                error = $"补全编辑范围无效：{rangeError}";
                return false;
            }

            if (editStart != snapshot.PrefixStart || editEnd != snapshot.CaretOffset)
            {
                error = "文档已变化，服务端编辑范围无法映射到当前前缀，请重新请求补全。";
                return false;
            }
        }

        start = snapshot.PrefixStart;
        end = currentCaretOffset;
        mode = CompletionInsertionRangeMode.ExtendedPrefix;
        return true;
    }

    private static bool IsValidSnapshot(CompletionEditSnapshot snapshot)
    {
        if (snapshot.PrefixStart < 0 ||
            snapshot.CaretOffset < snapshot.PrefixStart ||
            snapshot.CaretOffset > snapshot.Text.Length ||
            snapshot.CaretOffset - snapshot.PrefixStart != snapshot.Prefix.Length)
        {
            return false;
        }

        return string.CompareOrdinal(
                   snapshot.Text,
                   snapshot.PrefixStart,
                   snapshot.Prefix,
                   0,
                   snapshot.Prefix.Length) == 0;
    }
}
