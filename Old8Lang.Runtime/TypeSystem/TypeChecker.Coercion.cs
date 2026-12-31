using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.TypeSystem;

public static partial class TypeChecker
{
    public static LangValueType CoerceNumericForAnnotation(string? annotation, LangValueType value)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return value;
        var trimmed = annotation.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[6..].Trim();
        trimmed = TypeAliasRuntime.ExpandAnnotation(trimmed).Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[6..].Trim();
        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(trimmed))
        {
            if (value is NullLangValue) return value;
            trimmed = trimmed[..^1].Trim();
        }

        if (trimmed.Equals("double", StringComparison.OrdinalIgnoreCase) && value is IntLangValue intValue)
            return DoubleLangValue.Create(intValue.Value, intValue.Position);
        if (!TryGetSingleGeneric(trimmed, out var baseName, out var inner)) return value;

        if (baseName == "list" && value is ListLangValue list)
        {
            if (FunctionTypeCompatibility.IsWholeNullableAnnotation(inner.Trim()))
                return value;
            var changed = false;
            var items = new List<LangValueType>(list.Values.Count);
            foreach (var item in list.Values)
            {
                var coerced = CoerceNumericForAnnotation(inner, item);
                if (!ReferenceEquals(coerced, item)) changed = true;
                items.Add(coerced);
            }

            return changed ? list.WithValues(items) : value;
        }

        if (baseName == "array" && value is ArrayLangValue array)
        {
            if (FunctionTypeCompatibility.IsWholeNullableAnnotation(inner.Trim()))
                return value;
            var changed = false;
            var items = new LangValueType[array.RunResult.Length];
            for (var index = 0; index < items.Length; index++)
            {
                var item = array.RunResult[index];
                var coerced = CoerceNumericForAnnotation(inner, item);
                if (!ReferenceEquals(coerced, item)) changed = true;
                items[index] = coerced;
            }

            return changed ? new ArrayLangValue(items, array.ElementType, array.Position) : value;
        }

        if (baseName is "dict" or "dictionary" && value is DictionaryLangValue dict)
        {
            var args = SplitTopLevelGenericArgs(inner);
            if (args.Count != 2) return value;
            var changed = false;
            var pairs = new List<(LangValueType Key, LangValueType Value)>(dict.Value.Count);
            var skipNullableKey = FunctionTypeCompatibility.IsWholeNullableAnnotation(args[0].Trim());
            var skipNullableValue = FunctionTypeCompatibility.IsWholeNullableAnnotation(args[1].Trim());
            foreach (var (key, item) in dict.Value)
            {
                var coercedKey = skipNullableKey ? key : CoerceNumericForAnnotation(args[0], key);
                var coercedValue = skipNullableValue ? item : CoerceNumericForAnnotation(args[1], item);
                if (!ReferenceEquals(coercedKey, key) || !ReferenceEquals(coercedValue, item)) changed = true;
                pairs.Add((coercedKey, coercedValue));
            }

            return changed ? dict.WithValues(pairs) : value;
        }

        return value;
    }

    internal static List<string> SplitGenericArguments(string innerSpec) =>
        SplitTopLevelGenericArgs(innerSpec);

    internal static bool TryGetSingleGeneric(string text, out string baseName, out string inner)
    {
        baseName = string.Empty;
        inner = string.Empty;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[6..].Trim();
        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(trimmed))
            trimmed = trimmed[..^1].Trim();
        if (trimmed.Length == 0 ||
            TypeTextSplitter.SplitTopLevel(trimmed, '|').Count > 1 ||
            TypeTextSplitter.SplitTopLevel(trimmed, '&').Count > 1)
            return false;
        var start = TypeTextSplitter.IndexOfTopLevel(trimmed, '<');
        if (start <= 0 || !trimmed.EndsWith('>')) return false;
        var depth = 0;
        for (var index = start; index < trimmed.Length; index++)
        {
            if (trimmed[index] == '<') depth++;
            else if (TypeTextSplitter.IsCloseAngle(trimmed, index))
            {
                depth--;
                if (depth < 0 || (depth == 0 && index != trimmed.Length - 1)) return false;
            }
        }

        if (depth != 0) return false;
        baseName = trimmed[..start].Trim().ToLowerInvariant();
        inner = trimmed[(start + 1)..^1].Trim();
        return inner.Length > 0;
    }
    /// <summary>
    /// 判断单个（非顶层联合）注解分支能否接受当前值；用于从联合注解中选出需要递归校验/记录元数据的分支。
    /// </summary>
    private static bool AnnotationCanAcceptValue(string annotation, LangValueType value)
    {
        if (MatchesAssignment(annotation, GetLangValueType(value), value) ||
            IsPolymorphicCompatible(GetLangValueType(value), annotation))
        {
            return true;
        }

        var trimmed = annotation.Trim();
        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(trimmed))
        {
            if (value is NullLangValue) return true;
            trimmed = trimmed[..^1].Trim();
        }

        if (!TryGetSingleGeneric(trimmed, out var baseName, out _)) return false;
        return value switch
        {
            ListLangValue { ElementType: null } => baseName == "list",
            ArrayLangValue { ElementType: null } => baseName == "array",
            DictionaryLangValue { KeyType: null, ValueType: null } => baseName is "dict" or "dictionary",
            TupleLangValue => baseName == "tuple",
            _ => false
        };
    }

}
