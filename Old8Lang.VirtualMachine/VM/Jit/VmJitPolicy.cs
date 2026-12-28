using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Metadata;

[assembly: System.Reflection.AssemblyMetadata(
    Old8Lang.Bytecode.VM.VmJitBuildPolicy.MetadataKey,
    Old8Lang.Bytecode.VM.VmJitBuildPolicy.DefaultPolicyName)]

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 编译期默认策略名称。唯一来源是 O8VmJitDefault 属性对应的条件编译常量；
/// 程序集元数据 marker 与 VmJitPolicy.Default 都读取同一个常量，避免自报标签与实际策略脱节。
/// </summary>
internal static class VmJitBuildPolicy
{
    public const string MetadataKey = "Old8Lang.VmJitDefaultPolicy";

#if O8_VM_JIT_OFF
    public const string DefaultPolicyName = "Off";
#elif O8_VM_JIT_ADAPTIVE
    public const string DefaultPolicyName = "Adaptive";
#elif O8_VM_JIT_SHARED_OSR
    public const string DefaultPolicyName = "SharedOsr";
#else
    public const string DefaultPolicyName = "Eager";
#endif
}

/// <summary>VM 函数编译策略。</summary>
internal enum VmJitMode : byte
{
    /// <summary>不读、不写、不触发编译委托，始终执行字节码。</summary>
    Off,

    /// <summary>首次进入时尝试编译，产物挂在函数元数据上供多个虚拟机共享。</summary>
    Eager,

    /// <summary>先执行字节码并记录热度，达到阈值后编译；全部状态归虚拟机实例所有。</summary>
    Adaptive
}

/// <summary>
/// 创建虚拟机时确定的不可变编译策略。派生虚拟机（worker、模块）沿用同一策略，但各自持有画像与委托。
/// </summary>
internal sealed record VmJitPolicy
{
    public static VmJitPolicy Off { get; } = new() { Mode = VmJitMode.Off };

    public static VmJitPolicy Eager { get; } = new() { Mode = VmJitMode.Eager };

    public static VmJitPolicy Adaptive { get; } = new() { Mode = VmJitMode.Adaptive };

    /// <summary>仅供端到端对照构建：Adaptive 加跨实例 Tier 1 复用与受限循环替换。</summary>
    public static VmJitPolicy SharedOsr { get; } = Adaptive with { ShareTier1 = true, ReplaceLoops = true };

    private static readonly VmJitPolicy DefaultInstance = VmJitBuildPolicy.DefaultPolicyName switch
    {
        "Off" => Off,
        "Adaptive" => Adaptive,
        "SharedOsr" => SharedOsr,
        _ => Eager
    };

    /// <summary>公开构造函数使用的策略；仅端到端对照构建通过 O8VmJitDefault 属性替换。</summary>
    public static VmJitPolicy Default => DefaultInstance;

    public VmJitMode Mode { get; init; }

    /// <summary>只记录预期晋级点，不发起编译。</summary>
    public bool ObserveOnly { get; init; }

    /// <summary>第几次进入（含首次）时尝试编译。</summary>
    public int EntryThreshold { get; init; } = 2_048;

    /// <summary>累计多少次已取回跳后，下一次进入即尝试编译；0 表示不采集回跳。</summary>
    public int BackEdgeThreshold { get; init; } = 16_384;

    public int MaxCompiledRoots { get; init; } = 64;

    /// <summary>单次构建最多涉及的函数数（根函数加内联体）。</summary>
    public int MaxFunctionsPerBuild { get; init; } = 8;

    public int MaxInstructionsPerBuild { get; init; } = 4_096;

    /// <summary>可恢复失败后，隔多少次进入再尝试。</summary>
    public int RetryInterval { get; init; } = 256;

    /// <summary>同一字节码版本连续可恢复失败多少次后停止尝试。</summary>
    public int MaxTransientFailures { get; init; } = 2;

    public int MaxTrackedFunctions { get; init; } = 1_024;

    /// <summary>单次长循环达标后从循环头转入编译委托（受限 OSR）；默认关闭，只对 Adaptive 有效。</summary>
    public bool ReplaceLoops { get; init; }

    /// <summary>
    /// 在共用同一份字节码文件的虚拟机之间复用无状态的 Tier 1 委托与达标标记。默认关闭；
    /// 委托体会嵌入本实例反馈或画像的配置不参与共享。
    /// </summary>
    public bool ShareTier1 { get; init; }

    public bool SharesTier1 =>
        ShareTier1 && Mode == VmJitMode.Adaptive && !ObserveOnly && !Specialize && !ProfileCallSites;

    /// <summary>按调用点反馈发布带类型保护的单态特化（Tier 2）。</summary>
    public bool Specialize { get; init; }

    /// <summary>同一接收者类型连续主导多少次采样后才允许特化；类型一变就重新累计。</summary>
    public int SpecializationMinSamples { get; init; } = 1_000;

    /// <summary>采样窗口长度；连续两个窗口由同一类型占 95% 以上才算稳定。</summary>
    public int SpecializationWindow { get; init; } = 128;

    /// <summary>窗口不稳定或降级后，调用点休眠多少次执行再采样。</summary>
    public int SpecializationCooldown { get; init; } = 256;

    /// <summary>累计多少个窗口没有主导类型或主导类型改变后，调用点永久停止采样。</summary>
    public int MaxUnstableWindows { get; init; } = 8;

    /// <summary>最近多少次执行内统计保护失败。</summary>
    public int GuardFailureWindow { get; init; } = 64;

    public int GuardFailureLimit { get; init; } = 8;

    public int MaxSpecializationsPerFunction { get; init; } = 2;

    public int MaxSpecializedRoots { get; init; } = 16;

    public int MaxFeedbackSitesPerFunction { get; init; } = 16;

    /// <summary>记录编译代码中每个方法调用点的分派走向；仅供诊断，默认关闭，只对 Adaptive 有效。</summary>
    public bool ProfileCallSites { get; init; }

    public int MaxTrackedCallSites { get; init; } = 1_024;

    /// <summary>模拟平台缺少动态代码能力；只能追加否决，不能推翻平台的否定结果。</summary>
    public bool DenyDynamicCode { get; init; }

    /// <summary>构建前调用的故障注入点，仅供测试。</summary>
    public Action<FunctionMetadata>? BeforeBuild { get; init; }

    public bool AllowsCompiledCode =>
        Mode != VmJitMode.Off &&
        !DenyDynamicCode &&
        RuntimeFeature.IsDynamicCodeSupported &&
        RuntimeFeature.IsDynamicCodeCompiled;
}

/// <summary>供基准测量只读核对实例实际采用的不可变策略。</summary>
public partial class VirtualMachine
{
    internal VmJitPolicy JitPolicy => _jitPolicy;
}
