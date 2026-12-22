using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Runtime;

namespace Old8Lang.Semantic;

/// <summary>
/// Bridges Stage 3's read-only semantic analyzer onto the runtime registries and
/// shared type-system primitives instead of maintaining a second built-in table.
/// </summary>
internal static class RuntimeSemanticBridge
{
    private static readonly Lazy<bool> Initialized = new(() =>
    {
        GlobalFunctionInitializer.Initialize();
        InstanceMethodInitializer.EnsureInitialized();
        return true;
    });

    public static void EnsureInitialized() => _ = Initialized.Value;

    public static bool HasGlobalFunction(string name)
    {
        EnsureInitialized();
        return GlobalFunctionRegistry.Instance.HasFunction(name);
    }

    public static StaticType ResolveGlobalReturnType(string name, IReadOnlyList<LangExpression> arguments)
    {
        EnsureInitialized();
        var registry = GlobalFunctionRegistry.Instance;
        var parameterList = arguments.ToList();
        var function = registry.ResolveFunction(name, parameterList, null) ?? registry.TryGetFunction(name);
        if (function is null) return StaticType.Unknown;
        try
        {
            var clr = function.DeclaredReturnType ?? function.GetReturnType(parameterList, new LocalManager());
            return FromClrReturn(clr, null);
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return StaticType.Unknown;
        }
    }

    public static IReadOnlyList<string> GetInstanceMethodNames(StaticType receiverType)
    {
        EnsureInitialized();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var target in GetRuntimeTargetTypes(receiverType))
        {
            foreach (var name in InstanceMethodRegistry.Instance.GetMethodNames(target))
                names.Add(name);
        }

