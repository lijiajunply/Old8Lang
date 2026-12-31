using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;

namespace Old8Lang.Runtime.IlSupport;

public static partial class IlDynamicIntrinsics
{
    public static object? ValidateType(object? value, string? annotation, string variableName, SourcePosition position)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return value;
        var trimmed = IlTypeIntrinsics.TrimAnnotation(TypeAliasRuntime.ExpandAnnotation(annotation));
        if (trimmed.Equals("const", StringComparison.OrdinalIgnoreCase)) return value;
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["const ".Length..].Trim();
        if (trimmed is "" or "any" or "object" or "function") return value;
        if (ContainsGenericParameterToken(trimmed)) return value;
        if (value is BytecodeObjectInstance ||
            (value is NativeAnyLangValue nativeVm && nativeVm.GetNativeObject() is BytecodeObjectInstance))
        {
            if (IlTypeIntrinsics.Matches(value, annotation)) return value;
            throw new TypeError(position, trimmed, IlTypeIntrinsics.DescribeType(value),
                $"变量 '{variableName}' 赋值类型不匹配");
        }
        if (value is EnumLangValue && IlTypeIntrinsics.IsIntAnnotation(trimmed))
            throw new TypeError(position, trimmed, IlTypeIntrinsics.DescribeType(value),
                $"变量 '{variableName}' 赋值类型不匹配");
        if ((trimmed.StartsWith("dict", StringComparison.OrdinalIgnoreCase) ||
             trimmed.StartsWith("dictionary", StringComparison.OrdinalIgnoreCase)) &&
            IsEmptyDictionaryAnnotation(trimmed) && IsEmptyListValue(value))
        {
            return new Dictionary<object, object?>();
        }

        value = CoerceNumericForAnnotation(value, trimmed);
        if (TypeAliasRuntime.MayRequireValidation(annotation))
            TypeAliasRuntime.ValidateValueAt(annotation, IlValueBridge.Wrap(value), position, $"变量 '{variableName}'");
        if (IlTypeIntrinsics.Matches(value, trimmed))
        {
            RegisterCollectionAnnotation(value, annotation);
            return AttachDeclaredFunctionType(value, annotation);
        }
        var actualType = IlTypeIntrinsics.DescribeType(value);
        var message = trimmed.StartsWith("dict<", StringComparison.OrdinalIgnoreCase) ||
                      trimmed.StartsWith("dictionary<", StringComparison.OrdinalIgnoreCase)
            ? $"字典元素类型不匹配: 变量 '{variableName}' 赋值类型不匹配"
            : trimmed.StartsWith("list<", StringComparison.OrdinalIgnoreCase) ||
              trimmed.StartsWith("array<", StringComparison.OrdinalIgnoreCase)
                ? $"列表元素类型不匹配: 变量 '{variableName}' 赋值类型不匹配"
                : $"变量 '{variableName}' 赋值类型不匹配";
        throw new TypeError(position, trimmed, actualType, message);
    }

    /// <summary>字段写入的注解校验：在 <see cref="ValidateType"/> 之上，<c>int</c> 字段不接受枚举值。</summary>
    public static object? ValidateFieldType(object? value, string? annotation, string fieldName, SourcePosition position)
    {
        if (value is EnumLangValue && IlTypeIntrinsics.IsIntAnnotation(annotation))
        {
            throw new TypeError(position, annotation!.Trim(), IlTypeIntrinsics.DescribeType(value),
                $"变量 '{fieldName}' 赋值类型不匹配");
        }

        return ValidateType(value, annotation, fieldName, position);
    }

    private static bool IsEmptyDictionaryAnnotation(string annotation)
    {
        if (annotation.Equals("dict", StringComparison.OrdinalIgnoreCase) ||
            annotation.Equals("dictionary", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return annotation.StartsWith("dict<", StringComparison.OrdinalIgnoreCase) ||
               annotation.StartsWith("dictionary<", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsEmptyListValue(object? value) => value switch
    {
        List<object?> list => list.Count == 0,
        System.Collections.ICollection collection => collection.Count == 0,
        _ => false
    };

    public static object? ValidateParameterType(object? value, string? annotation, string parameterName,
        string functionName, SourcePosition position)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return value;
        var trimmed = IlTypeIntrinsics.TrimAnnotation(TypeAliasRuntime.ExpandAnnotation(annotation));
        if (trimmed.Equals("const", StringComparison.OrdinalIgnoreCase)) return value;
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["const ".Length..].Trim();
        if (trimmed is "" or "any" or "object" or "function" or "void" or "null") return value;
        if (ContainsGenericParameterToken(trimmed)) return value;
        if (value is BytecodeObjectInstance ||
            (value is NativeAnyLangValue nativeVm && nativeVm.GetNativeObject() is BytecodeObjectInstance))
        {
            if (IlTypeIntrinsics.Matches(value, annotation)) return value;
            throw new TypeError(position, trimmed, IlTypeIntrinsics.DescribeType(value),
                $"参数 '{parameterName}' 类型不匹配");
        }
        if (value is EnumLangValue && IlTypeIntrinsics.IsIntAnnotation(trimmed))
            throw new TypeError(position, trimmed, IlTypeIntrinsics.DescribeType(value),
                $"参数 '{parameterName}' 类型不匹配");
        value = CoerceNumericForAnnotation(value, trimmed);
        if (TypeAliasRuntime.MayRequireValidation(annotation))
            TypeAliasRuntime.ValidateValueAt(annotation, IlValueBridge.Wrap(value), position, $"参数 '{parameterName}'");
        if (IlTypeIntrinsics.Matches(value, trimmed))
        {
            RegisterCollectionAnnotation(value, annotation);
            return AttachDeclaredFunctionType(value, annotation);
        }
        _ = functionName;
        throw new TypeError(position, trimmed, IlTypeIntrinsics.DescribeType(value),
            $"参数 '{parameterName}' 类型不匹配");
    }

    internal static void RegisterCollectionAnnotation(object? value, string? annotation)
    {
        NativeNullableListTypeStore.RegisterValidated(value, annotation);
        NativeListElementAnnotationStore.RegisterValidated(value, annotation);
    }

    private static object? CoerceNumericForAnnotation(object? value, string trimmedAnnotation)
    {
        var annotation = TypeAliasRuntime.ExpandAnnotation(trimmedAnnotation).Trim();
        if (annotation.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            annotation = annotation["const ".Length..].Trim();
        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(annotation))
        {
            if (value is null or NullLangValue) return value;
            annotation = annotation[..^1].Trim();
        }

        if (annotation.Equals("double", StringComparison.OrdinalIgnoreCase) && value is int intValue)
            return (double)intValue;
        if (value is LangValueType langValue)
        {
            var coercedLanguage = TypeChecker.CoerceNumericForAnnotation(annotation, langValue);
            return ReferenceEquals(coercedLanguage, langValue) ? value : coercedLanguage;
        }

        if (TypeChecker.TryGetSingleGeneric(annotation, out var baseName, out _) &&
            baseName is "list" or "array" or "dict" or "dictionary")
        {
            var wrapped = IlValueBridge.Wrap(value);
            var coerced = TypeChecker.CoerceNumericForAnnotation(annotation, wrapped);
            if (ReferenceEquals(coerced, wrapped)) return value;
            return IlValueBridge.Unwrap(coerced);
        }

        return value;
    }
}
