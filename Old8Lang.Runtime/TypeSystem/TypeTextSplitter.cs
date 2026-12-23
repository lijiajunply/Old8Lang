namespace Old8Lang.TypeSystem;

/// <summary>
/// 类型文本的顶层分隔（不分割泛型尖括号内的内容），供 TypeChecker 与 TypeAnnotationManager 共用
/// </summary>
internal static class TypeTextSplitter
{
    /// <summary>
    /// 按顶层分隔符分割（不分割泛型括号内的内容）
    /// </summary>
    internal static List<string> SplitTopLevel(string text, char separator)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        int depth = 0;
        int parenDepth = 0;
        int bracketDepth = 0;

        var previous = '\0';
        foreach (var ch in text)
        {
            // 函数箭头 -> 中的 > 不是泛型右括号
            var isArrow = ch == '>' && previous == '-';
            previous = ch;
            if (ch == '<') depth++;
            else if (ch == '>' && !isArrow) depth = Math.Max(0, depth - 1);
            else if (ch == '(') parenDepth++;
            else if (ch == ')') parenDepth = Math.Max(0, parenDepth - 1);
            else if (ch == '[') bracketDepth++;
            else if (ch == ']') bracketDepth = Math.Max(0, bracketDepth - 1);

            if (ch == separator && depth == 0 && parenDepth == 0 && bracketDepth == 0)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result;
    }

    /// <summary>位置处是否为泛型右尖括号；函数箭头 <c>-&gt;</c> 中的字符不算。</summary>
    internal static bool IsCloseAngle(string text, int index) =>
        text[index] == '>' && (index == 0 || text[index - 1] != '-');

    /// <summary>查找不在任何括号内的字符，找不到返回 -1。</summary>
    internal static int IndexOfTopLevel(string text, char target)
    {
        var depth = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var ch = text[index];
            if (ch == target && depth == 0) return index;
            if (ch is '<' or '(' or '[') depth++;
            else if (ch is ')' or ']' || IsCloseAngle(text, index)) depth--;
        }

        return -1;
    }

    /// <summary>把实参分隔统一写成 <c>, </c>，与运行期推断出的容器类型文本一致。</summary>
    internal static string NormalizeSeparators(string text) =>
        text.Contains('"') ? text : RemoveWhitespace(text).Replace(",", ", ", StringComparison.Ordinal);

    /// <summary>去掉类型文本中的空白，用于忽略书写差异的比较。</summary>
    internal static string RemoveWhitespace(string text) =>
        text.Any(char.IsWhiteSpace) ? string.Concat(text.Where(static ch => !char.IsWhiteSpace(ch))) : text;
}