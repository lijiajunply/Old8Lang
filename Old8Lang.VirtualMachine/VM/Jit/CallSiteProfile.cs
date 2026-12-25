using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>编译代码发起一次方法调用时的走向。</summary>
internal enum MethodDispatchOutcome : byte
{
    /// <summary>缓存命中且目标委托可用，直接进入委托。</summary>
    CompiledTarget,

    /// <summary>接收者类型不在内联缓存中，走完整解析。</summary>
    CacheMiss,

    /// <summary>缓存命中，但目标或实参形态不能走位置快速路径。</summary>
    UnsupportedShape,

    /// <summary>缓存命中，但目标没有可执行的委托，经普通帧调用。</summary>
    TargetUnavailable
}

/// <summary>一个方法调用点的分派计数。只引用指令和类元数据，不持有接收者实例。</summary>
internal sealed class CallSiteProfile(string method)
{
    private const int MaxTrackedTypes = 4;

    private readonly long[] _outcomes = new long[4];
    private readonly List<ClassMetadata> _receiverTypes = new(MaxTrackedTypes);

    public string Method { get; } = method;

    /// <summary>该调用点有带类型保护的内联体；此时每条记录都对应一次保护失败。</summary>
    public bool HasGuardedInline { get; set; }

    public int TrackedTypes => _receiverTypes.Count;

    /// <summary>出现过第 5 种及以上接收者类型。</summary>
    public bool IsMegamorphic { get; private set; }

    public long this[MethodDispatchOutcome outcome] => _outcomes[(int)outcome];

    public void Record(ClassMetadata? receiverType, MethodDispatchOutcome outcome)
    {
        _outcomes[(int)outcome]++;
        if (receiverType is null || IsMegamorphic || _receiverTypes.Contains(receiverType))
        {
            return;
        }

        if (_receiverTypes.Count == MaxTrackedTypes)
        {
            IsMegamorphic = true;
            return;
        }

        _receiverTypes.Add(receiverType);
    }
}

/// <summary>按指令引用索引的调用点画像表；仅在策略开启诊断时创建，容量有上限。</summary>
internal sealed class CallSiteProfileTable(int capacity)
{
    private readonly Dictionary<Instruction, CallSiteProfile> _sites = new(ReferenceEqualityComparer.Instance);

    /// <summary>容量已满而未跟踪的记录数。</summary>
    public long Dropped { get; private set; }

    public IReadOnlyCollection<CallSiteProfile> Sites => _sites.Values;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Record(Instruction instruction, VmValue receiver, MethodDispatchOutcome outcome)
    {
        var type = receiver.Kind == VmValueKind.Object
            ? (receiver.AsObject as BytecodeObjectInstance)?.Metadata
            : null;
        GetOrAdd(instruction)?.Record(type, outcome);
    }

    public void MarkGuardedInline(Instruction instruction)
    {
        if (GetOrAdd(instruction) is { } site)
        {
            site.HasGuardedInline = true;
        }
    }

    private CallSiteProfile? GetOrAdd(Instruction instruction)
    {
        if (_sites.TryGetValue(instruction, out var site))
        {
            return site;
        }

        if (_sites.Count >= capacity)
        {
            Dropped++;
            return null;
        }

        site = new CallSiteProfile(instruction.Operand is object[] { Length: >= 2 } operands ? $"{operands[1]}" : "");
        _sites.Add(instruction, site);
        return site;
    }
}
