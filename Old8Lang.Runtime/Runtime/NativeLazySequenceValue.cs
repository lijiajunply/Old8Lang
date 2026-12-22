using System.Collections;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.IlSupport;
using System.Globalization;

namespace Old8Lang.Runtime;

/// <summary>
/// 原生值后端的惰性序列值（IL 与虚拟机共用）。
/// 这两种后端的栈值是原生 CLR 对象而非语言值包装，因此按 <see cref="IEnumerable{T}"/>
/// （元素为 <see cref="object"/>）枚举，而不是走语言值序列。
/// </summary>
public class NativeLazySequenceValue(Func<IEnumerable<object?>> enumerate, bool isFinite = true) : IEnumerable<object?>
{
    private readonly Func<IEnumerable<object?>> _enumerate = enumerate;

    /// <summary>是否为已知有限来源；生成器等单次或未知来源为 false。</summary>
    public bool IsFinite { get; } = isFinite;

    /// <summary>获取一次新的枚举；序列本身不缓存元素。</summary>
    public IEnumerable<object?> Enumerate() => _enumerate();

    public IEnumerator<object?> GetEnumerator() => _enumerate().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString() => "Sequence(...)";
}

/// <summary>原生值后端的有序序列：保存待执行的排序键计划，首次消费时完整读取并稳定排序。</summary>
public sealed class NativeOrderedSequenceValue : NativeLazySequenceValue
{
    internal NativeOrderedSequenceValue(
        object? source,
        IReadOnlyList<(object? Selector, bool Descending)> keys,
        Func<object?, object?[], object?> invoke,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator,
        SourcePosition position)
        : base(() => EnumerateOrdered(source, keys, invoke, sourceEnumerator, position),
            NativeLazySequenceRuntime.IsKnownFiniteSource(source))
    {
        Source = source;
        Keys = keys;
        Invoke = invoke;
        SourceEnumerator = sourceEnumerator;
        Position = position;
    }

    internal object? Source { get; }
    internal IReadOnlyList<(object? Selector, bool Descending)> Keys { get; }
    internal Func<object?, object?[], object?> Invoke { get; }
    internal Func<object?, IEnumerable<object?>?>? SourceEnumerator { get; }
    internal SourcePosition Position { get; }

    internal NativeOrderedSequenceValue WithKey(object? selector, bool descending) =>
        new(Source, [.. Keys, (selector, descending)], Invoke, SourceEnumerator, Position);

    private static IEnumerable<object?> EnumerateOrdered(
        object? source,
        IReadOnlyList<(object? Selector, bool Descending)> keys,
        Func<object?, object?[], object?> invoke,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator,
        SourcePosition position)
    {
        var items = new List<object?>();
        foreach (var item in NativeLazySequenceRuntime.EnumerateSource(source, sourceEnumerator))
            items.Add(item);
        if (items.Count == 0 || keys.Count == 0)
        {
            foreach (var item in items) yield return item;
            yield break;
        }
        var keyValues = new object?[items.Count][];
        for (var i = 0; i < items.Count; i++)
        {
            keyValues[i] = new object?[keys.Count];
            for (var level = 0; level < keys.Count; level++)
            {
                LazySequenceCallbacks.EnsureCallable(keys[level].Selector, "OrderBy");
                keyValues[i][level] = invoke(keys[level].Selector, [items[i]]);
            }
        }

        var order = Enumerable.Range(0, items.Count).ToArray();
        Array.Sort(order, (a, b) =>
        {
            for (var level = 0; level < keys.Count; level++)
            {
                var cmp = NativeLazySequenceRuntime.CompareKeys(keyValues[a][level], keyValues[b][level], position);
                if (keys[level].Descending) cmp = -cmp;
                if (cmp != 0) return cmp;
            }
            return a.CompareTo(b);
        });
        foreach (var index in order) yield return items[index];
    }
}

/// <summary>
/// 原生值后端惰性推导式的共享驱动。
/// 来源、筛选与投影都是后端编译出的可调用值，统一经 <c>invoker</c> 调用，
/// 元素与循环变量保持后端原生表示。
/// </summary>
public static class NativeLazySequenceRuntime
{
    /// <summary>AsLazy：已是惰性序列时保持同一实例，否则包装为惰性枚举；不预读、不缓存。</summary>
    public static NativeLazySequenceValue AsLazy(
        object? source,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        if (source is NativeLazySequenceValue lazy) return lazy;
        return new NativeLazySequenceValue(() => EnumerateSource(source, sourceEnumerator),
            IsKnownFiniteSource(source));
    }

