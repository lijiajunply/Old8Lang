using System.Globalization;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.VM;
using Old8Lang.Hosting;
using VirtualMachine = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Benchmarks.Benchmarks.VM.Tiering;

/// <summary>按策略名创建虚拟机。</summary>
internal static class VmTieringPolicies
{
    /// <summary>
    /// 支持 off、eager、observe、adaptive、shared（adaptive 加跨实例 Tier 1 复用）、osr（adaptive 加受限循环替换）、shared-osr、
    /// tier2（adaptive 加单态特化），以及显式阈值 <c>adaptive:入口:回跳</c>。
    /// <c>eager-host</c> 经宿主公开入口使用默认策略，与没有内部工厂的旧版程序走同一构造路径，供 G1 对照。
    /// </summary>
    public static VirtualMachine Create(Old8Host host, BytecodeFile bytecode, string policy) =>
        policy == "eager-host"
            ? host.CreateVirtualMachine(bytecode)
            : VirtualMachine.Create(
                bytecode, Parse(policy), standardLibraries: host.StandardLibraries, dslPlugins: host.DslPlugins);

    /// <summary>读取实例实际采用的策略标识，不依赖调用方自报的字符串。</summary>
    public static string PolicyMarker(VirtualMachine vm) => Marker(vm.JitPolicy);

    /// <summary>命令行策略名对应的预期实际策略标识，供测量前核对实例。</summary>
    public static string ExpectedPolicyMarker(string policy) => Marker(Parse(policy));

    private static string Marker(VmJitPolicy policy) => policy.Mode switch
    {
        VmJitMode.Off => "off",
        VmJitMode.Eager => "eager",
        _ when policy.ObserveOnly => "observe",
        _ when policy.Specialize => "tier2",
        _ when policy.ShareTier1 && policy.ReplaceLoops => "shared-osr",
        _ when policy.ShareTier1 => "shared",
        _ when policy.ReplaceLoops => "osr",
        _ => "adaptive"
    };

    /// <summary>返回虚拟机的分层诊断摘要。</summary>
    public static string Describe(VirtualMachine vm)
    {
        var snapshot = vm.GetJitSnapshot();
        var functions = snapshot.Functions.Select(function =>
            $"{function.Name}:{function.Tier}/{function.Entries}/{function.BackEdges}/{function.Rejection}");
        return string.Create(CultureInfo.InvariantCulture,
            $"{snapshot.Mode} policy={PolicyMarker(vm)} attempts={snapshot.CompileAttempts} ok={snapshot.CompileSuccesses} " +
            $"compileMs={snapshot.CompileTime.TotalMilliseconds:0.###} delegates={snapshot.DelegateExecutions} adopted={snapshot.SharedAdoptions} osr={snapshot.LoopEntries} " +
            $"[{string.Join(' ', functions)}]");
    }

    /// <summary>读取累计编译与委托执行次数；只能在计时区间外调用。</summary>
    public static VmTieringJitCounters? Counters(VirtualMachine vm)
    {
        var snapshot = vm.GetJitSnapshot();
        return new VmTieringJitCounters(
            snapshot.Mode.ToString(), snapshot.CompileAttempts, snapshot.CompileSuccesses, snapshot.DelegateExecutions);
    }

    /// <summary>该虚拟机累计花在构建委托上的时间。</summary>
    public static double CompileMilliseconds(VirtualMachine vm) => vm.GetJitSnapshot().CompileTime.TotalMilliseconds;

    public static int TrackedFunctions(VirtualMachine vm) => vm.GetJitSnapshot().Functions.Count;

    private static VmJitPolicy Parse(string policy)
    {
        var parts = policy.Split(':');
        return parts[0] switch
        {
            "off" => VmJitPolicy.Off,
            "eager" => VmJitPolicy.Eager,
            "observe" => VmJitPolicy.Adaptive with { ObserveOnly = true },
            "adaptive" when parts.Length == 1 => VmJitPolicy.Adaptive,
            "shared" => VmJitPolicy.Adaptive with { ShareTier1 = true },
            "osr" => VmJitPolicy.Adaptive with { ReplaceLoops = true },
            "shared-osr" => VmJitPolicy.Adaptive with { ShareTier1 = true, ReplaceLoops = true },
            "tier2" => VmJitPolicy.Adaptive with { Specialize = true },
            "adaptive" when parts.Length == 3 => VmJitPolicy.Adaptive with
            {
                EntryThreshold = int.Parse(parts[1], CultureInfo.InvariantCulture),
                BackEdgeThreshold = int.Parse(parts[2], CultureInfo.InvariantCulture)
            },
            _ => throw new ArgumentException($"未知策略 '{policy}'。", nameof(policy))
        };
    }
}
