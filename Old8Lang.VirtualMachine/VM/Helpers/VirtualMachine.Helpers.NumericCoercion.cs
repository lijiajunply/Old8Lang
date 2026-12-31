using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.TypeSystem;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private static bool IsDoubleAnnotation(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return false;
        var text = TypeAliasRuntime.ExpandAnnotation(annotation).Trim();
        if (text.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            text = text[6..].Trim();
        if (text.EndsWith('?')) text = text[..^1].Trim();
        return text.Equals("double", StringComparison.OrdinalIgnoreCase);
    }

    private static VmValue CoerceDoubleVmValue(string? annotation, VmValue value)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return value;
        if (IsDoubleAnnotation(annotation))
        {
            return value.Kind switch
            {
                VmValueKind.Int => VmValue.FromDouble(value.AsInt),
                VmValueKind.Long => VmValue.FromDouble(value.AsLong),
                VmValueKind.Object when value.ObjectRef is IntLangValue intValue =>
                    VmValue.FromDouble(intValue.Value),
                _ => value
            };
        }

        if (value.Kind != VmValueKind.Object || value.ObjectRef is null) return value;
        var coerced = CoerceDoubleObjectValue(annotation, value.ObjectRef);
        return ReferenceEquals(coerced, value.ObjectRef) ? value : VmValue.FromObject(coerced);
    }

    private static object? CoerceDoubleObjectValue(string? annotation, object? value)
    {
        if (value is null || string.IsNullOrWhiteSpace(annotation)) return value;
        var expanded = TypeAliasRuntime.ExpandAnnotation(annotation).Trim();
        if (expanded.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            expanded = expanded[6..].Trim();
        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(expanded))
        {
            if (value is NullLangValue) return value;
            expanded = expanded[..^1].Trim();
        }

        if (expanded.Equals("double", StringComparison.OrdinalIgnoreCase))
        {
            return value switch
            {
                int intValue => (double)intValue,
                long longValue => (double)longValue,
                IntLangValue intValue => (double)intValue.Value,
                _ => value
            };
        }

        if (value is LangValueType langValue)
        {
            var coercedLang = TypeChecker.CoerceNumericForAnnotation(expanded, langValue);
            return ReferenceEquals(coercedLang, langValue) ? value : coercedLang;
        }

        if (value is string) return value;
        if (value is not System.Collections.IEnumerable) return value;
        if (!TypeChecker.TryGetSingleGeneric(expanded, out var baseName, out var inner))
            return value;

        if (baseName == "list" && value is System.Collections.IList list)
        {
            if (FunctionTypeCompatibility.IsWholeNullableAnnotation(inner.Trim()))
                return value;
            var changed = false;
            var items = new List<object?>(list.Count);
            foreach (var item in list)
            {
                var coerced = CoerceDoubleObjectValue(inner, item);
                if (!ReferenceEquals(coerced, item) && !object.Equals(coerced, item)) changed = true;
                items.Add(coerced);
            }

            return changed ? items : value;
        }

        if (baseName == "array" && value is object?[] array)
        {
            if (FunctionTypeCompatibility.IsWholeNullableAnnotation(inner.Trim()))
                return value;
            var changed = false;
            var items = new object?[array.Length];
            for (var index = 0; index < array.Length; index++)
            {
                var item = array[index];
                var coerced = CoerceDoubleObjectValue(inner, item);
                if (!ReferenceEquals(coerced, item) && !object.Equals(coerced, item)) changed = true;
                items[index] = coerced;
            }

            return changed ? items : value;
        }

        if (baseName == "dict" && value is System.Collections.IDictionary dictionary)
        {
            var args = TypeChecker.SplitGenericArguments(inner);
            if (args.Count != 2) return value;
            var changed = false;
            var skipNullableKey = FunctionTypeCompatibility.IsWholeNullableAnnotation(args[0].Trim());
            var skipNullableValue = FunctionTypeCompatibility.IsWholeNullableAnnotation(args[1].Trim());
            var pairs = new List<(object Key, object? Value)>(dictionary.Count);
            foreach (System.Collections.DictionaryEntry entry in dictionary)
            {
                var coercedKey = skipNullableKey ? entry.Key : CoerceDoubleObjectValue(args[0], entry.Key);
                var coercedValue = skipNullableValue ? entry.Value : CoerceDoubleObjectValue(args[1], entry.Value);
                if (!ReferenceEquals(coercedKey, entry.Key) && !object.Equals(coercedKey, entry.Key)) changed = true;
                if (!ReferenceEquals(coercedValue, entry.Value) && !object.Equals(coercedValue, entry.Value)) changed = true;
                pairs.Add((coercedKey ?? entry.Key, coercedValue));
            }

            if (!changed) return value;
            var result = new Dictionary<object, object?>(pairs.Count);
            foreach (var (key, item) in pairs) result[key] = item;
            return result;
        }

        return value;
    }
}