    internal static bool IsKnownFiniteSource(object? source) =>
        source is not NativeLazySequenceValue { IsFinite: false }
        && source is not IlSyncGenerator
        && source?.GetType().Name is not ("BytecodeGeneratorLangValue" or "GeneratorLangValue");
    /// <summary>
    /// 创建惰性推导式：外层来源已求值，其余回调在消费时执行。
    /// </summary>
    /// <param name="outerSource">已求值的外层来源</param>
    /// <param name="sourceProviders">每层来源提供者，第 0 层占位为 null</param>
    /// <param name="conditions">每层筛选条件，可为 null 占位</param>
    /// <param name="projection">投影回调</param>
    /// <param name="invoker">后端调用可调用值的钩子；为空时按原生委托调用</param>
    /// <param name="sourceEnumerator">后端额外的来源枚举钩子；返回 null 时走默认规则</param>
    public static NativeLazySequenceValue CreateComprehension(
        object? outerSource,
        object?[] sourceProviders,
        object?[] conditions,
        object? projection,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        if (sourceProviders.Length != conditions.Length || sourceProviders.Length == 0)
        {
            throw new ArgumentException("惰性推导式的回调数量不一致");
        }

        var levelCount = sourceProviders.Length;
        var invoke = invoker ?? DynamicDelegateInvoker.Invoke;
        return new NativeLazySequenceValue(() => EnumerateLevel(
            outerSource, sourceProviders, conditions, projection, invoke, sourceEnumerator,
            0, new object?[levelCount]), IsKnownFiniteSource(outerSource));
    }

    private static IEnumerable<object?> EnumerateLevel(
        object? outerSource,
        object?[] sourceProviders,
        object?[] conditions,
        object? projection,
        Func<object?, object?[], object?> invoke,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator,
        int index,
        object?[] active)
    {
        var source = index == 0 ? outerSource : Invoke(invoke, sourceProviders[index], active, index);

        foreach (var item in EnumerateSource(source, sourceEnumerator))
        {
            active[index] = item;

            var condition = conditions[index];
            if (condition is not null &&
                !LazySequenceCallbacks.ToConditionBool(Invoke(invoke, condition, active, index + 1)))
            {
                continue;
            }

            if (index + 1 < sourceProviders.Length)
            {
                foreach (var value in EnumerateLevel(
                             outerSource, sourceProviders, conditions, projection, invoke, sourceEnumerator,
                             index + 1, active))
                {
                    yield return value;
                }
            }
            else
            {
                yield return Invoke(invoke, projection, active, active.Length);
            }
        }
    }

    private static object? Invoke(
        Func<object?, object?[], object?> invoke,
        object? callable,
        object?[] active,
        int count)
    {
        var arguments = new object?[count];
        Array.Copy(active, arguments, count);
        return invoke(callable, arguments);
    }

    private static bool IsNull(object? value) => value is null or NullLangValue;

    private static bool KeysEqual(object? a, object? b)
    {
        if (a is null || b is null) return IsNull(a) && IsNull(b);
        if (a is LangValueType la && b is LangValueType lb) return la.Equal(lb);
        if (a is LangValueType lva) return lva.Equal(b as LangValueType);
        if (b is LangValueType) return b.Equals(a);
        if (IsNumber(a) && IsNumber(b)) return Convert.ToDouble(a, CultureInfo.InvariantCulture).Equals(Convert.ToDouble(b, CultureInfo.InvariantCulture));
        return Equals(a, b);
    }

    private static bool IsNumber(object? value) =>
        value is int or long or double or float or decimal or short or byte or uint or ulong or ushort or sbyte;

    private static double ToDouble(object? value) => value switch
    {
        LangValueType lv => Convert.ToDouble(lv.GetValue(), CultureInfo.InvariantCulture),
        _ => Convert.ToDouble(value, CultureInfo.InvariantCulture)
    };

