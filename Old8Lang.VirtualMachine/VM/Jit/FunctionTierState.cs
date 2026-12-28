using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

internal enum FunctionTier : byte
{
    /// <summary>执行字节码并累计热度。</summary>
    Cold,

    /// <summary>已发布通用委托。</summary>
    Tier1,

    /// <summary>已发布带类型保护的单态特化，通用委托仍保留。</summary>
    Tier2,

    /// <summary>可恢复失败后的冷却期。</summary>
    CoolingDown,

    /// <summary>委托数量已满，释放容量前直接旁路。</summary>
    CapacityBypass,

    /// <summary>当前字节码版本不再尝试编译。</summary>
    Rejected
}

internal enum VmJitRejection : byte
{
    None,
    UnsupportedFunction,
    BuildBudget,
    CompiledRootCapacity,
    BuildFailure
}

/// <summary>函数字节码的版本标识：指令列表引用与长度。执行期没有同长度原地改写指令的写入者。</summary>
internal readonly struct BytecodeVersion(FunctionMetadata function)
{
    private readonly List<Instruction> _instructions = function.Instructions;
    private readonly int _count = function.Instructions.Count;

    public FunctionMetadata Function { get; } = function;

    public bool IsCurrent =>
        ReferenceEquals(_instructions, Function.Instructions) && _count == _instructions.Count;
}

/// <summary>
/// 单个虚拟机内一个函数的热度与编译状态。只引用字节码元数据和本虚拟机的委托，
/// 不持有实例值、全局槽、闭包环境或虚拟机；仅由所有者线程访问。
/// </summary>
internal sealed class FunctionTierState(FunctionMetadata function)
{
    private BytecodeVersion _version = new(function);
    private int _backEdges;
    private bool _backEdgesReady;
    private int _nextAttemptEntry;
    private int _transientFailures;
    private VirtualMachine.CompiledFunction? _generic;
    private VirtualMachine.CompiledFunction? _specialized;
    private FunctionTierTable? _specializedIn;
    private CallSiteFeedback[] _feedback = [];

    public FunctionMetadata Function { get; } = function;

    public FunctionTier Tier { get; private set; }

    public VmJitRejection Rejection { get; private set; }

    /// <summary>可恢复构建失败的异常摘要，供诊断定位内部缺陷。</summary>
    public string? FailureDetail { get; private set; }

    /// <summary>真实进入次数，含编译委托直调；内联体不计入。饱和计数。</summary>
    public int Entries { get; private set; }

    public int BackEdges => _backEdges;

    /// <summary>首次满足晋级条件时的进入序号；0 表示尚未满足。</summary>
    public int ReadyAtEntry { get; private set; }

    public VirtualMachine.CompiledFunction? Compiled => _specialized ?? _generic;

    /// <summary>有调用点已稳定，等待下一次入口尝试特化。</summary>
    public bool WantsSpecialization { get; private set; }

    /// <summary>本字节码版本已发布过的特化次数。</summary>
    public int Specializations { get; private set; }

    public int Despecializations { get; private set; }

    public long GuardFailures => _feedback.Sum(static site => site.GuardFailures);

    public IReadOnlyList<CallSiteFeedback> Feedback => _feedback;

    public bool IsVersionCurrent => _version.IsCurrent;

    /// <summary>取得仍与字节码版本一致的委托；不计入进入次数。</summary>
    public VirtualMachine.CompiledFunction? FindCompiled()
    {
        var compiled = Compiled;
        return compiled is not null && _version.IsCurrent && compiled.HasCurrentDependencies ? compiled : null;
    }

    /// <summary>
    /// 供编译代码直接进入的委托；等待特化时返回 null，让这一次调用经普通帧入口完成晋级。
    /// </summary>
    public VirtualMachine.CompiledFunction? FindDirectlyEnterable() => WantsSpecialization ? null : FindCompiled();

    public void CountEntry()
    {
        if (Entries != int.MaxValue)
        {
            Entries++;
        }
    }

    /// <summary>判断本次进入是否应尝试编译。</summary>
    public bool IsReady(VmJitPolicy policy, bool hasCapacity)
    {
        var ready = Tier switch
        {
            FunctionTier.Cold => Entries >= policy.EntryThreshold || _backEdgesReady,
            FunctionTier.CoolingDown => Entries >= _nextAttemptEntry,
            FunctionTier.CapacityBypass => hasCapacity,
            _ => false
        };
        if (ready && ReadyAtEntry == 0)
        {
            ReadyAtEntry = Entries;
        }

        return ready;
    }

