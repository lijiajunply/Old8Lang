using System.Runtime.CompilerServices;
using Old8Lang.TypeSystem;

namespace Old8Lang.Execution;

/// <summary>原生列表实例的完整元素注解，供索引写入校验元素类型。</summary>
public static class NativeListElementAnnotationStore
{
    private static readonly ConditionalWeakTable<List<object?>, string> ElementTypes = new();

    public static void RegisterValidated(object? value, string? annotation)
    {
        if (value is not List<object?> list) return;
        if (TryGetElementAnnotation(annotation, out var element))
            ElementTypes.AddOrUpdate(list, element);
        else if (!string.IsNullOrWhiteSpace(annotation))
            ElementTypes.Remove(list);
    }

    public static string? GetElementAnnotation(object? value) =>
        value is List<object?> list && ElementTypes.TryGetValue(list, out var element) ? element : null;

    /// <summary>
    /// 从简单 list 泛型注解提取元素类型；先按原写法解析以保留元素别名/精化约束，
    /// 整个注解本身是别名时再展开别名。顶层联合、交叉或不完整尖括号不会被误解析成元素类型。
    /// </summary>
    public static bool TryGetElementAnnotation(string? annotation, out string element)
    {
        element = string.Empty;
        if (string.IsNullOrWhiteSpace(annotation)) return false;
        var text = annotation.Trim();
        if (text.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            text = text[6..].Trim();
        if (text.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            text = text[6..].Trim();
        if (TryParseDirectList(text, out element)) return true;
        var expanded = TypeAliasRuntime.ExpandSignature(text).Trim();
        if (expanded.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            expanded = expanded[6..].Trim();
        if (!string.Equals(expanded, text, StringComparison.Ordinal) &&
            TryParseDirectList(expanded, out element)) return true;
        element = string.Empty;
        return false;
    }

    private static bool TryParseDirectList(string text, out string element)
    {
        element = string.Empty;
        if (text.Length == 0) return false;
        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(text))
            text = text[..^1].Trim();
        if (text.Length == 0) return false;
        if (TypeTextSplitter.SplitTopLevel(text, '|').Count > 1 ||
            TypeTextSplitter.SplitTopLevel(text, '&').Count > 1) return false;
        var start = TypeTextSplitter.IndexOfTopLevel(text, '<');
        if (start <= 0 || !text.EndsWith('>')) return false;
        if (!text[..start].Trim().Equals("list", StringComparison.OrdinalIgnoreCase)) return false;
        var depth = 0;
        for (var index = start; index < text.Length; index++)
        {
            if (text[index] == '<')
            {
                depth++;
            }
            else if (TypeTextSplitter.IsCloseAngle(text, index))
            {
                depth--;
                if (depth == 0 && index != text.Length - 1) return false;
                if (depth < 0) return false;
            }
        }

        if (depth != 0) return false;
        var inner = text[(start + 1)..^1].Trim();
        if (inner.Length == 0 || TypeTextSplitter.SplitTopLevel(inner, ',').Count > 1) return false;
        element = inner;
        return true;
    }
}
