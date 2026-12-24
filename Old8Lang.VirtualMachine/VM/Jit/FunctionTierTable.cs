using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>一个虚拟机的函数分层状态表，按元数据引用区分同名函数，容量有上限。</summary>
internal sealed class FunctionTierTable(int capacity)
{
    private const int RecentSize = 64;

    private readonly Dictionary<FunctionMetadata, FunctionTierState> _states =
        new(ReferenceEqualityComparer.Instance);

    // 直接映射的近期命中表，避免每次调用都走字典。
    private readonly FunctionTierState?[] _recent = new FunctionTierState?[RecentSize];

    public int CompiledRoots { get; set; }

    /// <summary>当前生效的特化委托数；降级或失效后释放。</summary>
    public int SpecializedRoots { get; set; }

    public IReadOnlyCollection<FunctionTierState> States => _states.Values;

    public FunctionTierState? Find(FunctionMetadata function)
    {
        ref var recent = ref _recent[RuntimeHelpers.GetHashCode(function) & (RecentSize - 1)];
        if (recent is { } hit && ReferenceEquals(hit.Function, function))
        {
            return hit;
        }

        if (_states.TryGetValue(function, out var state))
        {
            recent = state;
        }

        return state;
    }

    /// <summary>容量已满且函数未登记时返回 null，调用方按普通字节码执行。</summary>
    public FunctionTierState? GetOrAdd(FunctionMetadata function)
    {
        if (Find(function) is { } existing)
        {
            return existing;
        }

        if (_states.Count >= capacity)
        {
            return null;
        }

        var state = new FunctionTierState(function);
        _states.Add(function, state);
        return state;
    }
}
