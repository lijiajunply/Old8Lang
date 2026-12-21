using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Implementations;
using Old8Lang.Runtime;

namespace Old8Lang.Tests.Runtime.Values;

public class CapacityListRuntimeTests
{
    [Fact]
    public void CreateReserved_ImmediateCapacity_CountZero()
    {
        var list = CapacityListRuntime.CreateReserved(1000);
        Assert.Empty(list.Values);
        Assert.Equal(1000, list.Values.Capacity);

        list.Values.Add(IntLangValue.Create(1));
        Assert.Equal(1000, list.Values.Capacity);
    }

    [Fact]
    public void CreateReserved_Zero_DoesNotAllocate()
    {
        var list = CapacityListRuntime.CreateReserved(0);
        Assert.Empty(list.Values);
        Assert.Equal(0, list.Values.Capacity);
    }

    [Fact]
    public void CreateNativeReserved_ImmediateCapacity()
    {
        var list = CapacityListRuntime.CreateNativeReserved(64);
        Assert.Empty(list);
        Assert.Equal(64, list.Capacity);
    }

    [Fact]
    public void CreateHinted_NoElementArrayAtCreation()
    {
        var list = CapacityListRuntime.CreateHinted(1000000, 4);
        Assert.Empty(list.Values);
        Assert.Equal(0, list.Values.Capacity);
    }

    [Fact]
    public void HintedGrowth_FirstAllocationUsesMin_ThenProgressiveGrowth()
    {
        var list = CapacityListRuntime.CreateHinted(1000000, 4);
        var values = list.Values;

        CapacityListRuntime.EnsureBeforeAdd(values, 1);
        values.Add(IntLangValue.Create(0));
        Assert.Equal(4, values.Capacity);

        while (values.Count < 4)
        {
            CapacityListRuntime.EnsureBeforeAdd(values, 1);
            values.Add(IntLangValue.Create(values.Count));
        }

        Assert.Equal(4, values.Capacity);

        CapacityListRuntime.EnsureBeforeAdd(values, 1);
        values.Add(IntLangValue.Create(4));
        Assert.Equal(16, values.Capacity);

        while (values.Count < 16)
        {
            CapacityListRuntime.EnsureBeforeAdd(values, 1);
            values.Add(IntLangValue.Create(values.Count));
        }

        Assert.Equal(16, values.Capacity);

        CapacityListRuntime.EnsureBeforeAdd(values, 1);
        values.Add(IntLangValue.Create(16));
        Assert.Equal(64, values.Capacity);
    }

    [Fact]
    public void HintedGrowth_ExpectedSmallerThanBaseGrowth_UsesBaseGrowth()
    {
        var list = CapacityListRuntime.CreateHinted(4, 2);
        var values = list.Values;

        CapacityListRuntime.EnsureBeforeAdd(values, 1);
        values.Add(IntLangValue.Create(0));
        Assert.Equal(2, values.Capacity);

        CapacityListRuntime.EnsureBeforeAdd(values, 1);
        values.Add(IntLangValue.Create(1));
        Assert.Equal(2, values.Capacity);

        CapacityListRuntime.EnsureBeforeAdd(values, 1);
        values.Add(IntLangValue.Create(2));
        Assert.Equal(4, values.Capacity);
    }

    [Fact]
    public void HintedGrowth_ExpectedZeroMinZero_StillGrows()
    {
        var list = CapacityListRuntime.CreateHinted(0, 0);
        var values = list.Values;

        CapacityListRuntime.EnsureBeforeAdd(values, 1);
        values.Add(IntLangValue.Create(0));
        Assert.Equal(1, values.Capacity);

        while (values.Count < 8)
        {
            CapacityListRuntime.EnsureBeforeAdd(values, 1);
            values.Add(IntLangValue.Create(values.Count));
        }

        Assert.Equal(8, values.Count);
        Assert.True(values.Capacity >= values.Count);
    }

    [Fact]
    public void EnsureBeforeAdd_NoHint_DoesNotChangeCapacity()
    {
        var list = new List<object?> { 1 };
        var capacity = list.Capacity;
        CapacityListRuntime.EnsureBeforeAdd(list, 100);
        Assert.Equal(capacity, list.Capacity);
    }

    [Fact]
    public void EnsureBeforeAdd_BatchRespectsHint()
    {
        var list = CapacityListRuntime.CreateNativeHinted(4, 2);
        Assert.Equal(0, list.Capacity);

        CapacityListRuntime.EnsureBeforeAdd(list, 3);
        list.AddRange([1, 2, 3]);
        Assert.True(list.Capacity >= 3);
        Assert.Equal(3, list.Count);
    }

    [Fact]
    public void InsertRespectsHint()
    {
        var list = CapacityListRuntime.CreateNativeHinted(1000000, 4);
        list.Add(1);
        Assert.Equal(4, list.Capacity);

        CapacityListRuntime.EnsureBeforeAdd(list, 1);
        list.Insert(0, 0);
        Assert.Equal(2, list.Count);
        Assert.Equal(0, list[0]);
        Assert.Equal(4, list.Capacity);
    }

    [Fact]
    public void ListWithCapacityFunction_Build_AcceptsLongWithinCapacity()
    {
        var list = ListWithCapacityFunction.Build(16L);
        Assert.Empty(list);
        Assert.Equal(16, list.Capacity);
    }

    [Fact]
    public void ListWithCapacityFunction_Build_RejectsOutOfRangeLong()
    {
        Assert.Throws<ArgumentError>(() => ListWithCapacityFunction.Build((long)int.MaxValue + 1));
        Assert.Throws<ArgumentError>(() => ListWithCapacityFunction.Build(-1L));
    }

    [Fact]
    public void SetSlice_RespectsHint()
    {
        var list = CapacityListRuntime.CreateHinted(1000, 4);
        var values = list.Values;
        CapacityListRuntime.EnsureBeforeAdd(values, 1);
        values.Add(IntLangValue.Create(1));
        CapacityListRuntime.EnsureBeforeAdd(values, 1);
        values.Add(IntLangValue.Create(2));

        list.SetSlice(1, 1, Enumerable.Range(0, 8).Select(v => IntLangValue.Create(v)).ToList());

        Assert.Equal(10, values.Count);
        Assert.True(values.Capacity >= 10,
            $"切片插入后应至少保留 10 个位置，实际 {values.Capacity}");
    }
}
