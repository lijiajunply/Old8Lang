namespace Old8Lang.TypeSystem;

/// <summary>
/// 泛型参数文本分割（考虑嵌套尖括号），供 GenericTypeInference 与 GenericMethodSpecializer 共用
/// </summary>
internal static class GenericArgumentTextSplitter
{
    /// <summary>
    /// 分割泛型参数（考虑嵌套）
    /// 例如: "T, List&lt;U>" -> ["T", "List&lt;U>"]
    /// </summary>
    internal static List<string> Split(string args)
    {
        var result = new List<string>();
        var current = "";
        var depth = 0;

        foreach (var ch in args)
        {
            if (ch == '<')
            {
                depth++;
                current += ch;
            }
            else if (ch == '>')
            {
                depth--;
                current += ch;
            }
            else if (ch == ',' && depth == 0)
            {
                result.Add(current.Trim());
                current = "";
            }
            else
            {
                current += ch;
            }
        }

        if (current.Length > 0)
        {
            result.Add(current.Trim());
        }

        return result;
    }
}