    internal static int CompareKeys(object? a, object? b, SourcePosition position)
    {
        if (a is LangValueType la && b is LangValueType lb)
        {
            if (la.Equal(lb)) return 0;
            if (la.Less(lb)) return -1;
            if (la.Greater(lb)) return 1;
            return string.CompareOrdinal(la.ToString(), lb.ToString());
        }
        if (a is null || b is null) return a is null ? (b is null ? 0 : -1) : 1;
        if (IsNumber(a) && IsNumber(b)) return Convert.ToDouble(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(b, CultureInfo.InvariantCulture));
        if (a is string sa && b is string sb) return string.CompareOrdinal(sa, sb);
        if (a is IComparable ca)
        {
            try { return ca.CompareTo(b); }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
        }
        var aText = a.ToString();
        var bText = b.ToString();
        if (aText == bText) return 0;
        throw new InvalidOperationError(position, $"无法比较排序键 '{aText}' 与 '{bText}'");
    }

    public static NativeLazySequenceValue DistinctBy(
        object? source, object? keySelector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        LazySequenceCallbacks.EnsureCallable(keySelector, "DistinctBy");
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return new NativeLazySequenceValue(() => DistinctByIterator(source, keySelector, invoke, sourceEnumerator),
            IsKnownFiniteSource(source));
    }

    private static IEnumerable<object?> DistinctByIterator(
        object? source, object? keySelector, Func<object?, object?[], object?> invoke,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator)
    {
        var seen = new List<object?>();
        foreach (var item in EnumerateSource(source, sourceEnumerator))
        {
            var key = invoke(keySelector, [item]);
            if (seen.Any(k => KeysEqual(k, key))) continue;
            seen.Add(key);
            yield return item;
        }
    }

    public static object? MinBy(object? source, object? keySelector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null,
        SourcePosition position = default) =>
        MinByCore(source, keySelector, false, invoker, sourceEnumerator, position);

    public static object? MaxBy(object? source, object? keySelector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null,
        SourcePosition position = default) =>
        MinByCore(source, keySelector, true, invoker, sourceEnumerator, position);

    private static object? MinByCore(
        object? source, object? keySelector, bool max,
        Func<object?, object?[], object?>? invoker,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator,
        SourcePosition position)
    {
        var name = max ? "MaxBy" : "MinBy";
        LazySequenceCallbacks.EnsureCallable(keySelector, name);
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        using var enumerator = EnumerateSource(source, sourceEnumerator).GetEnumerator();
        if (!enumerator.MoveNext())
            throw new InvalidOperationError(position, "无法对空序列进行聚合操作");
        var bestItem = enumerator.Current;
        var bestKey = invoke(keySelector, [bestItem]);
        while (enumerator.MoveNext())
        {
            var item = enumerator.Current;
            var key = invoke(keySelector, [item]);
            var cmp = CompareKeys(key, bestKey, position);
            if ((max && cmp > 0) || (!max && cmp < 0))
            {
                bestItem = item;
                bestKey = key;
            }
        }
        return bestItem;
    }

    public static NativeOrderedSequenceValue OrderBy(
        object? source, object? keySelector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null,
        SourcePosition position = default)
    {
        LazySequenceCallbacks.EnsureCallable(keySelector, "OrderBy");
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return new NativeOrderedSequenceValue(source, [(keySelector, false)], invoke, sourceEnumerator, position);
    }

    public static NativeOrderedSequenceValue OrderByDescending(
        object? source, object? keySelector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null,
        SourcePosition position = default)
    {
        LazySequenceCallbacks.EnsureCallable(keySelector, "OrderByDescending");
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return new NativeOrderedSequenceValue(source, [(keySelector, true)], invoke, sourceEnumerator, position);
    }

    public static NativeOrderedSequenceValue ThenBy(
        object? source, object? keySelector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null,
        SourcePosition position = default,
        bool descending = false)
    {
        if (source is not NativeOrderedSequenceValue ordered)
            throw new InvalidOperationError(position, $"{ (descending ? "ThenByDescending" : "ThenBy") } 只能用于 OrderBy 返回的有序序列");
        LazySequenceCallbacks.EnsureCallable(keySelector, "ThenBy");
        return ordered.WithKey(keySelector, descending);
    }

    public static Dictionary<object, int> CountBy(object? source, object? keySelector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        LazySequenceCallbacks.EnsureCallable(keySelector, "CountBy");
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        var keys = new List<object?>();
        var counts = new List<int>();
        foreach (var item in EnumerateSource(source, sourceEnumerator))
        {
            var key = invoke(keySelector, [item]);
            var index = keys.FindIndex(k => KeysEqual(k, key));
            if (index < 0) { keys.Add(key); counts.Add(1); }
            else counts[index]++;
        }
        var result = new Dictionary<object, int>();
        for (var i = 0; i < keys.Count; i++) result[keys[i]!] = counts[i];
        return result;
    }

