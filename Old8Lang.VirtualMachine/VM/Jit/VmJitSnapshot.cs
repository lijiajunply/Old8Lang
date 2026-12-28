namespace Old8Lang.Bytecode.VM;

/// <summary>一个函数的分层诊断信息。</summary>
internal sealed record FunctionTierSnapshot(
    string Name,
    int InstructionCount,
    FunctionTier Tier,
    int Entries,
    int BackEdges,
    int ReadyAtEntry,
    VmJitRejection Rejection,
    string? FailureDetail,
    int Specializations,
    int Despecializations,
    long GuardFailures);

/// <summary>虚拟机编译策略的累计计数；只在请求时生成。</summary>
internal sealed record VmJitSnapshot(
    VmJitMode Mode,
    bool CompiledCodeAllowed,
    long DelegateExecutions,
    int CompileAttempts,
    int CompileSuccesses,
    int Invalidations,
    int BudgetBypasses,
    int UntrackedEntries,
    TimeSpan CompileTime,
    int CompiledInstructions,
    int Specializations,
    IReadOnlyList<FunctionTierSnapshot> Functions,
    IReadOnlyList<CallSiteProfile> CallSites,
    long DroppedCallSiteRecords,
    int SharedAdoptions,
    int LoopEntries)
{
    public FunctionTierSnapshot? Find(string name) => Functions.FirstOrDefault(function => function.Name == name);
}
