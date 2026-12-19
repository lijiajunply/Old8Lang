namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// 源码编辑器括号/引号自动闭合配套规则：输入左符号时自动补齐，输入右符号且光标后已是同一闭合符号时跳过，
/// 避免出现 <c>())</c>、<c>""""</c> 一类重复标点。
/// </summary>
public static class EditPairingRules
{
    public static char? GetAutoClosingCharacter(char typed) => typed switch
    {
        '(' => ')',
        '[' => ']',
        '{' => '}',
        '"' => '"',
        _ => null
    };

    public static bool IsClosingCharacter(char typed) => typed is ')' or ']' or '}' or '"';

    public static bool ShouldSkipClosing(
        string? text,
        int caretOffset,
        char typed,
        bool hasSelection = false)
    {
        if (hasSelection ||
            text is null ||
            !IsClosingCharacter(typed) ||
            caretOffset < 0 ||
            caretOffset >= text.Length)
        {
            return false;
        }

        return text[caretOffset] == typed;
    }
}
