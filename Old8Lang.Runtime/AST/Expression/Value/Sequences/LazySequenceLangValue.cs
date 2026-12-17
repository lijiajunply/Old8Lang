using System.Collections;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 惰性序列值：持有按需枚举工厂，每次枚举重新执行工厂。
/// 单次来源（生成器等）的重复消费由来源适配层在获取遍历器时拒绝。
/// </summary>
public partial class LazySequenceLangValue(Func<IEnumerable<LangValueType>> enumerate, SourcePosition position = default)
    : LangValueType(position), ILangList, IEnumerable<LangValueType>
{
    private readonly Func<IEnumerable<LangValueType>> _enumerate = enumerate;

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
