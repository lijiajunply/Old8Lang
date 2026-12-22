using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;

namespace Old8Lang.Concurrency;

/// <summary>
/// Channel 接收结果
/// </summary>
public readonly struct ChannelReceiveResult
{
    /// <summary>
    /// 是否成功接收
    /// </summary>
    public bool Success { get; init; }

    /// <summary>
    /// 接收到的值（可能为 null）
    /// </summary>
    public object? Value { get; init; }

    /// <summary>
    /// Channel 是否已关闭
    /// </summary>
    public bool IsChannelClosed { get; init; }

    /// <summary>
    /// 表示接收失败的结果
    /// </summary>
    public static ChannelReceiveResult Failed => new() { Success = false, Value = null };

    /// <summary>
    /// 表示 Channel 已关闭的结果
    /// </summary>
    public static ChannelReceiveResult Closed => new() { Success = false, Value = null, IsChannelClosed = true };

    /// <summary>
    /// 表示接收成功的结果
    /// </summary>
    public static ChannelReceiveResult FromValue(object? value) => new() { Success = true, Value = value };
}

/// <summary>
/// 并发资源管理器的只读活动资源快照（用于长时稳定性与生命周期验收）。
/// </summary>
public readonly record struct ResourceSnapshot(
    int Threads,
    int ThreadPayloads,
    int Channels,
    int AtomicInts,
    int Mutexes,
    int Semaphores,
    int ReadWriteLocks,
    int CountDownLatches,
    int CyclicBarriers,
    int CancellationTokenSources,
    int TotalTrackedResources);

/// <summary>
/// 资源管理器 - 统一管理所有并发资源
/// </summary>
public static class ResourceManager
{
    // 资源类型枚举
    private enum ResourceType
    {
        Mutex,
        Semaphore,
        AtomicInt,
        Channel,
        ReadWriteLock,
        CountDownLatch,
        CyclicBarrier,
        CancellationTokenSource,
        Thread
    }

    // 资源类型映射
    private static readonly ConcurrentDictionary<int, ResourceType> ResourceTypes = new();

    // 存储各类资源
    private static readonly ConcurrentDictionary<int, ResourceWrapper<MutexImpl>> Mutexes = new();
    private static readonly ConcurrentDictionary<int, ResourceWrapper<SemaphoreSlim>> Semaphores = new();
    private static readonly ConcurrentDictionary<int, ResourceWrapper<AtomicIntImpl>> AtomicInts = new();
    private static readonly ConcurrentDictionary<int, ResourceWrapper<Channel<object>>> Channels = new();
    private static readonly ConcurrentDictionary<int, ResourceWrapper<ReaderWriterLockSlim>> ReadWriteLocks = new();
    private static readonly ConcurrentDictionary<int, ResourceWrapper<CountDownLatchImpl>> CountDownLatches = new();
    private static readonly ConcurrentDictionary<int, ResourceWrapper<CyclicBarrierImpl>> CyclicBarriers = new();

    private static readonly ConcurrentDictionary<int, ResourceWrapper<CancellationTokenSource>>
        CancellationTokenSources = new();

    private static readonly ConcurrentDictionary<int, ResourceWrapper<VMThreadWrapper>> Threads = new();

    /// <summary>
    /// 线程负载表：线程 id -> (spawn 的函数对象, 参数)，供 Retry 重新执行。
    /// </summary>
    private static readonly ConcurrentDictionary<int, (object? FuncObject, object?[] Arguments)> ThreadPayloads = new();

    // ID 计数器
    private static int _mutexIdCounter;
    private static int _semaphoreIdCounter;
    private static int _atomicIntIdCounter;
    private static int _channelIdCounter;
    private static int _readWriteLockIdCounter;
    private static int _countDownLatchIdCounter;
    private static int _cyclicBarrierIdCounter;
    private static int _cancellationTokenSourceIdCounter;
    private static int _threadIdCounter;

    // 裸 ID 线程路径的惰性空闲清理参数
    private const int CompletedThreadCleanupThreshold = 1024;
    private static readonly long CompletedThreadCleanupIntervalTicks = TimeSpan.FromSeconds(60).Ticks;
    private static long _lastCompletedThreadCleanupTicks;

    #region 辅助方法

