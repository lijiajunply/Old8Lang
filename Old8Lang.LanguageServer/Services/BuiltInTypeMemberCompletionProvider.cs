using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Runtime;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 从运行时 <see cref="InstanceMethodRegistry"/> 读取基础类型与通用值实例方法，
/// 为补全和类型推断提供与解释器/IL/VM 一致的成员符号，避免语言服务再维护一份方法表。
/// </summary>
public static class BuiltInTypeMemberCompletionProvider
{
    public const string SyntheticUri = "old8lang://builtin/type";

    private static readonly Dictionary<string, Type> RuntimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["int"] = typeof(IntLangValue),
        ["double"] = typeof(DoubleLangValue),
        ["string"] = typeof(StringLangValue),
        ["bool"] = typeof(BoolLangValue),
        ["char"] = typeof(CharLangValue),
        ["dict"] = typeof(DictionaryLangValue),
        ["dictionary"] = typeof(DictionaryLangValue),
        ["tuple"] = typeof(TupleLangValue),
        ["type"] = typeof(TypeLangValue)
    };

    public static bool TryResolveTypeSymbol(string? typeName, out SymbolInfo symbol)
    {
        symbol = null!;
        var normalized = TypeResolver.NormalizeTypeName(typeName);
        if (string.IsNullOrEmpty(normalized) ||
            !RuntimeTypes.TryGetValue(normalized, out var runtimeType))
        {
            return false;
        }

        symbol = BuildTypeSymbol(normalized, runtimeType);
        return true;
    }

    /// <summary>任意已声明值（动态类型变量、未注解参数）可用的通用实例方法。</summary>
    public static SymbolInfo BuildAnyValueSymbol() =>
        BuildTypeSymbol("any", typeof(LangValueType));

    private static SymbolInfo BuildTypeSymbol(string languageTypeName, Type runtimeType)
    {
        InstanceMethodInitializer.EnsureInitialized();
        var location = new SourceLocation
        {
            Uri = SyntheticUri,
            Line = 0,
            Column = 0,
            EndLine = 0,
            EndColumn = 0
        };
        var symbol = new SymbolInfo
        {
            Name = languageTypeName,
            Kind = SymbolKind.Class,
            Type = languageTypeName,
            Location = location,
            Documentation = $"内置类型 {languageTypeName}",
            IsSynthetic = true
        };

        var registry = InstanceMethodRegistry.Instance;
        foreach (var methodName in registry.GetMethodNames(runtimeType).OrderBy(name => name, StringComparer.Ordinal))
        {
            var group = registry.GetOverloadGroup(runtimeType, methodName);
            if (group is null)
            {
                continue;
            }

            var overloads = group.GetAllOverloads();
            var method = overloads.FirstOrDefault(item => !item.IsExtensionMethod) ?? overloads.FirstOrDefault();
            if (method is null)
            {
                continue;
            }

            symbol.Members[methodName] = new SymbolInfo
            {
                Name = methodName,
                Kind = SymbolKind.Method,
                Type = ResolveReturnType(method, runtimeType),
                Location = location,
                Parameters = BuildParameters(method, location),
                Parent = symbol,
                Documentation = method.Documentation,
                AccessModifier = AccessModifier.Public
            };
        }

        return symbol;
    }

    private static List<SymbolInfo> BuildParameters(IInstanceMethod method, SourceLocation location)
    {
        var parameters = new List<SymbolInfo>();
        var min = Math.Max(0, method.MinParameterCount);
        var max = method.MaxParameterCount;
        var names = method.ParameterNames;
        if (names is { Length: > 0 })
        {
            for (var i = 0; i < names.Length; i++)
            {
                parameters.Add(CreateParameter(
                    names[i],
                    method.ParameterTypes is { } types && i < types.Length ? types[i] : null,
                    i >= min,
                    location));
            }

            return parameters;
        }

        if (min == 0 && max == 0)
        {
            return parameters;
        }

        var total = max < 0 ? min : Math.Clamp(max, min, Math.Max(min, 4));
        for (var i = 0; i < total; i++)
        {
            var type = method.ParameterTypes is { } types && i < types.Length ? types[i] : null;
            parameters.Add(CreateParameter($"arg{i + 1}", type, i >= min, location));
        }

        return parameters;
    }

    private static SymbolInfo CreateParameter(
        string name,
        Type? clrType,
        bool hasDefault,
        SourceLocation location) => new()
    {
        Name = string.IsNullOrWhiteSpace(name) ? "arg" : name,
        Kind = SymbolKind.Parameter,
        Type = MapClrTypeName(clrType) ?? "any",
        Location = location,
        HasDefaultValue = hasDefault
    };

    private static string ResolveReturnType(IInstanceMethod method, Type runtimeType)
    {
        Type? clr = method.DeclaredReturnType;
        if (clr is null)
        {
            try
            {
                clr = method.GetReturnType(runtimeType, [], new LocalManager());
            }
            catch (Exception caughtException) when (caughtException is System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException or System.Reflection.ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException)
            {
                clr = null;
            }
        }

        return MapClrTypeName(clr) ?? "any";
    }

    private static string? MapClrTypeName(Type? type)
    {
        if (type is null) return null;
        if (type == typeof(void) || type == typeof(VoidLangValue)) return "void";
        if (type == typeof(bool) || type == typeof(BoolLangValue)) return "bool";
        if (type == typeof(char) || type == typeof(CharLangValue)) return "char";
        if (type == typeof(string) || type == typeof(StringLangValue)) return "string";
        if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) ||
            type == typeof(IntLangValue)) return "int";
        if (type == typeof(double) || type == typeof(float) || type == typeof(decimal) ||
            type == typeof(DoubleLangValue)) return "double";
        if (type == typeof(ListLangValue)) return "list";
        if (type == typeof(ArrayLangValue)) return "array";
        if (type == typeof(DictionaryLangValue)) return "dict";
        if (type == typeof(TupleLangValue)) return "tuple";
        if (type == typeof(TaskLangValue)) return "task";
        if (type == typeof(LazySequenceLangValue) || type == typeof(NativeLazySequenceValue)) return "lazy";
        if (type == typeof(LangValueType) || type == typeof(object)) return "any";
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(List<>) || definition == typeof(IEnumerable<>)) return "list";
            if (definition == typeof(Dictionary<,>)) return "dict";
            if (definition == typeof(Task<>)) return "task";
        }

        return null;
    }
}
