using System.Reflection;
using Old8Lang.Concurrency;
using Old8Lang.Runtime;

namespace Old8Lang.GlobalFunctions.Implementations.Concurrency;

/// <summary>
/// CountDownLatchCreate 函数 - 创建倒计时闩锁
/// </summary>
public sealed class CountDownLatchCreateFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["CountDownLatchCreate"];
    public override string[] ParameterNames => ["count"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.CreateCountDownLatch));

    protected override int Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.CreateCountDownLatch(arguments[0]);
}

/// <summary>
/// CountDownLatchCountDown 函数 - 倒计数一次
/// </summary>
public sealed class CountDownLatchCountDownFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["CountDownLatchCountDown"];
    public override string[] ParameterNames => ["latchId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.CountDown));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.CountDown(arguments[0]);
}

/// <summary>
/// CountDownLatchWait 函数 - 等待倒计数归零（阻塞）
/// </summary>
public sealed class CountDownLatchWaitFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["CountDownLatchWait"];
    public override string[] ParameterNames => ["latchId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.WaitCountDownLatch));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.WaitCountDownLatch(arguments[0]);
}

/// <summary>
/// CountDownLatchWaitTimeout 函数 - 带超时等待倒计数归零
/// </summary>
public sealed class CountDownLatchWaitTimeoutFunction : IntResourceGlobalFunction<bool>
{
    public override string[] Names => ["CountDownLatchWaitTimeout"];
    public override string[] ParameterNames => ["latchId", "timeoutMs"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.WaitCountDownLatchTimeout));

    protected override bool Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.WaitCountDownLatchTimeout(arguments[0], arguments[1]);
}

/// <summary>
/// CountDownLatchGetCount 函数 - 获取剩余计数
/// </summary>
public sealed class CountDownLatchGetCountFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["CountDownLatchGetCount"];
    public override string[] ParameterNames => ["latchId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.GetCountDownLatchCount));

    protected override int Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.GetCountDownLatchCount(arguments[0]);
}

/// <summary>
/// CountDownLatchDispose 函数 - 销毁倒计时闩锁
/// </summary>
public sealed class CountDownLatchDisposeFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["CountDownLatchDispose"];
    public override string[] ParameterNames => ["latchId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.DisposeCountDownLatch));

    protected override void Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.DisposeCountDownLatch(arguments[0]);
}