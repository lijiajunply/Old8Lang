using System.Reflection;
using Old8Lang.Concurrency;
using Old8Lang.Runtime;

namespace Old8Lang.GlobalFunctions.Implementations.Concurrency;

/// <summary>
/// CyclicBarrierCreate 函数 - 创建循环屏障
/// </summary>
public sealed class CyclicBarrierCreateFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["CyclicBarrierCreate"];
    public override string[] ParameterNames => ["participantCount"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.CreateCyclicBarrier));

    protected override int Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.CreateCyclicBarrier(arguments[0]);
}

/// <summary>
/// CyclicBarrierAwait 函数 - 在屏障上等待（阻塞）
/// </summary>
public sealed class CyclicBarrierAwaitFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["CyclicBarrierAwait"];
    public override string[] ParameterNames => ["barrierId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.AwaitCyclicBarrier));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.AwaitCyclicBarrier(arguments[0]);
}

/// <summary>
/// CyclicBarrierAwaitTimeout 函数 - 带超时在屏障上等待
/// </summary>
public sealed class CyclicBarrierAwaitTimeoutFunction : IntResourceGlobalFunction<bool>
{
    public override string[] Names => ["CyclicBarrierAwaitTimeout"];
    public override string[] ParameterNames => ["barrierId", "timeoutMs"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.AwaitCyclicBarrierTimeout));

    protected override bool Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.AwaitCyclicBarrierTimeout(arguments[0], arguments[1]);
}

/// <summary>
/// CyclicBarrierGetParticipantCount 函数 - 获取参与方数量
/// </summary>
public sealed class CyclicBarrierGetParticipantCountFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["CyclicBarrierGetParticipantCount"];
    public override string[] ParameterNames => ["barrierId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.GetCyclicBarrierParticipantCount));

    protected override int Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.GetCyclicBarrierParticipantCount(arguments[0]);
}

/// <summary>
/// CyclicBarrierGetWaitingCount 函数 - 获取当前等待数量
/// </summary>
public sealed class CyclicBarrierGetWaitingCountFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["CyclicBarrierGetWaitingCount"];
    public override string[] ParameterNames => ["barrierId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.GetCyclicBarrierWaitingCount));

    protected override int Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.GetCyclicBarrierWaitingCount(arguments[0]);
}

/// <summary>
/// CyclicBarrierDispose 函数 - 销毁循环屏障
/// </summary>
public sealed class CyclicBarrierDisposeFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["CyclicBarrierDispose"];
    public override string[] ParameterNames => ["barrierId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.DisposeCyclicBarrier));

    protected override void Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.DisposeCyclicBarrier(arguments[0]);
}