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

        foreach (var ch in text)
        {
            if (ch == '<') depth++;
            else if (ch == '>') depth--;

            if (ch == separator && depth == 0)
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
}