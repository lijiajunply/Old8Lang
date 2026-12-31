using System.Collections;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译后端运行期类型注解判定：支持联合/交叉/可空/泛型容器与用户类接口，
/// 直接按运行期值判断，不依赖解释器注解管理器。
/// </summary>
public static class IlTypeIntrinsics
{
    private static readonly ConcurrentDictionary<string, byte> KnownUserTypes = new(StringComparer.Ordinal);
    private static readonly AsyncLocal<HashSet<string>?> ScopedUserTypes = new();

    public static void RegisterUserTypes(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (!string.IsNullOrWhiteSpace(name)) KnownUserTypes.TryAdd(name, 0);
        }
    }

    /// <summary>
    /// 为一次模块执行建立独立的用户类型集合；嵌套模块继承外层集合，退出时恢复。
    /// 避免同进程先后执行的不同脚本互相污染「单字母泛型形参 vs 用户类名」判定。
    /// </summary>
    public static IDisposable BeginUserTypes(IEnumerable<string> names)
    {
        var previous = ScopedUserTypes.Value;
        var current = previous is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(previous, StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (!string.IsNullOrWhiteSpace(name)) current.Add(name);
        }

        ScopedUserTypes.Value = current;
        return new UserTypeScope(previous);
    }

    private sealed class UserTypeScope(HashSet<string>? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ScopedUserTypes.Value = previous;
        }
    }

    internal static bool IsKnownUserType(string name) =>
        ScopedUserTypes.Value is { } scoped ? scoped.Contains(name) : KnownUserTypes.ContainsKey(name);

    public static bool Matches(object? value, string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return true;
        var aliasText = TrimAnnotation(annotation);
        if (aliasText.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            aliasText = aliasText["const ".Length..].Trim();
        else if (aliasText.Equals("const", StringComparison.OrdinalIgnoreCase))
            return true;

        // 先判断尚未展开注解的整体可空性：否则别名/字面量可空注解会先展开成 T?，
        // 再走递归而绕过 ValidateValueAt 的别名与字面量约束校验。
        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(aliasText))
        {
            if (IsNullValue(value)) return true;
            return Matches(value, aliasText[..^1].Trim());
        }

        var normalizedAlias = TypeAliasRuntime.ExpandAnnotation(aliasText);

        if (TypeAliasRuntime.Contains(aliasText))
        {
            try
            {
                TypeAliasRuntime.ValidateValueAt(aliasText, IlValueBridge.Wrap(value), new SourcePosition(), "参数/赋值");
            }
            catch (TypeError)
            {
                return false;
            }

            if (TypeAliasRuntime.Find(aliasText) is { IsDistinct: true })
                return true;
            aliasText = normalizedAlias;
        }
        else if (TypeAliasRuntime.MayRequireValidation(aliasText))
        {
            try
            {
                TypeAliasRuntime.ValidateValueAt(aliasText, IlValueBridge.Wrap(value), new SourcePosition(), "参数/赋值");
            }
            catch (TypeError)
            {
                return false;
            }

            return true;
        }
        else
        {
            aliasText = normalizedAlias;
        }

        aliasText = FunctionTypeCompatibility.StripWrappingParentheses(aliasText.Trim());
        if (IsNullValue(value)) return AcceptsNull(aliasText);
        annotation = aliasText;
        if (annotation is "int") return IsIntLike(value);
        if (annotation is "double") return value is double or float or decimal or int or long or DoubleLangValue;
        if (annotation is "bool") return value is bool or BoolLangValue;
        if (annotation is "string") return value is string or StringLangValue;
        if (annotation is "char") return value is char or CharLangValue;
        if (annotation is "list") return value is List<object?> or ListLangValue or (IList and not Array);
        if (annotation is "array") return value is Array or ArrayLangValue;
        if (annotation is "object" or "any" or "function") return true;
        if (string.IsNullOrWhiteSpace(annotation)) return true;
        var text = TrimAnnotation(annotation);
        if (text.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            text = text["const ".Length..].Trim();
        }
        else if (text.Equals("const", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (text.Length == 0) return true;
        var unionParts = TypeTextSplitter.SplitTopLevel(text, '|');
        if (unionParts.Count > 1)
        {
            for (var index = 0; index < unionParts.Count; index++)
            {
                if (Matches(value, unionParts[index].Trim())) return true;
            }

            return false;
        }

        var intersectionParts = TypeTextSplitter.SplitTopLevel(text, '&');
        if (intersectionParts.Count > 1)
        {
            for (var index = 0; index < intersectionParts.Count; index++)
            {
                if (!Matches(value, intersectionParts[index].Trim())) return false;
            }

            return true;
        }

        if (text.Length >= 2 && text[0] == '[' && text[^1] == ']')
        {
            if (value is not (Array or ArrayLangValue or ListLangValue)) return false;
            var items = GetListItems(UnwrapScalar(value));
            if (items is null) return false;
            var elementAnnotation = text[1..^1].Trim();
            for (var index = 0; index < items.Count; index++)
            {
                if (!Matches(items[index], elementAnnotation)) return false;
            }

            return true;
        }
        if (FunctionTypeCompatibility.HasTopLevelArrow(text) ||
            FunctionTypeCompatibility.IsWholeNullableAnnotation(text))
            return FunctionTypeCompatibility.MatchesExpected(text, value);
        if (!HasTypeSyntaxSeparator(text) &&
            TryMatchSimpleNamed(value, text, out var simpleResult))
        {
            return simpleResult;
        }

        while (text.EndsWith('?'))
        {
            if (IsNullValue(value)) return true;
            text = text[..^1].Trim();
            if (text.Length == 0) return true;
            if (text.Length >= 2 && text[0] == '[' && text[^1] == ']')
                return value is Array or ArrayLangValue or ListLangValue;
        }

        if (!HasTypeSyntaxSeparator(text) &&
            TryMatchSimpleNamed(value, text, out var simpleResultAfterNullable))
        {
            return simpleResultAfterNullable;
        }

        if (IsNullValue(value))
        {
            return AcceptsNull(text);
        }

        var unwrapped = UnwrapScalar(value);
        var lower = text.ToLowerInvariant();
        if (lower is "any" or "object" or "dynamic" or "function" or "void") return true;

        if (text.Contains('<') && text.EndsWith('>'))
        {
            var genericStart = text.IndexOf('<');
            var baseName = text[..genericStart].Trim().ToLowerInvariant();
            var inner = text[(genericStart + 1)..^1];
            var args = TypeTextSplitter.SplitTopLevel(inner, ',');
            for (var index = 0; index < args.Count; index++) args[index] = args[index].Trim();
            switch (baseName)
            {
                case "list":
                case "array":
                {
                    var items = GetListItems(unwrapped);
                    if (items is null) return false;
                    if (args.Count != 1) return false;
                    for (var index = 0; index < items.Count; index++)
                    {
                        if (!Matches(items[index], args[0])) return false;
                    }

                    return true;
                }
                case "dict":
                case "dictionary":
                {
                    var entries = GetDictionaryEntries(unwrapped);
                    if (entries is null) return false;
                    if (args.Count != 2) return true;
                    for (var index = 0; index < entries.Count; index++)
                    {
                        var pair = entries[index];
                        if (!Matches(pair.Key, args[0]) || !Matches(pair.Value, args[1])) return false;
                    }

                    return true;
                }
                case "tuple":
                {
                    var elements = GetTupleItems(unwrapped);
                    if (elements is null || elements.Count != args.Count) return false;
                    for (var index = 0; index < elements.Count; index++)
                    {
                        if (!Matches(elements[index], args[index])) return false;
                    }

                    return true;
                }
                default:
                    return MatchesNamed(unwrapped, text[..genericStart].Trim());
            }
        }

        if (text.EndsWith("[]", StringComparison.Ordinal))
        {
            var items = GetListItems(unwrapped);
            if (items is null || unwrapped is not Array and not ArrayLangValue) return false;
            var elementType = text[..^2].Trim();
            for (var index = 0; index < items.Count; index++)
            {
                if (!Matches(items[index], elementType)) return false;
            }

            return true;
        }

        return MatchesNamed(unwrapped, text);
    }

    public static bool AcceptsNull(string? annotation)
    {
        var text = annotation?.Trim() ?? "";
        if (text.Length == 0) return true;
        if (text.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            text = text["const ".Length..].Trim();
        }
        else if (text.Equals("const", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (text.EndsWith('?')) return true;
        var unionParts = TypeTextSplitter.SplitTopLevel(text, '|');
        if (unionParts.Count > 1) return unionParts.Any(AcceptsNull);
        var intersectionParts = TypeTextSplitter.SplitTopLevel(text, '&');
        if (intersectionParts.Count > 1) return intersectionParts.All(AcceptsNull);
        var lower = text.ToLowerInvariant();
        if (lower is "int" or "double" or "bool" or "char" or "byte" or "sbyte" or "short"
            or "ushort" or "uint" or "long" or "ulong" or "float" or "decimal" or "int32" or "int64") return false;
        if (lower is "string" or "str" or "object" or "any" or "dynamic" or "list" or "array"
            or "dict" or "dictionary" or "tuple" or "function" or "async_func" or "void" or "null") return true;
        if (text.Contains('<')) return true;
        return IsKnownUserType(text);
    }

    public static string DescribeType(object? value)
    {
        var unwrapped = UnwrapScalar(value);
        return unwrapped switch
        {
            null => "null",
            IlClassInstance instance => instance.ClassName,
            BytecodeObjectInstance vmObject => vmObject.ClassName,
            bool => "bool",
            int or long or short or byte or sbyte or uint or ulong or ushort => "int",
            double or float or decimal => "double",
            string => "string",
            char => "char",
            EnumLangValue enumValue => enumValue.EnumTypeName,
            Array or ArrayLangValue => "array",
            IDictionary or DictionaryLangValue => "dict",
            IList or ListLangValue => "list",
            TupleLangValue or ITuple => "tuple",
            LangValueType langValue => TypeChecker.GetLangValueType(langValue),
            _ => unwrapped.GetType().Name
        };
    }

    /// <summary>注解里是否还残留未替换的单字母泛型形参（如 T、U）。</summary>
    public static bool ContainsUnresolvedGenericParameter(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return false;
        var text = annotation;
        for (var index = 0; index < text.Length; index++)
        {
            if (!char.IsLetter(text[index]) && text[index] != '_') continue;
            var start = index;
            while (index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] == '_'))
            {
                index++;
            }

            if (index - start == 1 && char.IsUpper(text[start]) &&
                !IsKnownUserType(text[start..index])) return true;
        }

        return false;
    }

    internal static string TrimAnnotation(string text) =>
        text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]))
            ? text.Trim()
            : text;

    private static bool HasTypeSyntaxSeparator(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            var ch = text[index];
            if (ch is '|' or '&' or '<' or '[' or '?') return true;
        }

        return false;
    }

    private static bool TryMatchSimpleNamed(object? value, string typeName, out bool result)
    {
        result = false;
        var unwrapped = UnwrapScalar(value);
        switch (typeName)
        {
            case "int":
            case "int32":
            case "integer":
                result = IsIntLike(unwrapped);
                return true;
            case "int64":
            case "long":
                result = unwrapped is int or long or IntLangValue;
                return true;
            case "double":
            case "float":
            case "number":
            case "decimal":
                result = unwrapped is double or float or decimal or int or long or DoubleLangValue;
                return true;
            case "string":
            case "str":
                result = unwrapped is string or StringLangValue;
                return true;
            case "bool":
            case "boolean":
                result = unwrapped is bool or BoolLangValue;
                return true;
            case "char":
                result = unwrapped is char or CharLangValue;
                return true;
            case "list":
                result = unwrapped is List<object?> or ListLangValue or (IList and not Array);
                return true;
            case "array":
                result = unwrapped is Array or ArrayLangValue;
                return true;
            case "dict":
            case "dictionary":
                result = unwrapped is IDictionary or DictionaryLangValue;
                return true;
            case "tuple":
                result = unwrapped is TupleLangValue or ITuple || VmTupleShape.TryGetElements(unwrapped, out _);
                return true;
            case "null":
                result = IsNullValue(unwrapped);
                return true;
            case "function":
            case "async_func":
                result = unwrapped is IlCallable or IlCallableFuncLangValue or Delegate or FuncLangValue;
                return true;
            case "any":
            case "object":
            case "dynamic":
            case "void":
                result = true;
                return true;
            default:
                return false;
        }
    }

    private static bool IsCallableValue(object? value)
    {
        var unwrapped = UnwrapScalar(value);
        return unwrapped is IlCallable or IlCallableFuncLangValue or Delegate or FuncLangValue;
    }

    /// <summary>注解是否为 <c>int</c> 或 <c>int?</c>（含别名展开与 <c>const</c> 前缀）。</summary>
    internal static bool IsIntAnnotation(string? annotation)
    {
        if (annotation is null or "int") return annotation is not null;
        var text = TrimAnnotation(TypeAliasRuntime.ExpandAnnotation(annotation));
        if (text.StartsWith("const ", StringComparison.OrdinalIgnoreCase)) text = text["const ".Length..].Trim();
        return text.TrimEnd('?').ToLowerInvariant() is "int" or "int32" or "integer";
    }

    private static bool IsIntLike(object? value) =>
        value is int or long or short or byte or sbyte or uint or ulong or ushort
            or IntLangValue;

    private static bool MatchesNamed(object? value, string typeName)
    {
        var lower = typeName.ToLowerInvariant();
        switch (lower)
        {
            case "int":
            case "int32":
            case "integer":
                return IsIntLike(value);
            case "int64":
            case "long":
                return value is int or long or IntLangValue;
            case "double":
            case "float":
            case "number":
            case "decimal":
                return value is double or float or decimal or int or long or DoubleLangValue;
            case "string":
            case "str":
                return value is string or StringLangValue;
            case "bool":
            case "boolean":
                return value is bool or BoolLangValue;
            case "char":
                return value is char or CharLangValue;
            case "list":
                return value is List<object?> or ListLangValue or (IList and not Array);
            case "array":
                return value is Array or ArrayLangValue;
            case "dict":
            case "dictionary":
                return value is IDictionary or DictionaryLangValue;
            case "tuple":
                return value is TupleLangValue or ITuple || VmTupleShape.TryGetElements(value, out _);
            case "null":
                return IsNullValue(value);
            case "function":
            case "async_func":
                return value is IlCallable or IlCallableFuncLangValue or Delegate or FuncLangValue;
        }

        if (value is IlClassInstance classInstance) return classInstance.IsAssignableTo(typeName);
        if (value is BytecodeObjectInstance vmObject)
            return vmObject.Layout?.IsAssignableTo(typeName) == true ||
                   string.Equals(vmObject.ClassName, typeName, StringComparison.Ordinal);
        if (value is EnumLangValue enumValue)
            return string.Equals(enumValue.EnumTypeName, typeName, StringComparison.Ordinal);
        if (value is NativeAnyLangValue nativeAny)
        {
            if (nativeAny.GetNativeObject() is IlClassInstance nativeClass)
                return nativeClass.IsAssignableTo(typeName);
            if (nativeAny.GetNativeObject() is BytecodeObjectInstance nativeVm)
                return nativeVm.Layout?.IsAssignableTo(typeName) == true ||
                       string.Equals(nativeVm.ClassName, typeName, StringComparison.Ordinal);
        }
        if (value is LangValueType langValue)
            return string.Equals(TypeChecker.GetLangValueType(langValue), typeName, StringComparison.Ordinal);
        return value is not null && string.Equals(value.GetType().Name, typeName, StringComparison.Ordinal);
    }

    private static bool IsNullValue(object? value) => value is null or NullLangValue or VoidLangValue;

    private static object? UnwrapScalar(object? value) => value switch
    {
        NullLangValue or VoidLangValue => null,
        BoolLangValue boolValue => boolValue.Value,
        IntLangValue intValue => intValue.Value,
        DoubleLangValue doubleValue => doubleValue.Value,
        StringLangValue stringValue => stringValue.Value,
        CharLangValue charValue => charValue.Value,
        _ => value
    };

    private static List<object?>? GetListItems(object? value)
    {
        switch (value)
        {
            case List<object?> list:
                return list;
            case object?[] array:
                return [.. array];
            case ListLangValue langList:
                return [.. langList.Values.Cast<object?>()];
            case ArrayLangValue langArray:
                return [.. langArray.RunResult.Cast<object?>()];
            case Array array:
                return [.. array.Cast<object?>()];
            case IList rawList:
                return [.. rawList.Cast<object?>()];
            default:
                return null;
        }
    }

    private static List<object?>? GetTupleItems(object? value)
    {
        switch (value)
        {
            case TupleLangValue langTuple:
                return [.. langTuple.ItemValues.Cast<object?>()];
            case System.Runtime.CompilerServices.ITuple tuple:
            {
                var items = new List<object?>(tuple.Length);
                for (var index = 0; index < tuple.Length; index++)
                    items.Add(tuple[index]);
                return items;
            }
            default:
                return null;
        }
    }

    private static List<(object? Key, object? Value)>? GetDictionaryEntries(object? value)
    {
        switch (value)
        {
            case DictionaryLangValue langDict:
            {
                var result = new List<(object? Key, object? Value)>(langDict.Value.Count);
                for (var index = 0; index < langDict.Value.Count; index++)
                {
                    var pair = langDict.Value[index];
                    result.Add((pair.Key, pair.Value));
                }

                return result;
            }
            case IDictionary dictionary:
            {
                var result = new List<(object? Key, object? Value)>();
                foreach (DictionaryEntry entry in dictionary)
                    result.Add((entry.Key, entry.Value));
                return result;
            }
            default:
                return null;
        }
    }
}
