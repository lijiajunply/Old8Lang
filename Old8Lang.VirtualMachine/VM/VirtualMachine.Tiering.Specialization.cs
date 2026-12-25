using System.Diagnostics.CodeAnalysis;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>基于调用点反馈的单态特化（Tier 2）。</summary>
public partial class VirtualMachine
{
    private int _specializations;

    /// <summary>
    /// 在函数入口尝试发布带类型保护的特化委托。无论成败都会清除请求；失败时保留通用委托，
    /// 不能内联的调用点停止采样。
    /// </summary>
    private CompiledFunction? TrySpecialize(FunctionTierTable tiers, FunctionTierState state)
    {
        state.ClearSpecializationRequest();
        if (state.Specializations >= _jitPolicy.MaxSpecializationsPerFunction ||
            tiers.SpecializedRoots >= _jitPolicy.MaxSpecializedRoots)
        {
            _budgetBypasses++;
            state.StopFeedback();
            return null;
        }

        var session = new CompilationSession(_jitPolicy, tiers, state, specialize: true);
        var compiled = BuildTier(state, session, out _, out _);
        if (compiled is null || session.SpecializedSites == 0)
        {
            state.StopStableSites();
            return null;
        }

        state.PublishSpecialized(compiled, tiers);
        _specializations++;
        _compiledInstructions += session.InstructionCount;
        return compiled;
    }

    /// <summary>
    /// 取得稳定接收者类型在该调用点的可内联目标。只信任采样时从本虚拟机的方法内联缓存取出、
    /// 已证明唯一的绑定；跨模块、非公开、重载或形态不确定的目标都不在其中。
    /// </summary>
    private bool TryGetSpecializationTarget(
        CallSiteFeedback feedback, int argumentCount, [NotNullWhen(true)] out FunctionMetadata? target)
    {
        target = feedback.Binding is { CanFastPositional: true, DefiningModule: null, DeclaringClass: not null } binding &&
                 binding.ExpectedArgCount == argumentCount &&
                 IsFunctionInMainBytecodeFile(binding.Method.Function)
            ? binding.Method.Function
            : null;
        return target is not null;
    }
}
