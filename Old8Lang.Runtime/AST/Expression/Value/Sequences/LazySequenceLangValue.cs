using System.Collections;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using System.Globalization;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 惰性序列值：持有按需枚举工厂，每次枚举重新执行工厂。
/// 单次来源（生成器等）的重复消费由来源适配层在获取遍历器时拒绝。
/// </summary>
public partial class LazySequenceLangValue(
    Func<IEnumerable<LangValueType>> enumerate,
    SourcePosition position = default,
    bool isFinite = true)
    : LangValueType(position), ILangList, IEnumerable<LangValueType>
{
    private readonly Func<IEnumerable<LangValueType>> _enumerate = enumerate;

    /// <summary>是否为已知有限来源；生成器等单次来源为 false。</summary>
    public bool IsFinite { get; } = isFinite;

    /// <summary>获取一次新的枚举；工厂本身不缓存元素。</summary>
    public IEnumerable<LangValueType> Enumerate() => _enumerate();

    public IEnumerable<LangValueType> GetItems() => Enumerate();

    public int GetLength() => -1;

    public LangValueType Slice(int start, int end, int step) =>
        throw new NotSupportedException("惰性序列不支持切片，请先用 ToList 收集");

    public void Set(LangValueType index, LangValueType value) =>
        throw new NotSupportedException("惰性序列不支持按索引赋值");

    public void SetSlice(int start, int end, IEnumerable<LangValueType> values) =>
        throw new NotSupportedException("惰性序列不支持切片赋值");

    public bool In(LangValueType value)
    {
        foreach (var item in Enumerate())
        {
            if (item.Equal(value)) return true;
        }

        return false;
    }

    public IEnumerator<LangValueType> GetEnumerator() => Enumerate().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override object GetValue() => this;

    public override string ToString() => "Sequence(...)";
}

/// <summary>解释器有序序列：保存待执行的排序键计划，首次消费时完整读取并稳定排序。</summary>
public sealed class LazyOrderedSequenceLangValue : LazySequenceLangValue
{
    private readonly LangValueType _source;
    private readonly IReadOnlyList<(FuncLangValue Selector, bool Descending)> _keys;
    private readonly VariateManager _manager;
    private readonly SourcePosition _position;

    public LazyOrderedSequenceLangValue(
        LangValueType source,
        IReadOnlyList<(FuncLangValue Selector, bool Descending)> keys,
        VariateManager manager,
        SourcePosition position)
        : base(() => EnumerateOrdered(source, keys, manager, position), position,
            isFinite: source is not LazySequenceLangValue { IsFinite: false })
    {
        _source = source;
        _keys = keys;
        _manager = manager;
        _position = position;
    }

    public LazyOrderedSequenceLangValue WithKey(FuncLangValue selector, bool descending) =>
        new(_source, [.. _keys, (selector, descending)], _manager, _position);

    private static IEnumerable<LangValueType> EnumerateOrdered(
        LangValueType source,
        IReadOnlyList<(FuncLangValue Selector, bool Descending)> keys,
        VariateManager manager,
        SourcePosition position)
    {
        _ = position;
        var items = new List<LangValueType>();
        foreach (var item in LazySequenceRuntime.EnumerateSource(source,
                     s => LazySequenceLanguageRuntime.EnumerateSource(s, manager)))
            items.Add(item);
        if (items.Count == 0 || keys.Count == 0)
        {
            foreach (var item in items) yield return item;
            yield break;
        }
        var keyValues = new LangValueType[items.Count][];
        for (var i = 0; i < items.Count; i++)
        {
            keyValues[i] = new LangValueType[keys.Count];
            for (var level = 0; level < keys.Count; level++)
                keyValues[i][level] = keys[level].Selector.Run(manager, [items[i]]);
        }
        var order = Enumerable.Range(0, items.Count).ToArray();
        Array.Sort(order, (a, b) =>
        {
            for (var level = 0; level < keys.Count; level++)
            {
                var cmp = CompareKeys(keyValues[a][level], keyValues[b][level]);
                if (keys[level].Descending) cmp = -cmp;
                if (cmp != 0) return cmp;
            }
            return a.CompareTo(b);
        });
        foreach (var index in order) yield return items[index];
    }

    public static int CompareKeys(LangValueType a, LangValueType b)
    {
        if (a is NullLangValue && b is NullLangValue) return 0;
        if (a is NullLangValue) return -1;
        if (b is NullLangValue) return 1;
        if (a.Equal(b)) return 0;
        var av = a.GetValue();
        var bv = b.GetValue();
        if (av is string sa && bv is string sb) return string.CompareOrdinal(sa, sb);
        if (av is IConvertible && bv is IConvertible &&
            av is not string && bv is not string &&
            IsNumber(av) && IsNumber(bv))
            return Convert.ToDouble(av, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(bv, CultureInfo.InvariantCulture));
        if (av is IComparable && bv is IComparable && av.GetType() == bv.GetType())
        {
            try { return ((IComparable)av).CompareTo(bv); } catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
        }
        return string.CompareOrdinal(a.ToString(), b.ToString());
    }

    private static bool IsNumber(object value) =>
        value is int or long or double or float or decimal or short or byte or uint or ulong or ushort or sbyte;
}

/// <summary>惰性推导式的一层循环。</summary>
public sealed class LazyComprehensionLevel
{
    /// <summary>第 2 层起的来源表达式；按当前已绑定的循环变量求值。</summary>
    public Func<LangValueType[], LangValueType>? SourceProvider { get; init; }

