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

        var wrappedValue = value as LangValueType ?? IlValueBridge.Wrap(value);
        var expanded = TypeAliasRuntime.ExpandAnnotation(trimmed).Trim();
        var normalized = TypeChecker.CoerceNumericForAnnotation(expanded, wrappedValue);
        var normalizedChanged = !ReferenceEquals(normalized, wrappedValue);
        if (normalizedChanged) wrappedValue = normalized;

        if (IlTypeIntrinsics.Matches(wrappedValue, trimmed))
        {
            if (normalized is DistinctValueLangValue) return normalized;
            object? result;
            if (normalizedChanged)
            {
                var attached = AttachDeclaredFunctionType(normalized, annotation);
                result = attached is LangValueType attachedLanguage ? UnwrapResult(attachedLanguage) : attached;
            }
            else
                result = AttachDeclaredFunctionType(value, annotation);
            RegisterCollectionAnnotation(result, annotation);
            return result;
        }

        var validated = TypeChecker.ValidateAssignmentValue(trimmed, wrappedValue, position,
            "函数返回值", $"返回值类型不匹配（期望 {trimmed}）");
        var returnValue = ReferenceEquals(validated, wrappedValue) && !normalizedChanged
            ? value
            : UnwrapResult(validated);
        RegisterCollectionAnnotation(returnValue, annotation);
        return returnValue;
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
