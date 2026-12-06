using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Tests.Concurrency;

/// <summary>
/// IL 桥接慢路径（快照 → 执行 → 整表 SyncBack）在并发调用下不丢写。
/// </summary>
[Collection("Sequential")]
public class IlNativeCollectionBridgeConcurrencyTests
{
    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void DictionaryAddThroughBridge_Concurrent_DoesNotLoseWrites()
    {
        var dict = new Dictionary<object, object>();
        var threads = Enumerable.Range(0, 4)
            .Select(t => new Thread(() =>
            {
                for (var i = 0; i < 250; i++)
                {
                    var key = t * 1000 + i;
                    IlNativeCollectionBridge.Invoke(dict, "Add", [key, key], methodType: null);
                }
            }))
            .ToList();

        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join(TimeSpan.FromSeconds(60)));

        Assert.Equal(1000, dict.Count);
        Assert.Equal(1017, dict[1017]);
    }

    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void ListInsertThroughBridge_Concurrent_DoesNotLoseWrites()
    {
        var list = new List<object?>();
        var threads = Enumerable.Range(0, 4)
            .Select(t => new Thread(() =>
            {
                for (var i = 0; i < 250; i++)
                {
                    IlNativeCollectionBridge.Invoke(list, "Insert", [0, t * 250 + i], methodType: null);
                }
            }))
            .ToList();

        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join(TimeSpan.FromSeconds(60)));

        Assert.Equal(1000, list.Count);
        Assert.Equal(Enumerable.Range(0, 1000), list.Cast<int>().OrderBy(v => v));
    }
}
