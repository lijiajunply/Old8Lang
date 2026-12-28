using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 一次自适应构建的预算与版本依赖。根函数和每个内联体都占用额度；
/// 直接调用目标不在此编译，运行时按目标自己的分层状态分派。
/// </summary>
internal sealed class CompilationSession(
    VmJitPolicy policy, FunctionTierTable tiers, FunctionTierState root, bool specialize = false)
{
    private readonly List<BytecodeVersion> _dependencies = [];
    private readonly List<CallSiteFeedback> _feedback = [];

    /// <summary>本次构建按反馈内联的调用点数量。</summary>
    public int SpecializedSites { get; private set; }

    /// <summary>通用构建新建的调用点反馈。</summary>
    public CallSiteFeedback[] Feedback => [.. _feedback];

    /// <summary>委托从该循环头开始执行；负数表示普通函数入口。</summary>
    public int LoopEntry { get; init; } = -1;

    /// <summary>方法体可能被其他虚拟机采用，不得嵌入实例对象。</summary>
    public bool SharesTier1 => policy.SharesTier1;

    public int InstructionCount { get; private set; }

    public int FunctionCount => _dependencies.Count;

    /// <summary>把函数体计入本次构建；重复内联只重复计入指令数。超出预算时不改变状态。</summary>
    public bool TryInclude(FunctionMetadata function)
    {
        var isNew = !_dependencies.Exists(dependency => ReferenceEquals(dependency.Function, function));
        if ((isNew && _dependencies.Count >= policy.MaxFunctionsPerBuild) ||
            InstructionCount + function.Instructions.Count > policy.MaxInstructionsPerBuild)
        {
            return false;
        }

        if (isNew)
        {
            _dependencies.Add(new BytecodeVersion(function));
        }

        InstructionCount += function.Instructions.Count;
        return true;
    }

    /// <summary>通用构建为尚未静态内联的方法调用点建立反馈；未启用特化或超过上限时为 null。</summary>
    public CallSiteFeedback? CreateFeedback(Instruction instruction, long globalsOwnerId)
    {
        if (!policy.Specialize || specialize || _feedback.Count >= policy.MaxFeedbackSitesPerFunction)
        {
            return null;
        }

        var site = new CallSiteFeedback(root, instruction, policy, globalsOwnerId);
        _feedback.Add(site);
        return site;
    }

    /// <summary>特化构建查询该调用点已稳定的反馈。</summary>
    public CallSiteFeedback? FindStableFeedback(Instruction instruction) =>
        specialize
            ? root.Feedback.FirstOrDefault(site =>
                site.StableType is not null && ReferenceEquals(site.Instruction, instruction))
            : null;

    public void CountSpecializedSite() => SpecializedSites++;

    public FunctionTierState? GetTier(FunctionMetadata function) => tiers.GetOrAdd(function);

    /// <summary>除根函数外的内联依赖；根函数版本由其分层状态核对。</summary>
    public BytecodeVersion[] GetInlinedDependencies() => [.. _dependencies.Skip(1)];
}

/// <summary>构建规模超过会话预算，稍后可重试。</summary>
internal sealed class CompilationBudgetException : Exception;