    /// <summary>
    /// 验证并获取资源，如果不存在则抛出异常
    /// </summary>
    /// <typeparam name="T">资源类型</typeparam>
    /// <param name="resourceId">资源ID</param>
    /// <param name="storage">资源存储字典</param>
    /// <param name="resourceTypeName">资源类型名称（用于异常消息）</param>
    /// <returns>资源包装器</returns>
    private static ResourceWrapper<T> ValidateAndGetResource<T>(
        int resourceId,
        ConcurrentDictionary<int, ResourceWrapper<T>> storage,
        string resourceTypeName)
        where T : class
    {
        if (!storage.TryGetValue(resourceId, out var wrapper))
        {
            throw new ArgumentException($"{resourceTypeName} ID {resourceId} 不存在");
        }

        return wrapper;
    }

    #endregion

    #region Mutex

    public static int CreateMutex()
    {
        var id = Interlocked.Increment(ref _mutexIdCounter);
        Mutexes[id] = new ResourceWrapper<MutexImpl>(new MutexImpl());
        ResourceTypes[id] = ResourceType.Mutex;
        return id;
    }

    public static void LockMutex(int mutexId)
    {
        var wrapper = ValidateAndGetResource(mutexId, Mutexes, "Mutex");
        wrapper.UpdateLastAccessTime();
        wrapper.Resource.Lock();
    }

    public static bool TryLockMutex(int mutexId, int timeoutMs)
    {
        var wrapper = ValidateAndGetResource(mutexId, Mutexes, "Mutex");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.TryLock(timeoutMs);
    }

    public static void UnlockMutex(int mutexId)
    {
        var wrapper = ValidateAndGetResource(mutexId, Mutexes, "Mutex");
        wrapper.UpdateLastAccessTime();
        wrapper.Resource.Unlock();
    }

    public static void DisposeMutex(int mutexId)
    {
        if (Mutexes.TryRemove(mutexId, out var wrapper))
        {
            wrapper.Resource.Dispose();
            ResourceTypes.TryRemove(mutexId, out _);
        }
    }

    #endregion

    #region Semaphore

    public static int CreateSemaphore(int initialCount, int maxCount)
    {
        if (initialCount < 0 || maxCount < 1 || initialCount > maxCount)
        {
            throw new ArgumentException("信号量参数无效");
        }

        var id = Interlocked.Increment(ref _semaphoreIdCounter);
        Semaphores[id] = new ResourceWrapper<SemaphoreSlim>(new SemaphoreSlim(initialCount, maxCount));
        ResourceTypes[id] = ResourceType.Semaphore;
        return id;
    }

    public static void AcquireSemaphore(int semaphoreId)
    {
        var wrapper = ValidateAndGetResource(semaphoreId, Semaphores, "Semaphore");
        wrapper.UpdateLastAccessTime();
        wrapper.Resource.Wait();
    }

    public static bool TryAcquireSemaphore(int semaphoreId, int timeoutMs)
    {
        var wrapper = ValidateAndGetResource(semaphoreId, Semaphores, "Semaphore");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.Wait(timeoutMs);
    }

    public static void ReleaseSemaphore(int semaphoreId)
    {
        var wrapper = ValidateAndGetResource(semaphoreId, Semaphores, "Semaphore");
        wrapper.UpdateLastAccessTime();
        wrapper.Resource.Release();
    }

    public static void DisposeSemaphore(int semaphoreId)
    {
        if (Semaphores.TryRemove(semaphoreId, out var wrapper))
        {
            wrapper.Resource.Dispose();
            ResourceTypes.TryRemove(semaphoreId, out _);
        }
    }

    #endregion

    #region AtomicInt

    public static int CreateAtomicInt(int initialValue)
    {
        var id = Interlocked.Increment(ref _atomicIntIdCounter);
        AtomicInts[id] = new ResourceWrapper<AtomicIntImpl>(new AtomicIntImpl(initialValue));
        ResourceTypes[id] = ResourceType.AtomicInt;
        return id;
    }

    public static int GetAtomicInt(int atomicId)
    {
        var wrapper = ValidateAndGetResource(atomicId, AtomicInts, "AtomicInt");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.Get();
    }

