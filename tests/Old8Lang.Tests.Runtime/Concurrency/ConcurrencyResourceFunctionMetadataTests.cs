using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.GlobalFunctions.Implementations.Concurrency;

namespace Old8Lang.Tests.Concurrency;

/// <summary>
/// 并发资源全局函数的注册契约：名称、参数名、数量与声明返回类型。
/// </summary>
[Collection("Sequential")]
public class ConcurrencyResourceFunctionMetadataTests
{
    public static TheoryData<BaseGlobalFunction, string, string[], int, int, Type, bool> Functions => new()
    {
        { new MutexCreateFunction(), "MutexCreate", [], 0, 0, typeof(int), false },
        { new MutexLockFunction(), "MutexLock", ["mutexId"], 1, 1, typeof(void), true },
        { new MutexTryLockFunction(), "MutexTryLock", ["mutexId", "timeoutMs"], 2, 2, typeof(bool), false },
        { new MutexUnlockFunction(), "MutexUnlock", ["mutexId"], 1, 1, typeof(void), true },
        { new MutexDisposeFunction(), "MutexDispose", ["mutexId"], 1, 1, typeof(void), true },

        { new SemaphoreCreateFunction(), "SemaphoreCreate", ["initialCount", "maxCount"], 2, 2, typeof(int), false },
        { new SemaphoreAcquireFunction(), "SemaphoreAcquire", ["semaphoreId"], 1, 1, typeof(void), true },
        { new SemaphoreTryAcquireFunction(), "SemaphoreTryAcquire", ["semaphoreId", "timeoutMs"], 2, 2, typeof(bool), false },
        { new SemaphoreReleaseFunction(), "SemaphoreRelease", ["semaphoreId"], 1, 1, typeof(void), true },
        { new SemaphoreDisposeFunction(), "SemaphoreDispose", ["semaphoreId"], 1, 1, typeof(void), true },

        { new ReadWriteLockCreateFunction(), "ReadWriteLockCreate", [], 0, 0, typeof(int), false },
        { new ReadLockAcquireFunction(), "ReadLockAcquire", ["lockId"], 1, 1, typeof(void), true },
        { new ReadLockReleaseFunction(), "ReadLockRelease", ["lockId"], 1, 1, typeof(void), true },
        { new WriteLockAcquireFunction(), "WriteLockAcquire", ["lockId"], 1, 1, typeof(void), true },
        { new WriteLockReleaseFunction(), "WriteLockRelease", ["lockId"], 1, 1, typeof(void), true },
        { new ReadLockTryAcquireFunction(), "ReadLockTryAcquire", ["lockId", "timeoutMs"], 2, 2, typeof(bool), false },
        { new WriteLockTryAcquireFunction(), "WriteLockTryAcquire", ["lockId", "timeoutMs"], 2, 2, typeof(bool), false },
        { new ReadWriteLockDisposeFunction(), "ReadWriteLockDispose", ["lockId"], 1, 1, typeof(void), true },

        { new CountDownLatchCreateFunction(), "CountDownLatchCreate", ["count"], 1, 1, typeof(int), false },
        { new CountDownLatchCountDownFunction(), "CountDownLatchCountDown", ["latchId"], 1, 1, typeof(void), true },
        { new CountDownLatchWaitFunction(), "CountDownLatchWait", ["latchId"], 1, 1, typeof(void), true },
        { new CountDownLatchWaitTimeoutFunction(), "CountDownLatchWaitTimeout", ["latchId", "timeoutMs"], 2, 2, typeof(bool), false },
        { new CountDownLatchGetCountFunction(), "CountDownLatchGetCount", ["latchId"], 1, 1, typeof(int), false },
        { new CountDownLatchDisposeFunction(), "CountDownLatchDispose", ["latchId"], 1, 1, typeof(void), true },

        { new CyclicBarrierCreateFunction(), "CyclicBarrierCreate", ["participantCount"], 1, 1, typeof(int), false },
        { new CyclicBarrierAwaitFunction(), "CyclicBarrierAwait", ["barrierId"], 1, 1, typeof(void), true },
        { new CyclicBarrierAwaitTimeoutFunction(), "CyclicBarrierAwaitTimeout", ["barrierId", "timeoutMs"], 2, 2, typeof(bool), false },
        { new CyclicBarrierGetParticipantCountFunction(), "CyclicBarrierGetParticipantCount", ["barrierId"], 1, 1, typeof(int), false },
        { new CyclicBarrierGetWaitingCountFunction(), "CyclicBarrierGetWaitingCount", ["barrierId"], 1, 1, typeof(int), false },
        { new CyclicBarrierDisposeFunction(), "CyclicBarrierDispose", ["barrierId"], 1, 1, typeof(void), true },

        { new CreateCancellationTokenSourceFunction(), "CreateCancellationTokenSource", [], 0, 0, typeof(int), false },
        { new CancelFunction(), "Cancel", ["ctsId"], 1, 1, typeof(void), true },
        { new CancelAfterFunction(), "CancelAfter", ["ctsId", "delayMs"], 2, 2, typeof(void), true },
        { new DisposeCancellationTokenSourceFunction(), "DisposeCancellationTokenSource", ["ctsId"], 1, 1, typeof(void), true },

        { new ChannelCreateFunction(), "ChannelCreate", [], 0, 0, typeof(int), false },
        { new ChannelCreateBoundedFunction(), "ChannelCreateBounded", ["capacity"], 1, 1, typeof(int), false },
        { new ChannelCloseFunction(), "ChannelClose", ["channelId"], 1, 1, typeof(void), true },
        { new ChannelDisposeFunction(), "ChannelDispose", ["channelId"], 1, 1, typeof(void), true }
    };

    [Theory]
    [MemberData(nameof(Functions))]
    public void Metadata_MatchesContract(
        BaseGlobalFunction function,
        string name,
        string[] parameterNames,
        int min,
        int max,
        Type returnType,
        bool returnsVoid)
    {
        Assert.Equal(name, Assert.Single(function.Names));
        Assert.Equal(parameterNames, function.ParameterNames!);
        Assert.Equal(min, function.MinParameterCount);
        Assert.Equal(max, function.MaxParameterCount);
        Assert.Equal(returnType == typeof(void) ? typeof(VoidLangValue) : returnType, function.GetReturnType([], null!));
        Assert.Equal(returnsVoid, function.ReturnsVoid);
    }
}