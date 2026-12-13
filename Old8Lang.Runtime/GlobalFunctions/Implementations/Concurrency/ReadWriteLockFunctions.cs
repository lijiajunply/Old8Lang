using System.Reflection;
using Old8Lang.Concurrency;
using Old8Lang.Runtime;

namespace Old8Lang.GlobalFunctions.Implementations.Concurrency;

/// <summary>
/// ReadWriteLockCreate 函数 - 创建读写锁
/// </summary>
public sealed class ReadWriteLockCreateFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["ReadWriteLockCreate"];
    public override string[] ParameterNames => [];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.CreateReadWriteLock));

    protected override int Invoke(ReadOnlySpan<int> arguments) => ResourceManager.CreateReadWriteLock();
}

/// <summary>
/// ReadLockAcquire 函数 - 获取读锁
/// </summary>
public sealed class ReadLockAcquireFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["ReadLockAcquire"];
    public override string[] ParameterNames => ["lockId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.AcquireReadLock));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.AcquireReadLock(arguments[0]);
}

/// <summary>
/// ReadLockRelease 函数 - 释放读锁
/// </summary>
public sealed class ReadLockReleaseFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["ReadLockRelease"];
    public override string[] ParameterNames => ["lockId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.ReleaseReadLock));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.ReleaseReadLock(arguments[0]);
}

/// <summary>
/// WriteLockAcquire 函数 - 获取写锁
/// </summary>
public sealed class WriteLockAcquireFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["WriteLockAcquire"];
    public override string[] ParameterNames => ["lockId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.AcquireWriteLock));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.AcquireWriteLock(arguments[0]);
}

/// <summary>
/// WriteLockRelease 函数 - 释放写锁
/// </summary>
public sealed class WriteLockReleaseFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["WriteLockRelease"];
    public override string[] ParameterNames => ["lockId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.ReleaseWriteLock));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.ReleaseWriteLock(arguments[0]);
}

/// <summary>
/// ReadLockTryAcquire 函数 - 尝试获取读锁（带超时）
/// </summary>
public sealed class ReadLockTryAcquireFunction : IntResourceGlobalFunction<bool>
{
    public override string[] Names => ["ReadLockTryAcquire"];
    public override string[] ParameterNames => ["lockId", "timeoutMs"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.TryAcquireReadLock));

    protected override bool Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.TryAcquireReadLock(arguments[0], arguments[1]);
}

/// <summary>
/// WriteLockTryAcquire 函数 - 尝试获取写锁（带超时）
/// </summary>
public sealed class WriteLockTryAcquireFunction : IntResourceGlobalFunction<bool>
{
    public override string[] Names => ["WriteLockTryAcquire"];
    public override string[] ParameterNames => ["lockId", "timeoutMs"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.TryAcquireWriteLock));

    protected override bool Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.TryAcquireWriteLock(arguments[0], arguments[1]);
}

/// <summary>
/// ReadWriteLockDispose 函数 - 销毁读写锁
/// </summary>
public sealed class ReadWriteLockDisposeFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["ReadWriteLockDispose"];
    public override string[] ParameterNames => ["lockId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.DisposeReadWriteLock));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.DisposeReadWriteLock(arguments[0]);
}