    public static void SetAtomicInt(int atomicId, int newValue)
    {
        var wrapper = ValidateAndGetResource(atomicId, AtomicInts, "AtomicInt");
        wrapper.UpdateLastAccessTime();
        wrapper.Resource.Set(newValue);
    }

    public static int IncrementAtomicInt(int atomicId)
    {
        var wrapper = ValidateAndGetResource(atomicId, AtomicInts, "AtomicInt");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.Increment();
    }

    public static int DecrementAtomicInt(int atomicId)
    {
        var wrapper = ValidateAndGetResource(atomicId, AtomicInts, "AtomicInt");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.Decrement();
    }

    public static int AddAtomicInt(int atomicId, int delta)
    {
        var wrapper = ValidateAndGetResource(atomicId, AtomicInts, "AtomicInt");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.Add(delta);
    }

    public static bool CompareAndSetAtomicInt(int atomicId, int expectedValue, int newValue)
    {
        var wrapper = ValidateAndGetResource(atomicId, AtomicInts, "AtomicInt");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.CompareAndSet(expectedValue, newValue);
    }

    public static void DisposeAtomicInt(int atomicId)
    {
        AtomicInts.TryRemove(atomicId, out _);
        ResourceTypes.TryRemove(atomicId, out _);
    }

    #endregion

    #region Channel

    public static int CreateChannel()
    {
        var id = Interlocked.Increment(ref _channelIdCounter);
        Channels[id] = new ResourceWrapper<Channel<object>>(Channel.CreateUnbounded<object>());
        ResourceTypes[id] = ResourceType.Channel;
        return id;
    }

    public static int CreateBoundedChannel(int capacity)
    {
        if (capacity < 1)
        {
            throw new ArgumentException("通道容量必须大于等于1");
        }

        var id = Interlocked.Increment(ref _channelIdCounter);
        Channels[id] = new ResourceWrapper<Channel<object>>(Channel.CreateBounded<object>(new BoundedChannelOptions(capacity)
        {
            SingleReader = false,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
            // 同步阻塞的 Send/Receive 会对 ValueTask 调用 AsTask()；若允许内联续体，
            // TryWrite 会在线程内直接触发 ValueTaskSourceAsTask 回调，存在 BCL 状态竞态崩溃。
            AllowSynchronousContinuations = false
        }));
        ResourceTypes[id] = ResourceType.Channel;
        return id;
    }

    public static void SendChannel(int channelId, object value)
    {
        var wrapper = ValidateAndGetResource(channelId, Channels, "Channel");
        wrapper.UpdateLastAccessTime();
        var writer = wrapper.Resource.Writer;
        if (writer.TryWrite(value))
        {
            return;
        }

        // 对于有界通道，队列已满时 WriteAsync 可能返回未完成 ValueTask。
        // 通过 AsTask() 阻塞等待，避免直接 GetResult 导致 “The asynchronous operation has not completed”。
        writer.WriteAsync(value).AsTask().GetAwaiter().GetResult();
    }

    public static bool TrySendChannel(int channelId, object value, int timeoutMs)
    {
        var wrapper = ValidateAndGetResource(channelId, Channels, "Channel");
        wrapper.UpdateLastAccessTime();
        var writer = wrapper.Resource.Writer;

        if (writer.TryWrite(value))
        {
            return true;
        }

        try
        {
            if (timeoutMs == 0)
            {
                return false;
            }

            if (timeoutMs < 0)
            {
                writer.WriteAsync(value).AsTask().GetAwaiter().GetResult();
                return true;
            }

            var spinWait = new SpinWait();
            var deadline = Stopwatch.GetTimestamp() + TimeoutToStopwatchTicks(timeoutMs);
            while (Stopwatch.GetTimestamp() <= deadline)
            {
                if (writer.TryWrite(value))
                {
                    return true;
                }

                if (wrapper.Resource.Reader.Completion.IsCompleted)
                {
                    return false;
                }

                spinWait.SpinOnce();
            }

            return false;
        }
        catch (AggregateException ex) when (ex.InnerException is ChannelClosedException)
        {
            // Channel 已关闭，返回 false 表示发送失败
            return false;
        }
        catch (ChannelClosedException)
        {
            // Channel 已关闭，返回 false 表示发送失败
            return false;
        }
    }

