using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>影响 Tier 1 代码形态或晋级时机的策略参数；任一不同即使用不同条目。</summary>
internal readonly record struct SharedTier1Key(
    FunctionMetadata Function,
    int EntryThreshold,
    int BackEdgeThreshold,
    int MaxFunctionsPerBuild,
    int MaxInstructionsPerBuild)
{
    public SharedTier1Key(FunctionMetadata function, VmJitPolicy policy)
        : this(function, policy.EntryThreshold, policy.BackEdgeThreshold,
            policy.MaxFunctionsPerBuild, policy.MaxInstructionsPerBuild)
    {
    }
}

/// <summary>
/// 可跨虚拟机复用的通用委托。只含方法体与字节码元数据，不含虚拟机、分层状态、反馈、全局槽或闭包；
/// 直接调用目标只记元数据，由采用方绑定到自己的分层状态。
/// </summary>
internal sealed class SharedTier1Artifact
{
    private readonly BytecodeVersion _root;
    private readonly BytecodeVersion[] _inlined;
    private readonly Instruction[] _instructions;
    private readonly VirtualMachine.CompiledFunctionBody _body;
    private readonly bool _hasUpValueLocals;
    private readonly FunctionMetadata[] _directTargets;

    private SharedTier1Artifact(
        BytecodeVersion root, VirtualMachine.CompiledFunction compiled)
    {
        _root = root;
        _inlined = compiled.Dependencies;
        _instructions = compiled.Instructions;
        _body = compiled.Body;
        _hasUpValueLocals = compiled.HasUpValueLocals;
        _directTargets = [.. compiled.DirectTargets.Select(static target => target.Function)];
    }

    public bool IsCurrent =>
        _root.IsCurrent &&
        ReferenceEquals(_instructions, _root.Function.GetInstructionArray()) &&
        Array.TrueForAll(_inlined, static dependency => dependency.IsCurrent);

    /// <summary>方法体嵌入了字节码元数据之外的对象时返回 null。</summary>
    public static SharedTier1Artifact? TryCreate(BytecodeVersion root, VirtualMachine.CompiledFunction compiled) =>
        compiled.EmbedsOnlyMetadata ? new SharedTier1Artifact(root, compiled) : null;

    /// <summary>为采用方建立自己的委托对象；共享的只有方法体、指令数组与版本依赖。</summary>
    public VirtualMachine.CompiledFunction Bind(FunctionTierState state, FunctionTierTable tiers) => new()
    {
        Function = _root.Function,
        Instructions = _instructions,
        Body = _body,
        HasUpValueLocals = _hasUpValueLocals,
        FastParameterKinds = GetFastParameterKinds(_root.Function),
        Tier = state,
        Dependencies = _inlined,
        DirectTargets = [.. _directTargets.Select(target => new VirtualMachine.CompiledFunction
        {
            Function = target,
            Instructions = target.GetInstructionArray(),
            FastParameterKinds = GetFastParameterKinds(target),
            Tier = tiers.GetOrAdd(target)
        })]
    };

    private static FunctionMetadata.FastParameterTypeKind[]? GetFastParameterKinds(FunctionMetadata function) =>
        function.TryGetPositionalFastCallTypeKinds(function.Parameters.Count, out var kinds) ? kinds : null;
}

/// <summary>
/// 检查表达式树嵌入的常量是否全是基元值或字节码元数据。以允许清单判定，
/// 将来新增的嵌入常量（反馈、委托、宿主对象）默认不可共享。
/// </summary>
internal sealed class EmbeddedConstantChecker : ExpressionVisitor
{
    private bool _onlyMetadata = true;

    public static bool EmbedsOnlyMetadata(Expression expression)
    {
        var checker = new EmbeddedConstantChecker();
        checker.Visit(expression);
        return checker._onlyMetadata;
    }

    protected override Expression VisitConstant(ConstantExpression node)
    {
        _onlyMetadata &= node.Value is null or string or
                             Instruction or Instruction[] or FunctionMetadata or ClassMetadata ||
                         node.Value.GetType() is { IsPrimitive: true } or { IsEnum: true };
        return node;
    }
}

/// <summary>
/// 一份字节码文件的共享 Tier 1 缓存。以文件引用为弱键，随文件回收；重新加载的文件从空缓存开始。
/// 除委托外只记录「某函数曾在一个虚拟机里达标」，供单次长循环这类只进入一次的函数在下一个实例首次进入时编译。
/// </summary>
internal sealed class SharedTier1Cache(int capacity)
{
    private const int DefaultCapacity = 64;

    private static readonly ConditionalWeakTable<BytecodeFile, SharedTier1Cache> Caches = new();

    private readonly Lock _gate = new();
    private readonly Dictionary<SharedTier1Key, Entry> _entries = [];
    private long _clock;

    public static SharedTier1Cache For(BytecodeFile file) =>
        Caches.GetValue(file, static _ => new SharedTier1Cache(DefaultCapacity));

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>函数是否值得在首次进入时晋级：已有可用委托，或曾在别的虚拟机里达标且未被判定为不可共享。</summary>
    public bool IsHot(SharedTier1Key key)
    {
        lock (_gate)
        {
            return FindCurrent(key) is { Unshareable: false };
        }
    }

    public SharedTier1Artifact? Find(SharedTier1Key key)
    {
        lock (_gate)
        {
            return FindCurrent(key)?.Artifact;
        }
    }

    public void MarkHot(SharedTier1Key key)
    {
        lock (_gate)
        {
            if (FindCurrent(key) is null)
            {
                Add(key, new Entry(new BytecodeVersion(key.Function)));
            }
        }
    }

    /// <summary>发布完整委托；并发构建时先发布者生效，后到者继续使用自己的委托。</summary>
    public void Publish(SharedTier1Key key, SharedTier1Artifact artifact)
    {
        lock (_gate)
        {
            if (FindCurrent(key) is not { } entry)
            {
                Add(key, entry = new Entry(new BytecodeVersion(key.Function)));
            }

            if (!entry.Unshareable)
            {
                entry.Artifact ??= artifact;
            }
        }
    }

    /// <summary>当前版本不能共享：后续虚拟机按自己的热度决定，不因共享热度反复构建。</summary>
    public void MarkUnshareable(SharedTier1Key key)
    {
        lock (_gate)
        {
            if (FindCurrent(key) is not { } entry)
            {
                Add(key, entry = new Entry(new BytecodeVersion(key.Function)));
            }

            // 别的虚拟机已发布的完整委托不受本次失败影响。
            entry.Unshareable = entry.Artifact is null;
        }
    }

    private Entry? FindCurrent(SharedTier1Key key)
    {
        if (!_entries.TryGetValue(key, out var entry))
        {
            return null;
        }

        if (!entry.Version.IsCurrent || entry.Artifact is { IsCurrent: false })
        {
            _entries.Remove(key);
            return null;
        }

        entry.LastUse = ++_clock;
        return entry;
    }

    private void Add(SharedTier1Key key, Entry entry)
    {
        if (_entries.Count >= capacity)
        {
            // 淘汰只发生在新增条目时，容量很小，线性扫描即可；已采用的委托由各虚拟机自行持有。
            _entries.Remove(_entries.MinBy(static pair => pair.Value.LastUse).Key);
        }

        entry.LastUse = ++_clock;
        _entries.Add(key, entry);
    }

    private sealed class Entry(BytecodeVersion version)
    {
        public BytecodeVersion Version { get; } = version;

        public SharedTier1Artifact? Artifact { get; set; }

        public bool Unshareable { get; set; }

        public long LastUse { get; set; }
    }
}
