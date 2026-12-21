using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Runtime;

/// <summary>
/// 惰性序列实例方法在原生值后端（IL/VM）的共享入口。
/// IL 静态/动态调用与 VM 原生调用都复用 <see cref="NativeLazySequenceRuntime"/>，
/// 不把接收者转回列表，也不回退解释器。
/// </summary>
public static class LazySequenceInstanceRuntime
{
    private static Func<object?, object?[], object?> VmInvoker()
    {
        var vm = VMContext.CurrentVM
                 ?? throw new InvalidOperationException("虚拟机上下文未初始化");
        return (callable, arguments) => vm.CallFunctionObject(callable, arguments);
    }

    private static Func<object?, IEnumerable<object?>?> VmSourceEnumerator()
    {
        var vm = VMContext.CurrentVM
                 ?? throw new InvalidOperationException("虚拟机上下文未初始化");
        return source => vm.EnumerateSequenceSource(source);
    }

    public static NativeLazySequenceValue AsLazyVm(object? source) =>
        NativeLazySequenceRuntime.AsLazy(source, VmSourceEnumerator());

    public static NativeLazySequenceValue AsLazy(object? source) =>
        NativeLazySequenceRuntime.AsLazy(source);

    public static NativeLazySequenceValue Where(object? source, object? predicate) =>
        NativeLazySequenceRuntime.Where(source, predicate);

    public static NativeLazySequenceValue Select(object? source, object? selector) =>
        NativeLazySequenceRuntime.Select(source, selector);

    public static NativeLazySequenceValue SelectMany(object? source, object? selector) =>
        NativeLazySequenceRuntime.SelectMany(source, selector);

    public static NativeLazySequenceValue Take(object? source, object? count) =>
        NativeLazySequenceRuntime.Take(source, LazySequenceLanguageRuntime.ToIntCount(count, "Take"));

    public static NativeLazySequenceValue Skip(object? source, object? count) =>
        NativeLazySequenceRuntime.Skip(source, LazySequenceLanguageRuntime.ToIntCount(count, "Skip"));

    public static List<object?> ToList(object? source) => NativeLazySequenceRuntime.ToList(source);

    public static bool AnyNoPredicate(object? source) =>
        NativeLazySequenceRuntime.Any(source, null);

    public static bool AnyPredicate(object? source, object? predicate)
    {
        if (predicate is null)
        {
            throw new TypeError(new SourcePosition(),
                "类型不匹配: Any 的回调必须是函数，但得到 null");
        }

        LazySequenceCallbacks.EnsureCallable(predicate, "Any");
        return NativeLazySequenceRuntime.Any(source, predicate);
    }

    public static object? Fold(object? source, object? accumulator) =>
        NativeLazySequenceRuntime.Fold(source, accumulator);

    public static VoidLangValue ForEach(object? source, object? action)
    {
        LazySequenceCallbacks.EnsureCallable(action, "ForEach");
        NativeLazySequenceRuntime.ForEach(source, action);
        return VoidLangValue.Instance;
    }

    public static NativeLazySequenceValue WhereVm(object? source, object? predicate) =>
        NativeLazySequenceRuntime.Where(source, predicate, VmInvoker(), VmSourceEnumerator());

    public static NativeLazySequenceValue SelectVm(object? source, object? selector) =>
        NativeLazySequenceRuntime.Select(source, selector, VmInvoker(), VmSourceEnumerator());

    public static NativeLazySequenceValue SelectManyVm(object? source, object? selector) =>
        NativeLazySequenceRuntime.SelectMany(source, selector, VmInvoker(), VmSourceEnumerator());

    public static NativeLazySequenceValue TakeVm(object? source, object? count) =>
        NativeLazySequenceRuntime.Take(source, LazySequenceLanguageRuntime.ToIntCount(count, "Take"),
            VmSourceEnumerator());

    public static NativeLazySequenceValue SkipVm(object? source, object? count) =>
        NativeLazySequenceRuntime.Skip(source, LazySequenceLanguageRuntime.ToIntCount(count, "Skip"),
            VmSourceEnumerator());

