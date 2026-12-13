using System.Reflection;
using Old8Lang.Concurrency;
using Old8Lang.Runtime;

namespace Old8Lang.GlobalFunctions.Implementations.Concurrency;

/// <summary>
/// SemaphoreCreate 函数 - 创建信号量
/// </summary>
public sealed class SemaphoreCreateFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["SemaphoreCreate"];
    public override string[] ParameterNames => ["initialCount", "maxCount"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.CreateSemaphore));

    protected override int Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.CreateSemaphore(arguments[0], arguments[1]);
}

/// <summary>
/// SemaphoreAcquire 函数 - 获取信号量（阻塞）
/// </summary>
public sealed class SemaphoreAcquireFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["SemaphoreAcquire"];
    public override string[] ParameterNames => ["semaphoreId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.AcquireSemaphore));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.AcquireSemaphore(arguments[0]);
}

/// <summary>
/// SemaphoreTryAcquire 函数 - 尝试获取信号量（带超时）
/// </summary>
public sealed class SemaphoreTryAcquireFunction : IntResourceGlobalFunction<bool>
{
    public override string[] Names => ["SemaphoreTryAcquire"];
    public override string[] ParameterNames => ["semaphoreId", "timeoutMs"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.TryAcquireSemaphore));

    protected override bool Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.TryAcquireSemaphore(arguments[0], arguments[1]);
}

/// <summary>
/// SemaphoreRelease 函数 - 释放信号量
/// </summary>
public sealed class SemaphoreReleaseFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["SemaphoreRelease"];
    public override string[] ParameterNames => ["semaphoreId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.ReleaseSemaphore));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.ReleaseSemaphore(arguments[0]);
}

/// <summary>
/// SemaphoreDispose 函数 - 销毁信号量
/// </summary>
public sealed class SemaphoreDisposeFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["SemaphoreDispose"];
    public override string[] ParameterNames => ["semaphoreId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.DisposeSemaphore));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.DisposeSemaphore(arguments[0]);
}