using Old8Lang.TypeSystem;

// ReSharper disable CheckNamespace
namespace Old8Lang.AST.Expression.Value;

/// <summary>泛型类型文本替换与参数分割辅助。</summary>
internal static class FuncGenericTypeSyntaxHelper
{
    /// <summary>
    /// 替换类型字符串中的泛型类型参数
    /// 例如: "T?" -> "int?" (当 T 映射到 int 时)
    /// </summary>

    internal static string ReplaceGenericTypeParameters(string typeString, Dictionary<string, ITypeInfo> typeArguments)
    {
        if (string.IsNullOrEmpty(typeString))
            return typeString;

        var trimmedType = typeString.Trim();
        var asyncPrefix = string.Empty;
        if (trimmedType.StartsWith("async ", StringComparison.OrdinalIgnoreCase))
        {
            asyncPrefix = trimmedType[..6];
            trimmedType = trimmedType[6..].Trim();
        }

        var arrowIndex = trimmedType.IndexOf("->", StringComparison.Ordinal);
        if (arrowIndex > 0)
        {
            var left = trimmedType[..arrowIndex].Trim();
            var right = trimmedType[(arrowIndex + 2)..].Trim();
            if (left.StartsWith("(", StringComparison.Ordinal) && left.EndsWith(")", StringComparison.Ordinal))
            {
                var inner = left[1..^1].Trim();
                var parameters = inner.Length == 0
                    ? []
                    : SplitGenericParameters(inner)
                        .Select(p => ReplaceGenericTypeParameters(p.Trim(), typeArguments))
                        .ToList();
                left = $"({string.Join(", ", parameters)})";
            }
            else
            {
                left = ReplaceGenericTypeParameters(left, typeArguments);
            }
            var replacedRight = ReplaceGenericTypeParameters(right, typeArguments);
            return $"{asyncPrefix}{left} -> {replacedRight}";
        }

        // 处理可空类型 (T?)
        if (typeString.EndsWith("?"))
        {
            var baseType = typeString.Substring(0, typeString.Length - 1);
            // 先尝试直接替换整个类型（包括 ?）
            if (typeArguments.TryGetValue(baseType, out var typeInfo))
            {
                // 如果类型参数本身已经是可空的（如 int?），直接返回
                if (typeInfo.Name.EndsWith("?"))
                {
                    return typeInfo.Name;
                }
                // 否则添加可空标记
                return typeInfo.Name + "?";
            }
            // 如果没有找到，递归处理基础类型
            var replacedBase = ReplaceGenericTypeParameters(baseType, typeArguments);
            // 如果替换后的类型已经是可空的，不要再添加 ?
            if (replacedBase.EndsWith("?"))
            {
                return replacedBase;
            }
            return replacedBase + "?";
        }

        // 处理泛型类型 (List<T>, Dict<K,V>)
        var genericStart = typeString.IndexOf('<');
        if (genericStart > 0)
        {
            var mainType = typeString[..genericStart];
            var genericEnd = FindMatchingBracket(typeString, genericStart);
            if (genericEnd > 0)
            {
                var paramsPart = typeString.Substring(genericStart + 1, genericEnd - genericStart - 1);
                var parameters = SplitGenericParameters(paramsPart);
                var replacedParams = parameters.Select(p => ReplaceGenericTypeParameters(p.Trim(), typeArguments));
                var result = $"{mainType}<{string.Join(", ", replacedParams)}>";

                // 处理泛型类型后面的可空标记
                if (genericEnd + 1 < typeString.Length && typeString[genericEnd + 1] == '?')
                {
                    result += "?";
                }
                return result;
            }
        }

        // 处理联合类型 (T | U)
        if (typeString.Contains('|'))
        {
            var types = SplitTopLevelSeparator(typeString, '|');
            var replacedTypes = types.Select(t => ReplaceGenericTypeParameters(t.Trim(), typeArguments));
            return string.Join(" | ", replacedTypes);
        }

        // 处理交叉类型 (T & U)
        if (typeString.Contains('&'))
        {
            var types = SplitTopLevelSeparator(typeString, '&');
            var replacedTypes = types.Select(t => ReplaceGenericTypeParameters(t.Trim(), typeArguments));
            return string.Join(" & ", replacedTypes);
        }

        // 简单类型参数替换
        if (typeArguments.TryGetValue(typeString, out var simpleTypeInfo))
        {
            return simpleTypeInfo.Name;
        }

        return typeString;
    }

    /// <summary>
    /// 查找匹配的右尖括号
    /// </summary>

    internal static int FindMatchingBracket(string text, int startIndex)
    {
        int depth = 0;
        for (int i = startIndex; i < text.Length; i++)
        {
            if (text[i] == '<') depth++;
            else if (text[i] == '>') depth--;
            if (depth == 0) return i;
        }
        return -1;
    }

    /// <summary>
    /// 分割泛型参数（考虑嵌套）
    /// </summary>

    internal static List<string> SplitGenericParameters(string parameters)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        int depth = 0;

        foreach (var ch in parameters)
        {
            if (ch == '<') depth++;
            else if (ch == '>') depth--;
            else if (ch == ',' && depth == 0)
            {
                result.Add(current.ToString());
                current.Clear();
                continue;
            }
            current.Append(ch);
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result;
    }

    /// <summary>
    /// 按顶层分隔符分割（不分割泛型括号内的内容）
    /// </summary>

    internal static List<string> SplitTopLevelSeparator(string text, char separator)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        int depth = 0;

        foreach (var ch in text)
        {
            if (ch == '<') depth++;
            else if (ch == '>') depth--;
            else if (ch == separator && depth == 0)
            {
                result.Add(current.ToString());
                current.Clear();
                continue;
            }
            current.Append(ch);
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result;
    }
}