    public static Dictionary<object, object?> ToDictionary(object? source, object? keySelector, object? valueSelector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null,
        SourcePosition position = default)
    {
        LazySequenceCallbacks.EnsureCallable(keySelector, "ToDictionary");
        LazySequenceCallbacks.EnsureCallable(valueSelector, "ToDictionary");
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        var keys = new List<object?>();
        var result = new Dictionary<object, object?>();
        foreach (var item in EnumerateSource(source, sourceEnumerator))
        {
            var key = invoke(keySelector, [item]);
            if (keys.Any(k => KeysEqual(k, key)))
                throw new InvalidOperationError(position, "ToDictionary 遇到重复键");
            var value = invoke(valueSelector, [item]);
            keys.Add(key);
            result[key!] = value;
        }
        return result;
    }

    public static Dictionary<object, object?> ToLookup(object? source, object? keySelector, object? valueSelector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        LazySequenceCallbacks.EnsureCallable(keySelector, "ToLookup");
        LazySequenceCallbacks.EnsureCallable(valueSelector, "ToLookup");
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        var keys = new List<object?>();
        var groups = new List<List<object?>>();
        foreach (var item in EnumerateSource(source, sourceEnumerator))
        {
            var key = invoke(keySelector, [item]);
            var index = keys.FindIndex(k => KeysEqual(k, key));
            if (index < 0) { keys.Add(key); groups.Add([]); index = keys.Count - 1; }
            groups[index].Add(invoke(valueSelector, [item]));
        }
        var result = new Dictionary<object, object?>();
        for (var i = 0; i < keys.Count; i++) result[keys[i]!] = groups[i];
        return result;
    }

    public static NativeLazySequenceValue WhereNotNull(
        object? source,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null) =>
        new(() => EnumerateSource(source, sourceEnumerator).Where(item => !IsNull(item)),
            IsKnownFiniteSource(source));

    public static NativeLazySequenceValue SelectNotNull(
        object? source, object? selector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        LazySequenceCallbacks.EnsureCallable(selector, "SelectNotNull");
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return new NativeLazySequenceValue(() => SelectNotNullIterator(source, selector, invoke, sourceEnumerator),
            IsKnownFiniteSource(source));
    }

    private static IEnumerable<object?> SelectNotNullIterator(
        object? source, object? selector, Func<object?, object?[], object?> invoke,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator)
    {
        foreach (var item in EnumerateSource(source, sourceEnumerator))
        {
            var value = invoke(selector, [item]);
            if (!IsNull(value)) yield return value;
        }
    }

    public static object Sum(object? source, object? selector = null,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        if (selector is not null) LazySequenceCallbacks.EnsureCallable(selector, "Sum");
        var hasDouble = false;
        double sum = 0;
        long intSum = 0;
        foreach (var item in EnumerateSource(source, sourceEnumerator))
        {
            var value = selector is null ? item : invoke(selector, [item]);
            if (value is LangValueType lv) value = lv.GetValue();
            if (value is int or long or short or byte or uint or ulong or ushort or sbyte)
            {
                intSum = checked(intSum + Convert.ToInt64(value));
            }
            else if (IsNumber(value))
            {
                hasDouble = true;
                sum += Convert.ToDouble(value, CultureInfo.InvariantCulture);
            }
            else throw new TypeError(new SourcePosition(), $"类型不匹配: Sum 需要数值元素，但得到 {value?.GetType().Name ?? "null"}");
        }
        return hasDouble ? (object)(sum + intSum) : intSum is >= int.MinValue and <= int.MaxValue ? (int)intSum : intSum;
    }

    public static NativeLazySequenceValue OfType(
        object? source,
        string typeName,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null) =>
        new(() => OfTypeIterator(source, typeName, sourceEnumerator), IsKnownFiniteSource(source));

    private static IEnumerable<object?> OfTypeIterator(
        object? source,
        string typeName,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator)
    {
        foreach (var item in EnumerateSource(source, sourceEnumerator))
        {
            if (IfPatternRuntime.IsTypeMatch(item, typeName))
            {
                yield return item;
            }
        }
    }