    public static List<object?> ToListVm(object? source) =>
        NativeLazySequenceRuntime.ToList(source, VmSourceEnumerator());

    public static bool AnyNoPredicateVm(object? source) =>
        NativeLazySequenceRuntime.Any(source, null, VmInvoker(), VmSourceEnumerator());

    public static bool AnyPredicateVm(object? source, object? predicate)
    {
        if (predicate is null)
        {
            throw new TypeError(new SourcePosition(),
                "类型不匹配: Any 的回调必须是函数，但得到 null");
        }

        return NativeLazySequenceRuntime.Any(source, predicate, VmInvoker(), VmSourceEnumerator());
    }

    public static object? FoldVm(object? source, object? accumulator) =>
        NativeLazySequenceRuntime.Fold(source, accumulator, VmInvoker(), VmSourceEnumerator());

    public static VoidLangValue ForEachVm(object? source, object? action)
    {
        NativeLazySequenceRuntime.ForEach(source, action, VmInvoker(), VmSourceEnumerator());
        return VoidLangValue.Instance;
    }

    public static NativeLazySequenceValue DistinctBy(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.DistinctBy(source, keySelector);

    public static object? MinBy(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.MinBy(source, keySelector);

    public static object? MaxBy(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.MaxBy(source, keySelector);

    public static NativeOrderedSequenceValue OrderBy(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.OrderBy(source, keySelector);

    public static NativeOrderedSequenceValue OrderByDescending(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.OrderByDescending(source, keySelector);

    public static NativeOrderedSequenceValue ThenBy(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.ThenBy(source, keySelector);

    public static NativeOrderedSequenceValue ThenByDescending(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.ThenBy(source, keySelector, descending: true);

    public static Dictionary<object, int> CountBy(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.CountBy(source, keySelector);

    public static Dictionary<object, object?> ToDictionary(object? source, object? keySelector, object? valueSelector) =>
        NativeLazySequenceRuntime.ToDictionary(source, keySelector, valueSelector);

    public static Dictionary<object, object?> ToLookup(object? source, object? keySelector, object? valueSelector) =>
        NativeLazySequenceRuntime.ToLookup(source, keySelector, valueSelector);

    public static NativeLazySequenceValue WhereNotNull(object? source) =>
        NativeLazySequenceRuntime.WhereNotNull(source);

    public static NativeLazySequenceValue SelectNotNull(object? source, object? selector) =>
        NativeLazySequenceRuntime.SelectNotNull(source, selector);

    public static object SumNoSelector(object? source) =>
        NativeLazySequenceRuntime.Sum(source);

    public static object SumWithSelector(object? source, object? selector) =>
        NativeLazySequenceRuntime.Sum(source, selector);

    public static NativeLazySequenceValue DistinctByVm(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.DistinctBy(source, keySelector, VmInvoker(), VmSourceEnumerator());

    public static object? MinByVm(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.MinBy(source, keySelector, VmInvoker(), VmSourceEnumerator());

    public static object? MaxByVm(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.MaxBy(source, keySelector, VmInvoker(), VmSourceEnumerator());

    public static NativeOrderedSequenceValue OrderByVm(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.OrderBy(source, keySelector, VmInvoker(), VmSourceEnumerator());

    public static NativeOrderedSequenceValue OrderByDescendingVm(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.OrderByDescending(source, keySelector, VmInvoker(), VmSourceEnumerator());

    public static NativeOrderedSequenceValue ThenByVm(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.ThenBy(source, keySelector, VmInvoker(), VmSourceEnumerator());

    public static NativeOrderedSequenceValue ThenByDescendingVm(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.ThenBy(source, keySelector, VmInvoker(), VmSourceEnumerator(), descending: true);

    public static Dictionary<object, int> CountByVm(object? source, object? keySelector) =>
        NativeLazySequenceRuntime.CountBy(source, keySelector, VmInvoker(), VmSourceEnumerator());

    public static Dictionary<object, object?> ToDictionaryVm(object? source, object? keySelector, object? valueSelector) =>
        NativeLazySequenceRuntime.ToDictionary(source, keySelector, valueSelector, VmInvoker(), VmSourceEnumerator());

    public static Dictionary<object, object?> ToLookupVm(object? source, object? keySelector, object? valueSelector) =>
        NativeLazySequenceRuntime.ToLookup(source, keySelector, valueSelector, VmInvoker(), VmSourceEnumerator());

    public static NativeLazySequenceValue WhereNotNullVm(object? source) =>
        NativeLazySequenceRuntime.WhereNotNull(source, VmSourceEnumerator());

    public static NativeLazySequenceValue SelectNotNullVm(object? source, object? selector) =>
        NativeLazySequenceRuntime.SelectNotNull(source, selector, VmInvoker(), VmSourceEnumerator());

    public static object SumNoSelectorVm(object? source) =>
        NativeLazySequenceRuntime.Sum(source, null, VmInvoker(), VmSourceEnumerator());

    public static object SumWithSelectorVm(object? source, object? selector) =>
        NativeLazySequenceRuntime.Sum(source, selector, VmInvoker(), VmSourceEnumerator());

    public static NativeLazySequenceValue OfType(object? source, string typeName) =>
        NativeLazySequenceRuntime.OfType(source, typeName);

    public static NativeLazySequenceValue OfTypeVm(object? source, string typeName) =>
        NativeLazySequenceRuntime.OfType(source, typeName, VmSourceEnumerator());

    public static object? Random(object? source) =>
        NativeLazySequenceRuntime.Random(source);

    public static object? RandomVm(object? source) =>
        NativeLazySequenceRuntime.Random(source, VmSourceEnumerator());

    public static List<object?> Shuffle(object? source) =>
        NativeLazySequenceRuntime.Shuffle(source);

    public static List<object?> ShuffleVm(object? source) =>
        NativeLazySequenceRuntime.Shuffle(source, VmSourceEnumerator());

    public static bool IsLazyReceiver(object? receiver) =>
        receiver is NativeLazySequenceValue or Old8Lang.Runtime.IlSupport.IlSyncGenerator;

    /// <summary>动态接收者（静态类型 object）的分派入口；方法名未知时按语言方法未找到报错。</summary>
    public static object? InvokeDynamic(object? receiver, string methodName, object?[] arguments)
    {
        return methodName switch
        {
            "AsLazy" when arguments.Length == 0 => AsLazy(receiver),
            "Where" when arguments.Length == 1 => Where(receiver, arguments[0]),
            "Select" when arguments.Length == 1 => Select(receiver, arguments[0]),
            "SelectMany" when arguments.Length == 1 => SelectMany(receiver, arguments[0]),
            "Take" when arguments.Length == 1 => Take(receiver, arguments[0]),
            "Skip" when arguments.Length == 1 => Skip(receiver, arguments[0]),
            "ToList" when arguments.Length == 0 => ToList(receiver),
            "Any" when arguments.Length == 0 => AnyNoPredicate(receiver),
            "Any" when arguments.Length == 1 => AnyPredicate(receiver, arguments[0]),
            "Fold" when arguments.Length == 1 => Fold(receiver, arguments[0]),
            "ForEach" when arguments.Length == 1 => ForEach(receiver, arguments[0]),
            "DistinctBy" when arguments.Length == 1 => DistinctBy(receiver, arguments[0]),
            "MinBy" when arguments.Length == 1 => MinBy(receiver, arguments[0]),
            "MaxBy" when arguments.Length == 1 => MaxBy(receiver, arguments[0]),
            "OrderBy" when arguments.Length == 1 => OrderBy(receiver, arguments[0]),
            "OrderByDescending" when arguments.Length == 1 => OrderByDescending(receiver, arguments[0]),
            "ThenBy" when arguments.Length == 1 => ThenBy(receiver, arguments[0]),
            "ThenByDescending" when arguments.Length == 1 => ThenByDescending(receiver, arguments[0]),
            "CountBy" when arguments.Length == 1 => CountBy(receiver, arguments[0]),
            "ToDictionary" when arguments.Length == 2 => ToDictionary(receiver, arguments[0], arguments[1]),
            "ToLookup" when arguments.Length == 2 => ToLookup(receiver, arguments[0], arguments[1]),
            "WhereNotNull" when arguments.Length == 0 => WhereNotNull(receiver),
            "SelectNotNull" when arguments.Length == 1 => SelectNotNull(receiver, arguments[0]),
            "Sum" when arguments.Length == 0 => SumNoSelector(receiver),
            "Sum" when arguments.Length == 1 => SumWithSelector(receiver, arguments[0]),
            "Random" when arguments.Length == 0 => Random(receiver),
            "Shuffle" when arguments.Length == 0 => Shuffle(receiver),
            _ => throw new MethodNotFoundError(new SourcePosition(), methodName,
                receiver?.GetType().Name ?? "null")
        };
    }

    public static object?[] ReorderNamedArguments(string methodName, object?[] positional,
        string?[]? namedNames, object?[]? namedValues)
    {
        if (!LazySequenceCatalog.TryGet(methodName, out var descriptor))
        {
            return positional;
        }

        var names = namedNames ?? [];
        var values = namedValues ?? [];
        if (names.Length != values.Length)
        {
            throw new ArgumentError(new SourcePosition(), "命名参数数量不一致");
        }

        var slots = new object?[descriptor.ParameterNames.Length];
        var filled = new bool[slots.Length];
        if (positional.Length > slots.Length)
        {
            throw new ArgumentError(new SourcePosition(),
                $"方法 '{methodName}' 最多接受 {descriptor.MaxParameterCount} 个参数，但提供了 {positional.Length} 个");
        }

        for (var i = 0; i < positional.Length; i++)
        {
            slots[i] = positional[i];
            filled[i] = true;
        }

        for (var i = 0; i < names.Length; i++)
        {
            var name = names[i] ?? string.Empty;
            var index = Array.IndexOf(descriptor.ParameterNames, name);
            if (index < 0)
            {
                throw new ArgumentError(new SourcePosition(),
                    $"方法 '{methodName}' 没有名为 '{name}' 的参数");
            }

            if (filled[index])
            {
                throw new ArgumentError(new SourcePosition(),
                    $"参数 '{name}' 已经通过位置参数提供");
            }

            slots[index] = values[i];
            filled[index] = true;
        }

        for (var i = 0; i < descriptor.MinParameterCount; i++)
        {
            if (!filled[i])
            {
                throw new ArgumentError(new SourcePosition(),
                    $"方法 '{methodName}' 的必需参数 '{descriptor.ParameterNames[i]}' 未提供");
            }
        }

        var ordered = new List<object?>();
        for (var i = 0; i < slots.Length; i++)
        {
            if (filled[i]) ordered.Add(slots[i]);
        }

        return [.. ordered];
    }

    /// <summary>IL 命名参数调用：先按源码顺序求值，再按形参名重排并分派。</summary>
    public static object? InvokeNamedSourceOrder(object? receiver, string methodName, int positionalCount,
        object?[] sourceOrderValues, string[] namedNames)
    {
        var positional = sourceOrderValues[..positionalCount];
        var namedValues = sourceOrderValues[positionalCount..];
        var ordered = ReorderNamedArguments(methodName, positional, namedNames, namedValues);
        return InvokeDynamic(receiver, methodName, ordered);
    }

    public static object? InvokeDynamicNamed(object? receiver, string methodName, object?[] positional,
        string?[]? namedNames, object?[]? namedValues)
    {
        if (methodName == "AsLazy")
        {
            if (positional.Length != 0 || namedNames is { Length: > 0 } || namedValues is { Length: > 0 })
            {
                throw new ArgumentError(new SourcePosition(), "AsLazy 不接受参数");
            }

            return AsLazy(receiver);
        }

        if (!LazySequenceCatalog.TryGet(methodName, out _))
        {
            return InvokeDynamic(receiver, methodName, positional);
        }

        return InvokeDynamic(receiver, methodName,
            ReorderNamedArguments(methodName, positional, namedNames, namedValues));
    }
}