    /// <summary>本层筛选条件；参数为当前已绑定的循环变量。</summary>
    public Func<LangValueType[], bool>? Condition { get; init; }
}

/// <summary>惰性推导式执行计划：外层来源在创建时已求值，其余按需执行。</summary>
public sealed class LazyComprehensionPlan
{
    public required LangValueType OuterSource { get; init; }
    public required LazyComprehensionLevel[] Levels { get; init; }
    public required Func<LangValueType[], LangValueType> Projection { get; init; }

    /// <summary>后端来源枚举钩子；为空时走 Runtime 默认规则。</summary>
    public Func<LangValueType, IEnumerable<LangValueType>?>? SourceEnumerator { get; init; }

    public SourcePosition Position { get; init; }
}

/// <summary>惰性序列与惰性推导式的共享驱动。</summary>
public static class LazySequenceRuntime
{
    private static readonly ConditionalWeakTable<object, StrongBox<int>> SingleShotUsage = new();

    public static LazySequenceLangValue CreateComprehension(LazyComprehensionPlan plan) =>
        new(() => EnumeratePlan(plan), plan.Position);

    public static IEnumerable<LangValueType> EnumerateSource(
        LangValueType source,
        Func<LangValueType, IEnumerable<LangValueType>?>? backendSpecific)
    {
        if (source is LazySequenceLangValue lazy) return lazy.Enumerate();

        // 先问后端：生成器等单次来源虽实现 ILangList，但 GetItems 为空，
        // 必须由持有执行状态的后端提供安全枚举。
        var custom = backendSpecific?.Invoke(source);
        if (custom is not null) return custom;

        if (source is ILangList list) return list.GetItems();

        throw new TypeError(source,
            $"类型不匹配: 惰性序列的可迭代对象必须是列表、数组、范围、字符串或可枚举来源，但得到 {source.GetType().Name}");
    }

    /// <summary>
    /// 单次来源守卫：第一次 GetEnumerator 原子标记占用，第二次抛错。
    /// 工厂在守卫通过后才执行，保证 Take(0) 等不触碰上游。
    /// </summary>
    public static IEnumerable<LangValueType> GuardSingleShot(
        object sourceKey,
        Func<IEnumerable<LangValueType>> factory,
        SourcePosition position = default) =>
        GuardSingleShot<LangValueType>(sourceKey, factory, position);

    /// <summary>单次来源守卫的泛型版本，供不使用 <see cref="LangValueType"/> 的后端复用。</summary>
    public static IEnumerable<T> GuardSingleShot<T>(
        object sourceKey,
        Func<IEnumerable<T>> factory,
        SourcePosition position = default) =>
        new SingleShotEnumerable<T>(sourceKey, factory, position);

    /// <summary>异步单次来源守卫：第一次获取异步枚举器时原子标记占用，第二次抛错。</summary>
    public static IAsyncEnumerable<T> GuardSingleShotAsync<T>(
        object sourceKey,
        Func<IAsyncEnumerable<T>> factory,
        SourcePosition position = default) =>
        new SingleShotAsyncEnumerable<T>(sourceKey, factory, position);

    private static IEnumerable<LangValueType> EnumeratePlan(LazyComprehensionPlan plan) =>
        EnumerateLevel(plan, 0, new LangValueType[plan.Levels.Length]);

    private static IEnumerable<LangValueType> EnumerateLevel(
        LazyComprehensionPlan plan,
        int index,
        LangValueType[] active)
    {
        var level = plan.Levels[index];

        LangValueType source;
        if (index == 0)
        {
            source = plan.OuterSource;
        }
        else
        {
            source = level.SourceProvider?.Invoke(active)
                     ?? throw new InvalidOperationError(plan.Position,
                         "惰性推导式的内层来源未初始化");
        }

        foreach (var item in EnumerateSource(source, plan.SourceEnumerator))
        {
            active[index] = item;

            if (level.Condition is not null && !level.Condition(active))
            {
                continue;
            }

            if (index + 1 < plan.Levels.Length)
            {
                foreach (var value in EnumerateLevel(plan, index + 1, active))
                {
                    yield return value;
                }
            }
            else
            {
                yield return plan.Projection(active);
            }
        }
    }

    private sealed class SingleShotEnumerable<T>(
        object sourceKey,
        Func<IEnumerable<T>> factory,
        SourcePosition position) : IEnumerable<T>
    {
        public IEnumerator<T> GetEnumerator()
        {
            var usage = SingleShotUsage.GetOrCreateValue(sourceKey);
            if (Interlocked.Exchange(ref usage.Value, 1) == 1)
            {
                throw new InvalidOperationError(position,
                    "单次来源已被消费，不能再次遍历",
                    "生成器、异步流等单次来源在同一对象上只允许取得一次遍历器");
            }

            return factory().GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class SingleShotAsyncEnumerable<T>(
        object sourceKey,
        Func<IAsyncEnumerable<T>> factory,
        SourcePosition position) : IAsyncEnumerable<T>
    {
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            var usage = SingleShotUsage.GetOrCreateValue(sourceKey);
            if (Interlocked.Exchange(ref usage.Value, 1) == 1)
            {
                throw new InvalidOperationError(position,
                    "单次来源已被消费，不能再次遍历",
                    "生成器、异步流等单次来源在同一对象上只允许取得一次遍历器");
            }

            return factory().GetAsyncEnumerator(cancellationToken);
        }
    }
}
