using System.Collections;
using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Runtime;

/// <summary>
/// 列表容量 API 的共享实现：<c>ListWithCapacity(n)</c> 立即预留，
/// <c>ListWithCapacityHint(expected, min)</c> 延迟首次分配并按预期数量渐进增长。
/// 提示状态挂在底层列表对象上（解释器/VM 的 <see cref="ListLangValue.Values"/>，
/// IL 的原生 <c>List&lt;object?&gt;</c>），三个后端共用同一套增长策略。
/// </summary>
public static class CapacityListRuntime
{
    /// <summary>列表可用的最大容量（与 <see cref="Array.MaxLength"/> 一致）。</summary>
    public const int MaxListCapacity = 0x7FEFFFFF;

    private sealed class HintState(int expected, int min)
    {
        public readonly int Expected = expected;
        public readonly int Min = min;
    }

    private static readonly ConditionalWeakTable<object, HintState> HintStates = new();

    /// <summary>解释器/VM 使用的空列表：元素数量为 0，立即预留至少 <paramref name="capacity"/> 个位置。</summary>
    public static ListLangValue CreateReserved(int capacity, SourcePosition position = default)
    {
        var value = new ListLangValue(new List<LangExpression>(), null, position);
        if (capacity > 0)
        {
            value.Values.Capacity = capacity;
        }

        return value;
    }

    /// <summary>IL 使用的原生空列表：立即预留 <paramref name="capacity"/> 个位置。</summary>
    public static List<object?> CreateNativeReserved(int capacity) =>
        capacity > 0 ? new List<object?>(capacity) : new List<object?>();

    /// <summary>解释器/VM 使用的延迟分配列表；创建时不分配元素数组。</summary>
    public static ListLangValue CreateHinted(int expected, int min, SourcePosition position = default)
    {
        var value = new ListLangValue(new List<LangExpression>(), null, position);
        RegisterHint(value.Values, expected, min);
        return value;
    }

    /// <summary>IL 使用的延迟分配列表；创建时不分配元素数组。</summary>
    public static List<object?> CreateNativeHinted(int expected, int min)
    {
        var list = new List<object?>();
        RegisterHint(list, expected, min);
        return list;
    }

    /// <summary>为底层列表登记提示策略（expected 为预期最终数量，min 为首次分配下界）。</summary>
    public static void RegisterHint(object list, int expected, int min) =>
        HintStates.AddOrUpdate(list, new HintState(expected, min));

    /// <summary>追加 <paramref name="added"/> 个元素前，按提示策略确保容量足够。</summary>
    public static void EnsureBeforeAdd(IList list, int added)
    {
        switch (list)
        {
            case List<LangValueType> values:
                EnsureBeforeAdd(values, added);
                break;
            case List<object?> native:
                EnsureBeforeAdd(native, added);
                break;
        }
    }

    public static void EnsureBeforeAdd(List<LangValueType> list, int added) =>
        EnsureCore(list, list.Count, list.Capacity, added, capacity => list.Capacity = capacity);

    public static void EnsureBeforeAdd(List<object?> list, int added) =>
        EnsureCore(list, list.Count, list.Capacity, added, capacity => list.Capacity = capacity);

    private static void EnsureCore(
        object hintKey,
        int count,
        int currentCapacity,
        int added,
        Action<int> setCapacity)
    {
        if (added <= 0 || !HintStates.TryGetValue(hintKey, out var state))
        {
            return;
        }

        long required = (long)count + added;
        if (required > MaxListCapacity)
        {
            throw new ArgumentError(new SourcePosition(),
                $"列表容量超过上限：需要 {required} 个位置，最多支持 {MaxListCapacity} 个");
        }

        if (required <= currentCapacity)
        {
            return;
        }

        long next;
        if (currentCapacity == 0)
        {
            // 首次追加：只分配 max(1, min)，不因 expected 很大一次分配到位。
            next = Math.Max(required, Math.Max(1, state.Min));
        }
        else
        {
            long baseGrowth = Math.Max(required, 2L * currentCapacity);
            long candidate = state.Expected > baseGrowth
                ? Math.Max(baseGrowth, Math.Min(state.Expected, 4L * currentCapacity))
                : baseGrowth;
            next = Math.Max(required, Math.Min(candidate, MaxListCapacity));
        }

        if (next < required)
        {
            next = required;
        }

        setCapacity((int)next);
    }
}