    public static object ReceiveChannel(int channelId)
    {
        var wrapper = ValidateAndGetResource(channelId, Channels, "Channel");
        wrapper.UpdateLastAccessTime();
        using var blockingScope = VMThreadPoolCompatibility.EnterBlockingRegion();
        // 使用 AsTask().Result 来同步等待，避免 GetAwaiter().GetResult() 在异步操作未完成时抛出异常
        return wrapper.Resource.Reader.ReadAsync().AsTask().Result;
    }

    public static ChannelReceiveResult TryReceiveChannel(int channelId, int timeoutMs)
    {
        var wrapper = ValidateAndGetResource(channelId, Channels, "Channel");
        wrapper.UpdateLastAccessTime();
        var reader = wrapper.Resource.Reader;

        if (reader.TryRead(out var value))
        {
            return ChannelReceiveResult.FromValue(value);
        }

        // 非阻塞模式下，先检查 Channel 是否已关闭
        if (timeoutMs == 0)
        {
            if (reader.Completion.IsCompleted)
            {
                return ChannelReceiveResult.Closed;
            }

            return ChannelReceiveResult.Failed;
        }

        try
        {
            if (timeoutMs < 0)
            {
                using var infiniteBlockingScope = VMThreadPoolCompatibility.EnterBlockingRegion();
                return ChannelReceiveResult.FromValue(reader.ReadAsync().AsTask().GetAwaiter().GetResult());
            }

            // 先用极短无分配自旋吸收微秒级生产者追赶，命中时避免创建 CTS/定时器与 Task。
            var spinWait = new SpinWait();
            for (var attempt = 0; attempt < 6; attempt++)
            {
                if (reader.TryRead(out value))
                {
                    return ChannelReceiveResult.FromValue(value);
                }

                if (reader.Completion.IsCompleted)
                {
                    return ChannelReceiveResult.Closed;
                }

                spinWait.SpinOnce();
            }

            if (reader.TryRead(out value))
            {
                return ChannelReceiveResult.FromValue(value);
            }

            if (reader.Completion.IsCompleted)
            {
                return ChannelReceiveResult.Closed;
            }

            // 自旋未命中后进入阻塞等待：登记阻塞区域避免线程池饥饿，并以可取消等待避免空旋。
            using var timeoutBlockingScope = VMThreadPoolCompatibility.EnterBlockingRegion();
            using var timeoutCts = new CancellationTokenSource(timeoutMs);
            while (true)
            {
                if (reader.TryRead(out value))
                {
                    return ChannelReceiveResult.FromValue(value);
                }

                if (reader.Completion.IsCompleted)
                {
                    return ChannelReceiveResult.Closed;
                }

                if (!reader.WaitToReadAsync(timeoutCts.Token).AsTask().GetAwaiter().GetResult())
                {
                    return ChannelReceiveResult.Closed;
                }
            }
        }
        catch (OperationCanceledException)
        {
            return ChannelReceiveResult.Failed;
        }
        catch (ChannelClosedException)
        {
            return ChannelReceiveResult.Closed;
        }
    }

    private static long TimeoutToStopwatchTicks(int timeoutMs)
    {
        if (timeoutMs <= 0)
        {
            return 0;
        }

        return (long)(timeoutMs * (Stopwatch.Frequency / 1000d));
    }

    /// <summary>
    /// 检查指定 Channel 是否已关闭
    /// </summary>
    public static bool IsChannelClosed(int channelId)
    {
        return Channels.TryGetValue(channelId, out var wrapper) && wrapper.Resource.Reader.Completion.IsCompleted;
    }

    public static void CloseChannel(int channelId)
    {
        var wrapper = ValidateAndGetResource(channelId, Channels, "Channel");
        wrapper.UpdateLastAccessTime();
        wrapper.Resource.Writer.Complete();
    }

    public static void DisposeChannel(int channelId)
    {
        if (Channels.TryRemove(channelId, out var wrapper))
        {
            // 释放即关闭：唤醒阻塞在 Send/Receive 上的线程，避免永久阻塞。
            // 条目已移除，后续对同一 ID 的操作仍会报“不存在”。
            wrapper.Resource.Writer.TryComplete();
        }

        ResourceTypes.TryRemove(channelId, out _);
    }

    #endregion

    #region ReadWriteLock

