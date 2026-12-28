using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>同一份字节码的多个虚拟机之间复用无状态的 Tier 1 委托。</summary>
public partial class VirtualMachine
{
    private readonly SharedTier1Cache? _sharedTier1;
    private int _sharedAdoptions;

    // 构建期间查过本文件之外的类：结论取决于本虚拟机加载的模块，产物不能给别的实例用。
    private bool _buildUsedExternalClass;

    /// <summary>
    /// 每个版本首次进入时查询一次：别的虚拟机已编译或已达标的函数直接视为达标，走正常的晋级流程。
    /// </summary>
    private void ApplySharedHeat(FunctionTierState state)
    {
        if (_sharedTier1 is { } shared && state is { Entries: 1, Tier: FunctionTier.Cold } &&
            shared.IsHot(new SharedTier1Key(state.Function, _jitPolicy)))
        {
            state.MarkBackEdgesReady();
        }
    }

    /// <summary>帧退出时函数已达标：没有下一次进入的函数也能让后续虚拟机受益。</summary>
    private void ShareHeat(FunctionTierState state)
    {
        if (_sharedTier1 is { } shared && state.AreBackEdgesReady && state.Tier == FunctionTier.Cold)
        {
            shared.MarkHot(new SharedTier1Key(state.Function, _jitPolicy));
        }
    }

    private CompiledFunction? TryAdoptShared(FunctionTierTable tiers, FunctionTierState state)
    {
        if (_sharedTier1?.Find(new SharedTier1Key(state.Function, _jitPolicy)) is not { } artifact)
        {
            return null;
        }

        var compiled = artifact.Bind(state, tiers);
        state.Publish(compiled, []);
        tiers.CompiledRoots++;
        _sharedAdoptions++;
        return compiled;
    }

    /// <summary>发布刚构建的委托；构建失败或产物含实例相关内容时记为不可共享，免得每个新实例都重复失败。</summary>
    private void ShareTier1(FunctionTierState state, CompiledFunction? compiled)
    {
        if (_sharedTier1 is not { } shared)
        {
            return;
        }

        var key = new SharedTier1Key(state.Function, _jitPolicy);
        if (compiled is not null && !_buildUsedExternalClass &&
            SharedTier1Artifact.TryCreate(new BytecodeVersion(state.Function), compiled) is { } artifact)
        {
            shared.Publish(key, artifact);
        }
        else
        {
            shared.MarkUnshareable(key);
        }
    }
}