    /// <summary>本帧还需采集多少次回跳才达标；0 表示无需采集。</summary>
    public int RemainingBackEdges(int threshold) =>
        Tier == FunctionTier.Cold && !_backEdgesReady ? Math.Max(0, threshold - _backEdges) : 0;

    /// <summary>当前帧的回跳已达标；不等帧退出，使其间的递归进入即可晋级。</summary>
    public void MarkBackEdgesReady() => _backEdgesReady = true;

    /// <summary>当前帧达标时是否请求从循环头转入委托；每个版本至多尝试一次。</summary>
    public bool AcceptsLoopEntry { get; set; }

    public bool AreBackEdgesReady => _backEdgesReady;

    /// <summary>把一个帧新增的回跳并入总数；达标只影响后续进入。</summary>
    public void AddBackEdges(int count, int threshold)
    {
        _backEdges = (int)Math.Min(threshold, (long)_backEdges + count);
        _backEdgesReady |= _backEdges >= threshold;
    }

    public void Publish(VirtualMachine.CompiledFunction compiled, CallSiteFeedback[] feedback)
    {
        _generic = compiled;
        _feedback = feedback;
        Tier = FunctionTier.Tier1;
        Rejection = VmJitRejection.None;
        FailureDetail = null;
        _transientFailures = 0;
    }

    /// <summary>调用点的稳定类型发生变化后重新判断；不再稳定时撤回尚未处理的请求。</summary>
    public void ReviewSpecializationRequest() =>
        WantsSpecialization = _specialized is null && Array.Exists(_feedback, static site => site.StableType is not null);

    public void ClearSpecializationRequest() => WantsSpecialization = false;

    public void PublishSpecialized(VirtualMachine.CompiledFunction compiled, FunctionTierTable tiers)
    {
        _specialized = compiled;
        _specializedIn = tiers;
        tiers.SpecializedRoots++;
        Specializations++;
        Tier = FunctionTier.Tier2;
        foreach (var site in _feedback)
        {
            site.ResetFailures();
        }
    }

    /// <summary>后续入口退回通用委托；正在执行的特化帧靠类型保护继续正确运行。</summary>
    public void Despecialize()
    {
        if (_specialized is null)
        {
            return;
        }

        ReleaseSpecialized();
        Despecializations++;
        Tier = FunctionTier.Tier1;
        foreach (var site in _feedback)
        {
            site.Rest();
        }
    }

    public void StopFeedback()
    {
        foreach (var site in _feedback)
        {
            site.Stop();
        }
    }

    /// <summary>停用已稳定却无法特化的调用点，避免反复构建。</summary>
    public void StopStableSites()
    {
        foreach (var site in _feedback)
        {
            if (site.StableType is not null)
            {
                site.Stop();
            }
        }
    }

    private void ReleaseSpecialized()
    {
        if (_specialized is not null && _specializedIn is not null)
        {
            _specializedIn.SpecializedRoots--;
        }

        _specialized = null;
        _specializedIn = null;
    }

    public void Reject(VmJitRejection reason)
    {
        Tier = FunctionTier.Rejected;
        Rejection = reason;
    }

    public void BypassForCapacity()
    {
        Tier = FunctionTier.CapacityBypass;
        Rejection = VmJitRejection.CompiledRootCapacity;
    }

    public void Defer(VmJitRejection reason, string? detail, VmJitPolicy policy)
    {
        FailureDetail = detail;
        if (++_transientFailures >= policy.MaxTransientFailures)
        {
            Reject(reason);
            return;
        }

        Tier = FunctionTier.CoolingDown;
        Rejection = reason;
        _nextAttemptEntry = (int)Math.Min(int.MaxValue, (long)Entries + policy.RetryInterval);
    }

    /// <summary>函数或其内联依赖换了版本：丢弃委托、热度与拒绝记录，重新计数。</summary>
    public void Reset()
    {
        _version = new BytecodeVersion(Function);
        _backEdges = 0;
        _backEdgesReady = false;
        _nextAttemptEntry = 0;
        _transientFailures = 0;
        Tier = FunctionTier.Cold;
        Rejection = VmJitRejection.None;
        FailureDetail = null;
        Entries = 0;
        ReadyAtEntry = 0;
        ReleaseSpecialized();
        _generic = null;
        _feedback = [];
        WantsSpecialization = false;
        Specializations = 0;
        Despecializations = 0;
    }
}