    public static int CreateReadWriteLock()
    {
        var id = Interlocked.Increment(ref _readWriteLockIdCounter);
        ReadWriteLocks[id] =
            new ResourceWrapper<ReaderWriterLockSlim>(new ReaderWriterLockSlim(LockRecursionPolicy.SupportsRecursion));
        ResourceTypes[id] = ResourceType.ReadWriteLock;
        return id;
    }

    public static void AcquireReadLock(int lockId)
    {
        var wrapper = ValidateAndGetResource(lockId, ReadWriteLocks, "读写锁");
        using var blockingScope = VMThreadPoolCompatibility.EnterBlockingRegion();
        wrapper.Resource.EnterReadLock();
        wrapper.UpdateLastAccessTime();
    }

    public static void ReleaseReadLock(int lockId)
    {
        var wrapper = ValidateAndGetResource(lockId, ReadWriteLocks, "读写锁");
        wrapper.Resource.ExitReadLock();
    }

    public static void AcquireWriteLock(int lockId)
    {
        var wrapper = ValidateAndGetResource(lockId, ReadWriteLocks, "读写锁");
        using var blockingScope = VMThreadPoolCompatibility.EnterBlockingRegion();
        wrapper.Resource.EnterWriteLock();
        wrapper.UpdateLastAccessTime();
    }

    public static void ReleaseWriteLock(int lockId)
    {
        var wrapper = ValidateAndGetResource(lockId, ReadWriteLocks, "读写锁");
        wrapper.Resource.ExitWriteLock();
    }

    public static bool TryAcquireReadLock(int lockId, int timeoutMs)
    {
        var wrapper = ValidateAndGetResource(lockId, ReadWriteLocks, "读写锁");
        using var blockingScope = VMThreadPoolCompatibility.EnterBlockingRegion();
        bool acquired = wrapper.Resource.TryEnterReadLock(timeoutMs);
        if (acquired)
        {
            wrapper.UpdateLastAccessTime();
        }

        return acquired;
    }

    public static bool TryAcquireWriteLock(int lockId, int timeoutMs)
    {
        var wrapper = ValidateAndGetResource(lockId, ReadWriteLocks, "读写锁");
        using var blockingScope = VMThreadPoolCompatibility.EnterBlockingRegion();
        bool acquired = wrapper.Resource.TryEnterWriteLock(timeoutMs);
        if (acquired)
        {
            wrapper.UpdateLastAccessTime();
        }

        return acquired;
    }

    public static void DisposeReadWriteLock(int lockId)
    {
        if (ReadWriteLocks.TryRemove(lockId, out var wrapper))
        {
            wrapper.Resource.Dispose();
            ResourceTypes.TryRemove(lockId, out _);
        }
    }

    #endregion

    #region CountDownLatch

    public static int CreateCountDownLatch(int count)
    {
        var id = Interlocked.Increment(ref _countDownLatchIdCounter);
        CountDownLatches[id] = new ResourceWrapper<CountDownLatchImpl>(new CountDownLatchImpl(count));
        ResourceTypes[id] = ResourceType.CountDownLatch;
        return id;
    }

    public static void CountDown(int latchId)
    {
        var wrapper = ValidateAndGetResource(latchId, CountDownLatches, "倒计时锁");
        wrapper.Resource.CountDown();
        wrapper.UpdateLastAccessTime();
    }

    public static void WaitCountDownLatch(int latchId)
    {
        var wrapper = ValidateAndGetResource(latchId, CountDownLatches, "倒计时锁");
        wrapper.Resource.Wait();
        wrapper.UpdateLastAccessTime();
    }

    public static bool WaitCountDownLatchTimeout(int latchId, int timeoutMs)
    {
        var wrapper = ValidateAndGetResource(latchId, CountDownLatches, "倒计时锁");
        bool success = wrapper.Resource.Wait(timeoutMs);
        wrapper.UpdateLastAccessTime();
        return success;
    }

    public static int GetCountDownLatchCount(int latchId)
    {
        var wrapper = ValidateAndGetResource(latchId, CountDownLatches, "倒计时锁");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.GetCount();
    }

    public static void DisposeCountDownLatch(int latchId)
    {
        if (CountDownLatches.TryRemove(latchId, out var wrapper))
        {
            wrapper.Resource.Dispose();
            ResourceTypes.TryRemove(latchId, out _);
        }
    }