    public static object? Random(
        object? source,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null,
        SourcePosition position = default)
    {
        EnsureFiniteSource(source, "Random", position);
        var items = ToList(source, sourceEnumerator);
        if (items.Count == 0)
        {
            throw new InvalidOperationError(position, "无法对空序列进行聚合操作");
        }

        return items[LazySequenceRandom.NextIndex(items.Count)];
    }

    public static List<object?> Shuffle(
        object? source,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null,
        SourcePosition position = default)
    {
        EnsureFiniteSource(source, "Shuffle", position);
        var items = ToList(source, sourceEnumerator);
        for (var i = items.Count - 1; i > 0; i--)
        {
            var j = LazySequenceRandom.NextIndex(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }

        return items;
    }

    private static void EnsureFiniteSource(object? source, string operation, SourcePosition position)
    {
        if (!IsKnownFiniteSource(source))
        {
            throw new InvalidOperationError(position, $"{operation} 仅支持有限序列");
        }
    }

    /// <summary>枚举来源；单次来源在后端钩子或默认规则中按一次消费处理。</summary>
    public static IEnumerable<object?> EnumerateSource(
        object? source,
        Func<object?, IEnumerable<object?>?>? backendSpecific = null)
    {
        if (source is NativeLazySequenceValue lazy) return lazy.Enumerate();

        var custom = backendSpecific?.Invoke(source);
        if (custom is not null) return custom;

        if (source is IlSyncGenerator generator)
        {
            return LazySequenceRuntime.GuardSingleShot(
                generator, () => generator);
        }

        if (source is IEnumerable enumerable) return enumerable.Cast<object?>();

        if (source is ILangList langList) return langList.GetItems().Cast<object?>();

        throw new TypeError(new SourcePosition(),
            $"类型不匹配: 惰性序列的可迭代对象必须是列表、数组、范围、字符串或可枚举来源，但得到 {source?.GetType().Name ?? "null"}");
    }

    /// <summary>Where：惰性筛选，每次枚举重新执行来源与谓词。</summary>
    public static NativeLazySequenceValue Where(
        object? source,
        object? predicate,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        LazySequenceCallbacks.EnsureCallable(predicate, "Where");
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return new NativeLazySequenceValue(() => LazySequenceOperations.Filter(
            () => EnumerateSource(source, sourceEnumerator),
            item => LazySequenceCallbacks.ToBool(invoke(predicate, [item]), "Where")),
            IsKnownFiniteSource(source));
    }

    /// <summary>Select：惰性投影。</summary>
    public static NativeLazySequenceValue Select(
        object? source,
        object? selector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        LazySequenceCallbacks.EnsureCallable(selector, "Select");
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return new NativeLazySequenceValue(() => LazySequenceOperations.Project(
            () => EnumerateSource(source, sourceEnumerator),
            item => invoke(selector, [item])),
            IsKnownFiniteSource(source));
    }

    /// <summary>SelectMany：顺序展开，内层来源同样按惰性规则枚举。</summary>
    public static NativeLazySequenceValue SelectMany(
        object? source,
        object? selector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        LazySequenceCallbacks.EnsureCallable(selector, "SelectMany");
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return new NativeLazySequenceValue(() => LazySequenceOperations.Flatten(
            () => EnumerateSource(source, sourceEnumerator),
            item => EnumerateSource(invoke(selector, [item]), sourceEnumerator)),
            IsKnownFiniteSource(source));
    }

    /// <summary>Take：最多取前 count 项；count 为 0 时不获取上游遍历器。</summary>
    public static NativeLazySequenceValue Take(
        object? source,
        int count,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        if (count < 0)
        {
            throw new ArgumentError(new SourcePosition(), "Take 的 count 不能为负数");
        }

        return new NativeLazySequenceValue(() => LazySequenceOperations.Take(
            () => EnumerateSource(source, sourceEnumerator), count),
            IsKnownFiniteSource(source));
    }

    /// <summary>Skip：跳过前 count 项。</summary>
    public static NativeLazySequenceValue Skip(
        object? source,
        int count,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        if (count < 0)
        {
            throw new ArgumentError(new SourcePosition(), "Skip 的 count 不能为负数");
        }

        return new NativeLazySequenceValue(() => LazySequenceOperations.Skip(
            () => EnumerateSource(source, sourceEnumerator), count),
            IsKnownFiniteSource(source));
    }

    /// <summary>ToList：立即消费为原生列表。</summary>
    public static List<object?> ToList(
        object? source,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null) =>
        LazySequenceOperations.ToList(() => EnumerateSource(source, sourceEnumerator));

    /// <summary>Any：谓词为空时只判断是否有元素，命中即结束。</summary>
    public static bool Any(
        object? source,
        object? predicate,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        if (predicate is null)
        {
            return LazySequenceOperations.Any(() => EnumerateSource(source, sourceEnumerator), null);
        }

        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return LazySequenceOperations.Any(
            () => EnumerateSource(source, sourceEnumerator),
            item => LazySequenceCallbacks.ToBool(invoke(predicate, [item]), "Any"));
    }

    /// <summary>Fold：按输入顺序累积，空序列报错。</summary>
    public static object? Fold(
        object? source,
        object? accumulator,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null,
        SourcePosition position = default)
    {
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return LazySequenceOperations.Fold(
            () => EnumerateSource(source, sourceEnumerator),
            (current, item) => invoke(accumulator, [current, item]),
            position);
    }

    /// <summary>ForEach：立即按顺序消费并调用动作，返回 void。</summary>
    public static void ForEach(
        object? source,
        object? action,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        LazySequenceOperations.ForEach(
            () => EnumerateSource(source, sourceEnumerator),
            item => invoke(action, [item]));
    }
}

/// <summary>
/// 原生值后端（IL/VM）的回调调用与布尔归一化。
/// IL 的函数引用是委托；某些桥接路径会携带 <see cref="FuncLangValue"/>；
/// 虚拟机通过自己的调用钩子，不经过这里。
/// </summary>
public static class LazySequenceCallbacks
{
    /// <summary>
    /// 构建期校验：惰性序列的回调必须是后端可调用的函数值。
    /// IL/VM 的合法表示（委托、解释器函数值、字节码函数/闭包）都在此放行，
    /// 字面量等非法值在创建序列时报错，而不是等首次消费才暴露。
    /// </summary>
    public static void EnsureCallable(object? callable, string operation)
    {
        if (callable is Delegate or FuncLangValue or AsyncFuncLangValue
            or ClosureValue or FunctionMetadata or Old8Lang.Runtime.IlSupport.IlCallable
            or Old8Lang.Runtime.IlSupport.IlCallableFuncLangValue)
        {
            return;
        }

        throw new TypeError(new SourcePosition(),
            $"类型不匹配: {operation} 的回调必须是函数，但得到 {callable?.GetType().Name ?? "null"}");
    }

