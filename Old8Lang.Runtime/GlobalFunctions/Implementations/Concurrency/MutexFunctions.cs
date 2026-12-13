using System.Reflection;
using Old8Lang.Concurrency;
using Old8Lang.Runtime;

namespace Old8Lang.GlobalFunctions.Implementations.Concurrency;

/// <summary>
/// MutexCreate 函数 - 创建互斥锁
/// </summary>
public sealed class MutexCreateFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["MutexCreate"];
    public override string[] ParameterNames => [];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.CreateMutex));

    protected override int Invoke(ReadOnlySpan<int> arguments) => ResourceManager.CreateMutex();
}

/// <summary>
/// MutexLock 函数 - 获取互斥锁（阻塞）
/// </summary>
public sealed class MutexLockFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["MutexLock"];
    public override string[] ParameterNames => ["mutexId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.LockMutex));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.LockMutex(arguments[0]);
}

/// <summary>
/// MutexTryLock 函数 - 尝试获取互斥锁（带超时）
/// </summary>
public sealed class MutexTryLockFunction : IntResourceGlobalFunction<bool>
{
    public override string[] Names => ["MutexTryLock"];
    public override string[] ParameterNames => ["mutexId", "timeoutMs"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.TryLockMutex));

    protected override bool Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.TryLockMutex(arguments[0], arguments[1]);
}

/// <summary>
/// MutexUnlock 函数 - 释放互斥锁
/// </summary>
public sealed class MutexUnlockFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["MutexUnlock"];
    public override string[] ParameterNames => ["mutexId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.UnlockMutex));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.UnlockMutex(arguments[0]);
}

/// <summary>
/// MutexDispose 函数 - 销毁互斥锁
/// </summary>
public sealed class MutexDisposeFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["MutexDispose"];
    public override string[] ParameterNames => ["mutexId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.DisposeMutex));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.DisposeMutex(arguments[0]);
}