    #endregion

    #region CyclicBarrier

    public static int CreateCyclicBarrier(int participantCount)
    {
        var id = Interlocked.Increment(ref _cyclicBarrierIdCounter);
        CyclicBarriers[id] = new ResourceWrapper<CyclicBarrierImpl>(new CyclicBarrierImpl(participantCount));
        ResourceTypes[id] = ResourceType.CyclicBarrier;
        return id;
    }

    public static void AwaitCyclicBarrier(int barrierId)
    {
        var wrapper = ValidateAndGetResource(barrierId, CyclicBarriers, "循环栅栏");
        wrapper.Resource.Await();
        wrapper.UpdateLastAccessTime();
    }

    public static bool AwaitCyclicBarrierTimeout(int barrierId, int timeoutMs)
    {
        var wrapper = ValidateAndGetResource(barrierId, CyclicBarriers, "循环栅栏");
        bool success = wrapper.Resource.Await(timeoutMs);
        wrapper.UpdateLastAccessTime();
        return success;
    }

    public static int GetCyclicBarrierParticipantCount(int barrierId)
    {
        var wrapper = ValidateAndGetResource(barrierId, CyclicBarriers, "循环栅栏");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.GetParticipantCount();
    }

    public static int GetCyclicBarrierWaitingCount(int barrierId)
    {
        var wrapper = ValidateAndGetResource(barrierId, CyclicBarriers, "循环栅栏");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.GetWaitingCount();
    }

    public static void DisposeCyclicBarrier(int barrierId)
    {
        if (CyclicBarriers.TryRemove(barrierId, out var wrapper))
        {
            wrapper.Resource.Dispose();
            ResourceTypes.TryRemove(barrierId, out _);
        }
    }

    #endregion

    #region CancellationTokenSource

    public static int CreateCancellationTokenSource()
    {
        var id = Interlocked.Increment(ref _cancellationTokenSourceIdCounter);
        CancellationTokenSources[id] = new ResourceWrapper<CancellationTokenSource>(new CancellationTokenSource());
        ResourceTypes[id] = ResourceType.CancellationTokenSource;
        return id;
    }

    public static void Cancel(int ctsId)
    {
        var wrapper = ValidateAndGetResource(ctsId, CancellationTokenSources, "取消令牌源");
        wrapper.UpdateLastAccessTime();
        wrapper.Resource.Cancel();
    }

    /// <summary>
    /// 读取取消令牌源对应的令牌，供异步流水线链接外部取消使用。
    /// </summary>
    public static CancellationToken GetCancellationToken(int ctsId)
    {
        var wrapper = ValidateAndGetResource(ctsId, CancellationTokenSources, "取消令牌源");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.Token;
    }

    public static void CancelAfter(int ctsId, int delayMs)
    {
        var wrapper = ValidateAndGetResource(ctsId, CancellationTokenSources, "取消令牌源");
        wrapper.UpdateLastAccessTime();
        wrapper.Resource.CancelAfter(delayMs);
    }

    public static void DisposeCancellationTokenSource(int ctsId)
    {
        if (CancellationTokenSources.TryRemove(ctsId, out var wrapper))
        {
            wrapper.Resource.Dispose();
            ResourceTypes.TryRemove(ctsId, out _);
        }
    }

    #endregion

    #region Thread

    /// <summary>
    /// 分配一个新的单调递增线程 ID（不向全局静态字典登记，供由对象自身管理生命周期的托管线程使用）。
    /// </summary>
    public static int AllocateThreadId() => Interlocked.Increment(ref _threadIdCounter);

    /// <summary>
    /// 创建线程（裸 ID 路径：向静态资源表登记，适用于 <c>OpCode.ThreadCreate</c> 等按整型 ID 索引的调用方）。
    /// </summary>
    /// <param name="action">线程执行的动作</param>
    /// <returns>线程ID</returns>
    public static int CreateThread(Action action)
    {
        TryCleanupIdleCompletedThreads();
        var id = AllocateThreadId();
        var threadWrapper = new VMThreadWrapper(action);
        Threads[id] = new ResourceWrapper<VMThreadWrapper>(threadWrapper);
        ResourceTypes[id] = ResourceType.Thread;
        return id;
    }

