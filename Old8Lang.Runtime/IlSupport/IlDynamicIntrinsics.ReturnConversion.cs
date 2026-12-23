using System.Globalization;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Error;
using Old8Lang.TypeSystem;

namespace Old8Lang.Runtime.IlSupport;

public static partial class IlDynamicIntrinsics
{
    public static object? ConvertReturnValue(object? value, string? annotation, SourcePosition position)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return value;
        var trimmed = IlTypeIntrinsics.TrimAnnotation(annotation);
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["const ".Length..].Trim();
        if (trimmed is "" or "any" or "object" or "void" or "function" or "null") return value;
        if (IlTypeIntrinsics.ContainsUnresolvedGenericParameter(trimmed)) return value;

        if (TypeAliasRuntime.MayRequireValidation(trimmed))
        {
            var wrappedValue = value as LangValueType ?? IlValueBridge.Wrap(value);
            TypeAliasRuntime.ValidateValueAt(trimmed, wrappedValue, position, "函数返回值");
            if (TypeAliasRuntime.Find(trimmed) is { IsDistinct: true })
            {
                if (value is DistinctValueLangValue) return value;
            }

            trimmed = TypeAliasRuntime.ExpandAnnotation(trimmed);
        }

        if (value is null or NullLangValue or VoidLangValue) return null;
        if (IlTypeIntrinsics.Matches(value, trimmed))
            return AttachDeclaredFunctionType(value, annotation);
        if (trimmed.EndsWith('?'))
            return ConvertReturnValue(value, trimmed[..^1].Trim(), position);
        if (trimmed.Contains('|'))
        {
            foreach (var part in trimmed.Split('|', StringSplitOptions.TrimEntries))
            {
                if (IlTypeIntrinsics.Matches(value, part)) return value;
            }
        }

        var raw = value is LangValueType languageValue ? IlValueBridge.Unwrap(languageValue) : value;
        var lower = trimmed.ToLowerInvariant();
        switch (lower)
        {
            case "string":
            case "str":
                return raw is string text ? text : ToDisplayString(value);
            case "int":
            case "int32":
            case "integer":
                switch (raw)
                {
                    case int intValue: return intValue;
                    case long longValue: return checked((int)longValue);
                    case short shortValue: return (int)shortValue;
                    case byte byteValue: return (int)byteValue;
                    case sbyte sbyteValue: return (int)sbyteValue;
                    case uint uintValue: return checked((int)uintValue);
                    case ulong ulongValue: return checked((int)ulongValue);
                    case ushort ushortValue: return (int)ushortValue;
                    case double doubleValue: return checked((int)doubleValue);
                    case float floatValue: return checked((int)floatValue);
                    case decimal decimalValue: return checked((int)decimalValue);
                    case bool boolValue: return boolValue ? 1 : 0;
                    case string stringValue when int.TryParse(stringValue, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var parsed):
                        return parsed;
                }

                break;
            case "double":
            case "float":
            case "number":
            case "decimal":
                switch (raw)
                {
                    case double doubleValue: return doubleValue;
                    case float floatValue: return (double)floatValue;
                    case decimal decimalValue: return (double)decimalValue;
                    case int intValue: return (double)intValue;
                    case long longValue: return (double)longValue;
                    case short shortValue: return (double)shortValue;
                    case byte byteValue: return (double)byteValue;
                    case sbyte sbyteValue: return (double)sbyteValue;
                    case uint uintValue: return (double)uintValue;
                    case ulong ulongValue: return (double)ulongValue;
                    case ushort ushortValue: return (double)ushortValue;
                    case string stringValue when double.TryParse(stringValue, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var parsed):
                        return parsed;
                }

                break;
            case "bool":
            case "boolean":
                switch (raw)
                {
                    case bool boolValue: return boolValue;
                    case int intValue: return intValue != 0;
                    case long longValue: return longValue != 0;
                    case double doubleValue: return doubleValue != 0;
                    case float floatValue: return floatValue != 0;
                    case decimal decimalValue: return decimalValue != 0;
                    case string stringValue when bool.TryParse(stringValue, out var parsed):
                        return parsed;
                }

                break;
            case "char":
                if (raw is char charValue) return charValue;
                break;
        }

        throw new TypeError(position, trimmed, IlTypeIntrinsics.DescribeType(value), "返回值类型不匹配");
    }

    public static object? DefaultReturnValue(string annotation)
    {
        var trimmed = IlTypeIntrinsics.TrimAnnotation(annotation);
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["const ".Length..].Trim();
        if (trimmed.EndsWith('?')) trimmed = trimmed[..^1].Trim();
        return trimmed.ToLowerInvariant() switch
        {
            "int" or "int32" or "integer" => 0,
            "double" or "float" or "number" or "decimal" => 0.0,
            "bool" or "boolean" => false,
            "char" => '\0',
            _ => null
        };
    }
}