        return [.. names];
    }

    public static bool TryResolveInstanceMethod(
        StaticType receiverType,
        string methodName,
        IReadOnlyList<LangExpression> arguments,
        StaticType? projectedElement,
        out StaticType returnType,
        out string? providerName)
    {
        EnsureInitialized();
        returnType = StaticType.Unknown;
        providerName = null;
        var registry = InstanceMethodRegistry.Instance;
        var argumentList = arguments.ToList();
        foreach (var target in GetRuntimeTargetTypes(receiverType))
        {
            var group = registry.GetOverloadGroup(target, methodName);
            if (group is null) continue;
            var overloads = group.GetAllOverloads();
            var method = overloads.FirstOrDefault(m => AcceptsArity(m, argumentList.Count)) ??
                         overloads.FirstOrDefault();
            if (method is null) continue;

            providerName = $"{target.FullName}.{methodName}";
            Type? clr;
            try
            {
                clr = method.GetReturnType(target, argumentList, new LocalManager());
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                clr = method.DeclaredReturnType;
            }

            if (receiverType.IsDict && methodName.Equals("Keys", StringComparison.OrdinalIgnoreCase))
                returnType = new StaticType("list", [receiverType.KeyType]);
            else if (receiverType.IsDict && methodName.Equals("Values", StringComparison.OrdinalIgnoreCase))
                returnType = new StaticType("list", [receiverType.ValueType]);
            else
            {
                returnType = FromClrReturn(clr, receiverType, projectedElement, methodName);
                if (receiverType.IsDict && methodName.Equals("Get", StringComparison.OrdinalIgnoreCase))
                    returnType = returnType.AsNullable();
            }
            return true;
        }

        return false;
    }

    public static StaticType FromClrReturn(
        Type? clr,
        StaticType? receiverType,
        StaticType? projectedElement = null,
        string? methodName = null)
    {
        if (clr is null) return StaticType.Unknown;
        if (clr == typeof(void) || clr == typeof(VoidLangValue)) return StaticType.Void;
        if (clr == typeof(bool)) return StaticType.Bool;
        if (clr == typeof(int) || clr == typeof(long) || clr == typeof(short) || clr == typeof(byte))
            return StaticType.Int;
        if (clr == typeof(double) || clr == typeof(float) || clr == typeof(decimal))
            return StaticType.Double;
        if (clr == typeof(string)) return StaticType.String;
        if (clr == typeof(char)) return StaticType.Char;
        if (clr == typeof(TaskLangValue)) return new StaticType("task", [receiverType?.ElementType ?? StaticType.Unknown]);
        if (clr == typeof(DictionaryLangValue) ||
            (clr.IsGenericType && clr.GetGenericTypeDefinition() == typeof(Dictionary<,>)))
        {
            return receiverType?.IsDict == true
                ? new StaticType("dict", [receiverType.KeyType, receiverType.ValueType])
                : new StaticType("dict", [StaticType.Unknown, StaticType.Unknown]);
        }

        if (clr == typeof(ListLangValue) || clr == typeof(ArrayLangValue) || typeof(IEnumerable<object?>).IsAssignableFrom(clr) ||
            (clr.IsGenericType && clr.GetGenericTypeDefinition() == typeof(List<>)))
        {
            var element = projectedElement ?? receiverType?.ElementType ?? StaticType.Unknown;
            return new StaticType("list", [element]);
        }

        if (clr == typeof(LazySequenceLangValue) || clr == typeof(NativeLazySequenceValue))
        {
            var element = projectedElement ?? receiverType?.ElementType ?? StaticType.Unknown;
            return new StaticType("lazy", [element]);
        }

        if (clr == typeof(TupleLangValue))
            return receiverType?.IsTuple == true ? receiverType : new StaticType("tuple");

        if (clr == typeof(StringLangValue)) return StaticType.String;
        if (clr == typeof(IntLangValue)) return StaticType.Int;
        if (clr == typeof(DoubleLangValue)) return StaticType.Double;
        if (clr == typeof(BoolLangValue)) return StaticType.Bool;
        if (clr == typeof(CharLangValue)) return StaticType.Char;

        var elementFallback = projectedElement ?? (receiverType is { IsList: true } or { IsLazy: true }
            ? receiverType.ElementType
            : receiverType is { IsDict: true }
                ? receiverType.ValueType
                : StaticType.Unknown);
        if (receiverType?.IsNullable == false &&
            methodName is not null &&
            methodName.EndsWith("OrDefault", StringComparison.OrdinalIgnoreCase))
        {
            return elementFallback.AsNullable();
        }

        return elementFallback;
    }

    public static IReadOnlyList<Type> GetRuntimeTargetTypes(StaticType receiverType)
    {
        if (receiverType.IsNullable) receiverType = receiverType.NonNullable();
        var targets = new List<Type>();
        if (receiverType.IsList || receiverType.IsLazy)
        {
            targets.Add(typeof(ListLangValue));
            targets.Add(typeof(LazySequenceLangValue));
            targets.Add(typeof(NativeLazySequenceValue));
            targets.Add(typeof(ArrayLangValue));
            targets.Add(typeof(TupleLangValue));
            targets.Add(typeof(IEnumerable<LangValueType>));
        }

        if (receiverType.IsDict) targets.Add(typeof(DictionaryLangValue));
        if (receiverType.IsTask) targets.Add(typeof(TaskLangValue));
        if (receiverType.IsTuple) targets.Add(typeof(TupleLangValue));
        if (receiverType.Name.Equals("string", StringComparison.OrdinalIgnoreCase))
            targets.Add(typeof(StringLangValue));
        else if (receiverType.Name.Equals("int", StringComparison.OrdinalIgnoreCase))
            targets.Add(typeof(IntLangValue));
        else if (receiverType.Name.Equals("double", StringComparison.OrdinalIgnoreCase))
            targets.Add(typeof(DoubleLangValue));
        else if (receiverType.Name.Equals("bool", StringComparison.OrdinalIgnoreCase))
            targets.Add(typeof(BoolLangValue));
        else if (receiverType.Name.Equals("char", StringComparison.OrdinalIgnoreCase))
            targets.Add(typeof(CharLangValue));

        return [.. targets.Distinct()];
    }

    private static bool AcceptsArity(IInstanceMethod method, int count) =>
        count >= method.MinParameterCount && (method.MaxParameterCount < 0 || count <= method.MaxParameterCount);
}
