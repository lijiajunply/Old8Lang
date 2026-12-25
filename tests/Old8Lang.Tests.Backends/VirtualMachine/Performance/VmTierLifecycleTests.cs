using System.Runtime.CompilerServices;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.VM;
using Old8Lang.Tests.Backends.VirtualMachine.Optimization;

namespace Old8Lang.Tests.Backends.VirtualMachine.Performance;

/// <summary>分层状态随虚拟机释放，且热执行不因采集热度产生逐调用分配。</summary>
[Collection("Sequential")]
[Trait("Category", "Performance")]
public class VmTierLifecycleTests
{
    private const string Code = """
        class Box {
            public v:int <- 0
            public func add(d:int):int { this.v <- this.v + d; return this.v }
        }
        func work(b:Box, n:int):int {
            i:int <- 0
            while i < n { b.add(1); i <- i + 1 }
            return b.v
        }
        func run(n:int):int { return work(Box(), n) }
        result <- run(3)
        """;

    [Fact]
    public void SharedBytecode_DoesNotRetainDiscardedAdaptiveVms()
    {
        var file = VmTieringHarness.Compile(Code);
        var policy = VmTieringHarness.Adaptive(2) with { ProfileCallSites = true };
        var vms = RunBatch(file, policy, 40);

        // 覆盖指令上仍指向最后一个实例的单槽缓存。
        Assert.Single(RunBatch(file, policy, 1));
        for (var pass = 0; pass < 4; pass++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }

        Assert.Equal(0, vms.Count(static vm => vm.IsAlive));
        Assert.Equal(8, VmTieringHarness.Start(file, policy).Call(file, "run", 8));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HeatCollection_AddsNoAllocationPerCall(bool observeOnly)
    {
        var file = VmTieringHarness.Compile(Code);
        var policy = observeOnly
            ? VmTieringHarness.Adaptive(2, 8) with { ObserveOnly = true }
            : VmTieringHarness.Adaptive(int.MaxValue);
        var reference = AllocatedPerCall(file, VmJitPolicy.Off);
        Assert.Equal(reference, AllocatedPerCall(file, policy));
    }

    private static long AllocatedPerCall(BytecodeFile file, VmJitPolicy policy)
    {
        const int calls = 200;
        var vm = VmTieringHarness.Start(file, policy);
        for (var i = 0; i < calls; i++)
        {
            vm.Call(file, "run", 5);
        }

        // 取多批最小值，排除池扩容与首次惰性初始化。
        return Enumerable.Range(0, 5).Min(_ =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < calls; i++)
            {
                vm.Call(file, "run", 5);
            }

            return (GC.GetAllocatedBytesForCurrentThread() - before) / calls;
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> RunBatch(BytecodeFile file, VmJitPolicy policy, int count)
    {
        var result = new List<WeakReference>(count);
        for (var i = 0; i < count; i++)
        {
            var vm = VmTieringHarness.Start(file, policy);
            for (var call = 0; call < 5; call++)
            {
                Assert.Equal(4, vm.Call(file, "run", 4));
            }

            Assert.True(vm.GetJitSnapshot().DelegateExecutions > 0);
            result.Add(new WeakReference(vm));
        }

        return result;
    }
}