    private static void TryCleanupIdleCompletedThreads()
    {
        if (Threads.Count < CompletedThreadCleanupThreshold)
        {
            return;
        }

        var nowTicks = DateTime.UtcNow.Ticks;
        var lastTicks = Volatile.Read(ref _lastCompletedThreadCleanupTicks);
        if (nowTicks - lastTicks < CompletedThreadCleanupIntervalTicks)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _lastCompletedThreadCleanupTicks, nowTicks, lastTicks) != lastTicks)
        {
            return;
        }

        foreach (var (id, wrapper) in Threads)
        {
            if (wrapper.Resource.IsCompleted && wrapper.IsIdle)
            {
                DisposeThread(id);
            }
        }
    }

    /// <summary>
    /// 启动线程
    /// </summary>
    /// <param name="threadId">线程ID</param>
    public static void StartThread(int threadId)
    {
        var wrapper = ValidateAndGetResource(threadId, Threads, "Thread");
        wrapper.UpdateLastAccessTime();
        wrapper.Resource.Start();
    }

    /// <summary>
    /// 等待线程完成并获取结果
    /// </summary>
    /// <param name="threadId">线程ID</param>
    /// <returns>线程执行结果</returns>
    public static object? JoinThread(int threadId)
    {
        var wrapper = ValidateAndGetResource(threadId, Threads, "Thread");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.Join();
    }

    /// <summary>
    /// 检查线程是否存活
    /// </summary>
    /// <param name="threadId">线程ID</param>
    /// <returns>线程是否存活</returns>
    public static bool IsThreadAlive(int threadId)
    {
        var wrapper = ValidateAndGetResource(threadId, Threads, "Thread");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.IsAlive;
    }

    /// <summary>
    /// 设置线程执行结果
    /// </summary>
    /// <param name="threadId">线程ID</param>
    /// <param name="result">执行结果</param>
    public static void SetThreadResult(int threadId, object? result)
    {
        var wrapper = ValidateAndGetResource(threadId, Threads, "Thread");
        wrapper.Resource.SetResult(result);
    }

    public static void SetThreadException(int threadId, Exception exception)
    {
        var wrapper = ValidateAndGetResource(threadId, Threads, "Thread");
        wrapper.Resource.SetException(exception);
    }

    /// <summary>
    /// 请求取消线程（协作式：只对尚未启动的线程生效）。
    /// </summary>
    /// <param name="threadId">线程ID</param>
    public static void CancelThread(int threadId)
    {
        var wrapper = ValidateAndGetResource(threadId, Threads, "Thread");
        wrapper.UpdateLastAccessTime();
        wrapper.Resource.RequestCancel();
    }

    /// <summary>
    /// 等待线程完成，返回是否在超时前完成。
    /// </summary>
    /// <param name="threadId">线程ID</param>
    /// <param name="millisecondsTimeout">超时毫秒数</param>
    public static bool WaitThreadCompletion(int threadId, int millisecondsTimeout)
    {
        var wrapper = ValidateAndGetResource(threadId, Threads, "Thread");
        wrapper.UpdateLastAccessTime();
        return wrapper.Resource.WaitCompletion(millisecondsTimeout);
    }

    /// <summary>
    /// 记录 <c>spawn</c> 线程的函数与参数，供 <c>Retry</c> 重新执行。
    /// </summary>
    /// <remarks>
    /// VM 的线程对象只保存线程 id，重新执行需要原始函数对象与参数，
    /// 因此创建线程时把负载登记在这里。
    /// </remarks>
    public static void RegisterThreadPayload(int threadId, object? funcObject, object?[] arguments)
    {
        ThreadPayloads[threadId] = (funcObject, arguments);
    }

    /// <summary>
    /// 取出 <see cref="RegisterThreadPayload"/> 记录的线程负载。
    /// </summary>
    public static bool TryGetThreadPayload(int threadId, out object? funcObject, out object?[] arguments)
    {
        if (ThreadPayloads.TryGetValue(threadId, out var payload))
        {
            funcObject = payload.FuncObject;
            arguments = payload.Arguments;
            return true;
        }

        funcObject = null;
        arguments = [];
        return false;
    }

    /// <summary>
    /// 释放线程资源
    /// </summary>
    /// <param name="threadId">线程ID</param>
    public static void DisposeThread(int threadId)
    {
        ThreadPayloads.TryRemove(threadId, out _);

        if (Threads.TryRemove(threadId, out var wrapper))
        {
            wrapper.Resource.Dispose();
            ResourceTypes.TryRemove(threadId, out _);
        }
    }

    #endregion

    #region 统一Dispose接口（用于using语句）

    /// <summary>
    /// 尝试释放指定ID的资源（using语句支持）
    /// </summary>
    public static void TryDispose(int id)
    {
        if (ResourceTypes.TryGetValue(id, out var type))
        {
            switch (type)
            {
                case ResourceType.Mutex:
                    DisposeMutex(id);
                    break;
                case ResourceType.Semaphore:
                    DisposeSemaphore(id);
                    break;
                case ResourceType.AtomicInt:
                    DisposeAtomicInt(id);
                    break;
                case ResourceType.Channel:
                    DisposeChannel(id);
                    break;
                case ResourceType.ReadWriteLock:
                    DisposeReadWriteLock(id);
                    break;
                case ResourceType.CountDownLatch:
                    DisposeCountDownLatch(id);
                    break;
                case ResourceType.CyclicBarrier:
                    DisposeCyclicBarrier(id);
                    break;
                case ResourceType.CancellationTokenSource:
                    DisposeCancellationTokenSource(id);
                    break;
                case ResourceType.Thread:
                    DisposeThread(id);
                    break;
            }
        }
    }

    #endregion

    #region 资源清理

    /// <summary>
    /// 获取当前活动并发资源的只读快照（无副作用，用于监控与长时稳定性验收）。
    /// </summary>
    public static ResourceSnapshot GetActiveResourceSnapshot() => new(
        Threads: Threads.Count,
        ThreadPayloads: ThreadPayloads.Count,
        Channels: Channels.Count,
        AtomicInts: AtomicInts.Count,
        Mutexes: Mutexes.Count,
        Semaphores: Semaphores.Count,
        ReadWriteLocks: ReadWriteLocks.Count,
        CountDownLatches: CountDownLatches.Count,
        CyclicBarriers: CyclicBarriers.Count,
        CancellationTokenSources: CancellationTokenSources.Count,
        TotalTrackedResources: ResourceTypes.Count);

    /// <summary>
    /// 关闭并清理所有资源
    /// </summary>
    public static void Shutdown()
    {
        // 清理所有 Mutex
        foreach (var (id, _) in Mutexes)
        {
            if (Mutexes.TryRemove(id, out var removedWrapper))
            {
                removedWrapper.Resource.Dispose();
            }
        }

        // 清理所有 Semaphore
        foreach (var (id, _) in Semaphores)
        {
            if (Semaphores.TryRemove(id, out var removedWrapper))
            {
                removedWrapper.Resource.Dispose();
            }
        }

        // 清理所有 AtomicInt
        AtomicInts.Clear();

        // 清理所有取消令牌源
        foreach (var (id, _) in CancellationTokenSources)
        {
            if (CancellationTokenSources.TryRemove(id, out var removedWrapper))
            {
                removedWrapper.Resource.Dispose();
            }
        }

        // 清理所有 Channel
        Channels.Clear();

        // 清理所有 ReadWriteLock
        foreach (var (id, _) in ReadWriteLocks)
        {
            if (ReadWriteLocks.TryRemove(id, out var removedWrapper))
            {
                removedWrapper.Resource.Dispose();
            }
        }

        // 清理所有 CountDownLatch
        foreach (var (id, _) in CountDownLatches)
        {
            if (CountDownLatches.TryRemove(id, out var removedWrapper))
            {
                removedWrapper.Resource.Dispose();
            }
        }

        // 清理所有 CyclicBarrier
        foreach (var (id, _) in CyclicBarriers)
        {
            if (CyclicBarriers.TryRemove(id, out var removedWrapper))
            {
                removedWrapper.Resource.Dispose();
            }
        }

        // 清理所有 Thread 与负载
        ThreadPayloads.Clear();
        foreach (var (id, _) in Threads)
        {
            if (Threads.TryRemove(id, out var removedWrapper))
            {
                removedWrapper.Resource.Dispose();
            }
        }

        // 清理资源类型映射
        ResourceTypes.Clear();
    }

    #endregion
}