    public static object? Invoke(object? callable, object?[] arguments)
    {
        if (callable is Delegate)
        {
            return DynamicDelegateInvoker.Invoke(callable, arguments);
        }

        if (callable is Old8Lang.Runtime.IlSupport.IlCallable ilCallable)
        {
            return ilCallable.Invoke(arguments, [], new SourcePosition());
        }

        if (callable is Old8Lang.Runtime.IlSupport.IlCallableFuncLangValue ilCallableValue)
        {
            return ilCallableValue.Callable.Invoke(arguments, [], new SourcePosition());
        }

        if (callable is FuncLangValue function)
        {
            var langArguments = new List<LangExpression>(arguments.Length);
            foreach (var argument in arguments)
            {
                langArguments.Add(argument as LangExpression ?? LangValueType.ObjToValue(argument));
            }

            return function.Run(
                new VariateManager { StandardLibraries = StandardLibraryCatalog.Empty },
                langArguments);
        }

        throw new TypeError(new SourcePosition(),
            $"类型不匹配: 期望可调用函数，但得到 {callable?.GetType().Name ?? "null"}");
    }

    public static bool ToBool(object? value, string operation)
    {
        return value switch
        {
            bool boolValue => boolValue,
            BoolLangValue boolLangValue => boolLangValue.Value,
            _ => throw new TypeError(new SourcePosition(),
                $"类型不匹配: {operation} 的回调必须返回布尔值，但得到 {value?.GetType().Name ?? "null"}")
        };
    }

    /// <summary>惰性推导式筛选条件的布尔归一化，报错口径与解释器一致。</summary>
    public static bool ToConditionBool(object? value)
    {
        return value switch
        {
            bool boolValue => boolValue,
            BoolLangValue boolLangValue => boolLangValue.Value,
            _ => throw new TypeError(new SourcePosition(),
                $"类型不匹配: 期望布尔表达式，但得到 {value?.GetType().Name ?? "null"}")
        };
    }
}

