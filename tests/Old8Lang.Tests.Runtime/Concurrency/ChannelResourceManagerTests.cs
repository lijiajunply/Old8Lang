using Old8Lang.Concurrency;

// 本组用例用带超时的阻塞等待观察「发送/接收被阻塞」，属于测试手段而非生产异步路径。
#pragma warning disable VSTHRD002, xUnit1031

namespace Old8Lang.Tests.Runtime.Concurrency;

/// <summary>
/// ResourceManager Channel 的释放唤醒与阻塞发送语义回归测试。
/// </summary>
public class ChannelResourceManagerTests
{
    [Fact]
    public void DisposeChannel_PostDisposeOperations_ThrowArgumentException()
    {
        var id = ResourceManager.CreateChannel();
        ResourceManager.DisposeChannel(id);

        Assert.Throws<ArgumentException>(() => ResourceManager.SendChannel(id, 1));
        Assert.Throws<ArgumentException>(() => ResourceManager.TrySendChannel(id, 1, 0));
        Assert.Throws<ArgumentException>(() => ResourceManager.TryReceiveChannel(id, 0));
    }

    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void DisposeChannel_WakesBlockedReceiver_ReturnsClosed()
    {
        var id = ResourceManager.CreateChannel();
        var started = new ManualResetEventSlim(false);
        var outcome = new TaskCompletionSource<string>();
        var consumer = new Thread(() =>
        {
            try
            {
                started.Set();
                var r = ResourceManager.TryReceiveChannel(id, -1);
                outcome.TrySetResult(r.Success ? "value" : r.IsChannelClosed ? "closed" : "failed");
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                outcome.TrySetResult(ex.GetType().Name);
            }
        }) { IsBackground = true };

        consumer.Start();
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
        Thread.Sleep(50);
        ResourceManager.DisposeChannel(id);

        Assert.True(outcome.Task.Wait(TimeSpan.FromSeconds(5)), "阻塞的接收方未被 Dispose 唤醒");
        Assert.Equal("closed", outcome.Task.Result);
        Assert.True(consumer.Join(TimeSpan.FromSeconds(5)));
    }

    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void BoundedChannel_BlockedSend_WakesWhenConsumerReads()
    {
        var id = ResourceManager.CreateBoundedChannel(1);
        ResourceManager.SendChannel(id, 1L);

        var started = new ManualResetEventSlim(false);
        var sendResult = new TaskCompletionSource<bool>();
        var producer = new Thread(() =>
        {
            started.Set();
            try
            {
                sendResult.TrySetResult(ResourceManager.TrySendChannel(id, 2L, -1));
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                sendResult.TrySetException(ex);
            }
        }) { IsBackground = true };

        producer.Start();
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
        Thread.Sleep(100);
        Assert.False(sendResult.Task.IsCompleted, "容量已满时阻塞发送应等待消费者");

        var first = ResourceManager.TryReceiveChannel(id, 1000);
        Assert.True(first.Success);
        Assert.Equal(1L, Convert.ToInt64(first.Value));

        Assert.True(sendResult.Task.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(sendResult.Task.Result);
        Assert.Equal(2L, Convert.ToInt64(ResourceManager.TryReceiveChannel(id, 1000).Value));

        ResourceManager.DisposeChannel(id);
    }

    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void BoundedChannel_SendReceive_PreservesOrderWithBackpressure()
    {
        var id = ResourceManager.CreateBoundedChannel(4);
        var received = new List<long>();
        var consumer = new Thread(() =>
        {
            while (true)
            {
                var r = ResourceManager.TryReceiveChannel(id, -1);
                if (r.Success) received.Add(Convert.ToInt64(r.Value));
                else if (r.IsChannelClosed) break;
                else break;
            }
        }) { IsBackground = true };
        consumer.Start();

        for (var i = 0; i < 100; i++)
        {
            Assert.True(ResourceManager.TrySendChannel(id, (long)i, -1));
        }

        ResourceManager.CloseChannel(id);
        Assert.True(consumer.Join(TimeSpan.FromSeconds(10)));
        Assert.Equal(Enumerable.Range(0, 100).Select(v => (long)v), received);
        Assert.True(ResourceManager.TryReceiveChannel(id, 0).IsChannelClosed);

        ResourceManager.DisposeChannel(id);
    }
}
