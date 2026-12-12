using Old8Lang.InstanceMethods.Implementations.Dictionary;
using Old8Lang.InstanceMethods.Implementations.List;

namespace Old8Lang.Tests.Concurrency;

/// <summary>
/// 原生 List/Dictionary 写入（Add/Clear/RemoveAt/Insert/Remove/Pop/字典写入的 VM 分支）
/// 在并发下的完整性回归。
/// </summary>
[Collection("Sequential")]
public class NativeCollectionWriteTests
{
    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void ConcurrentAdd_DoesNotLoseWrites()
    {
        var list = new List<object?>();
        var add = new ListAddMethod();
        var threads = Enumerable.Range(0, 4)
            .Select(_ => new Thread(() =>
            {
                for (var i = 0; i < 2000; i++)
                {
                    add.ExecuteInVM(list, [i]);
                }
            }))
            .ToList();

        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join(TimeSpan.FromSeconds(30)));

        Assert.Equal(8000, list.Count);
    }

    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void ConcurrentClearAndAdd_ThenSequentialAdd_NoCorruption()
    {
        var list = new List<object?>();
        var add = new ListAddMethod();
        var clear = new ListClearMethod();
        var threads = new List<Thread>();

        for (var t = 0; t < 2; t++)
        {
            threads.Add(new Thread(() =>
            {
                for (var i = 0; i < 2000; i++)
                {
                    add.ExecuteInVM(list, [i]);
                }
            }));
            threads.Add(new Thread(() =>
            {
                for (var i = 0; i < 2000; i++)
                {
                    clear.ExecuteInVM(list, []);
                }
            }));
        }

        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join(TimeSpan.FromSeconds(30)));

        clear.ExecuteInVM(list, []);
        var adders = Enumerable.Range(0, 4)
            .Select(_ => new Thread(() =>
            {
                for (var i = 0; i < 500; i++)
                {
                    add.ExecuteInVM(list, [i]);
                }
            }))
            .ToList();
        adders.ForEach(t => t.Start());
        adders.ForEach(t => t.Join(TimeSpan.FromSeconds(30)));

        Assert.Equal(2000, list.Count);
    }

    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void ConcurrentRemoveAtAndAdd_ThenSequentialAdd_NoCorruption()
    {
        var list = new List<object?>();
        var add = new ListAddMethod();
        var removeAt = new ListRemoveAtMethod();
        for (var i = 0; i < 1000; i++)
        {
            list.Add(i);
        }

        var threads = new List<Thread>();
        for (var t = 0; t < 2; t++)
        {
            threads.Add(new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        removeAt.ExecuteInVM(list, [0]);
                    }
                    catch (Exception ex) when (ex is ArgumentOutOfRangeException or Old8Lang.Error.InvalidOperationError)
                    {
                        break;
                    }
                }
            }));
            threads.Add(new Thread(() =>
            {
                for (var i = 0; i < 2000; i++)
                {
                    add.ExecuteInVM(list, [i]);
                }
            }));
        }

        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join(TimeSpan.FromSeconds(30)));

        list.Clear();
        var adders = Enumerable.Range(0, 4)
            .Select(_ => new Thread(() =>
            {
                for (var i = 0; i < 500; i++)
                {
                    add.ExecuteInVM(list, [i]);
                }
            }))
            .ToList();
        adders.ForEach(t => t.Start());
        adders.ForEach(t => t.Join(TimeSpan.FromSeconds(30)));

        Assert.Equal(2000, list.Count);
    }

    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void ConcurrentInsertAndPop_ThenSequentialAdd_NoCorruption()
    {
        var list = new List<object?>();
        for (var i = 0; i < 1000; i++)
        {
            list.Add(i);
        }

        var insert = new ListInsertMethod();
        var pop = new ListPopMethod();
        var add = new ListAddMethod();
        var threads = new List<Thread>();

        for (var t = 0; t < 2; t++)
        {
            var id = t;
            threads.Add(new Thread(() =>
            {
                for (var i = 0; i < 500; i++)
                {
                    insert.ExecuteInVM(list, [0, 10_000 + id * 500 + i]);
                }
            }));
            threads.Add(new Thread(() =>
            {
                for (var i = 0; i < 250; i++)
                {
                    pop.ExecuteInVM(list, []);
                }
            }));
        }

        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join(TimeSpan.FromSeconds(30)));

        Assert.Equal(1500, list.Count);

        list.Clear();
        var adders = Enumerable.Range(0, 4)
            .Select(_ => new Thread(() =>
            {
                for (var i = 0; i < 500; i++)
                {
                    add.ExecuteInVM(list, [i]);
                }
            }))
            .ToList();
        adders.ForEach(t => t.Start());
        adders.ForEach(t => t.Join(TimeSpan.FromSeconds(30)));

        Assert.Equal(2000, list.Count);
    }

    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void ConcurrentRemoveAndAdd_ThenSequentialAdd_NoCorruption()
    {
        var list = new List<object?>();
        for (var i = 0; i < 1000; i++)
        {
            list.Add(i);
        }

        var remove = new ListRemoveMethod();
        var add = new ListAddMethod();
        var threads = new List<Thread>();

        for (var t = 0; t < 2; t++)
        {
            var id = t;
            threads.Add(new Thread(() =>
            {
                for (var i = 0; i < 500; i++)
                {
                    remove.ExecuteInVM(list, [id * 500 + i]);
                }
            }));
            threads.Add(new Thread(() =>
            {
                for (var i = 0; i < 250; i++)
                {
                    add.ExecuteInVM(list, [10_000 + id * 250 + i]);
                }
            }));
        }

        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join(TimeSpan.FromSeconds(30)));

        Assert.Equal(500, list.Count);

        list.Clear();
        var adders = Enumerable.Range(0, 4)
            .Select(_ => new Thread(() =>
            {
                for (var i = 0; i < 500; i++)
                {
                    add.ExecuteInVM(list, [i]);
                }
            }))
            .ToList();
        adders.ForEach(t => t.Start());
        adders.ForEach(t => t.Join(TimeSpan.FromSeconds(30)));

        Assert.Equal(2000, list.Count);
    }

    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void ConcurrentAddList_DoesNotLoseWrites()
    {
        var list = new List<object?>();
        var addList = new ListAddListMethod();
        var threads = Enumerable.Range(0, 4)
            .Select(t => new Thread(() =>
            {
                var chunk = Enumerable.Range(t * 250, 250).Cast<object?>().ToList();
                addList.ExecuteInVM(list, [chunk]);
            }))
            .ToList();

        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join(TimeSpan.FromSeconds(30)));

        Assert.Equal(1000, list.Count);
        Assert.Equal(Enumerable.Range(0, 1000), list.Cast<int>().OrderBy(v => v));
    }

    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void ConcurrentDictionaryWrites_ThenSequentialAdd_NoCorruption()
    {
        var dict = new Dictionary<object, object>();
        for (var i = 0; i < 1000; i++)
        {
            dict[i] = i;
        }

        var add = new DictAddMethod();
        var remove = new DictRemoveMethod();
        var update = new DictUpdateMethod();
        var threads = new List<Thread>();

        for (var t = 0; t < 2; t++)
        {
            var id = t;
            threads.Add(new Thread(() =>
            {
                for (var i = 0; i < 500; i++)
                {
                    remove.ExecuteInVM(dict, [id * 500 + i]);
                }
            }));
            threads.Add(new Thread(() =>
            {
                for (var i = 0; i < 500; i++)
                {
                    add.ExecuteInVM(dict, [10_000 + id * 500 + i, i]);
                }
            }));
            threads.Add(new Thread(() =>
            {
                for (var i = 0; i < 500; i++)
                {
                    update.ExecuteInVM(dict, [10_000 + id * 500 + i, -i]);
                }
            }));
        }

        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join(TimeSpan.FromSeconds(30)));

        Assert.Equal(1000, dict.Count);
        Assert.True(dict.ContainsKey(10_517));

        dict.Clear();
        var adders = Enumerable.Range(0, 4)
            .Select(t => new Thread(() =>
            {
                for (var i = 0; i < 500; i++)
                {
                    add.ExecuteInVM(dict, [t * 1000 + i, i]);
                }
            }))
            .ToList();
        adders.ForEach(t => t.Start());
        adders.ForEach(t => t.Join(TimeSpan.FromSeconds(30)));

        Assert.Equal(2000, dict.Count);
    }
}
