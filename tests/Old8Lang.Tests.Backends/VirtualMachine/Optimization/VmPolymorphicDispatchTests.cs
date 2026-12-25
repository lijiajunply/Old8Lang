using Old8Lang.Bytecode;
using Old8Lang.Bytecode.VM;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

/// <summary>编译代码中方法调用点随接收者类型数变化的分派走向。</summary>
public class VmPolymorphicDispatchTests
{
    private const int WarmCalls = 240;
    private const int MeasuredCalls = 480;

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(4, 0)]
    [InlineData(5, 1)]
    [InlineData(8, 4)]
    [InlineData(16, 12)]
    public void FourSlotCache_RoutesOnlyOverflowTypesToFullDispatch(int types, int overflowTypes)
    {
        var file = Compile(types);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(2) with { ProfileCallSites = true });
        // 前两次调用完成 drive 与各 score 的晋级和缓存填充。
        Assert.Equal(Expected(types, WarmCalls), vm.Call(file, "drive", WarmCalls));
        Assert.Equal(Expected(types, WarmCalls), vm.Call(file, "drive", WarmCalls));
        var site = Assert.Single(vm.GetJitSnapshot().CallSites, static site => site.Method == "score");
        var (hits, misses) = (site[MethodDispatchOutcome.CompiledTarget], site[MethodDispatchOutcome.CacheMiss]);

        Assert.Equal(Expected(types, MeasuredCalls), vm.Call(file, "drive", MeasuredCalls));
        var overflowCalls = MeasuredCalls / types * overflowTypes;
        Assert.Equal(overflowCalls, site[MethodDispatchOutcome.CacheMiss] - misses);
        Assert.Equal(MeasuredCalls - overflowCalls, site[MethodDispatchOutcome.CompiledTarget] - hits);
        Assert.Equal(0, site[MethodDispatchOutcome.UnsupportedShape]);
        Assert.Equal(types > 4, site.IsMegamorphic);
        Assert.Equal(Math.Min(types, 4), site.TrackedTypes);
    }

    [Fact]
    public void GuardedInline_FailureUsesOrdinaryDispatchForThatCallOnly()
    {
        var file = VmTieringHarness.Compile("""
            class A { public func score(x:int):int { return x } }
            class B { public func score(x:int):int { return x + 10 } }
            func pick(flag:int):int {
                target <- A()
                while flag == 1 { target <- B(); flag <- 2 }
                return target.score(1)
            }
            result <- 0
            """);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(2) with { ProfileCallSites = true });
        int[] flags = [0, 0, 1, 0, 1, 0];
        Assert.Equal([1, 1, 11, 1, 11, 1], flags.Select(flag => Convert.ToInt32(vm.Call(file, "pick", flag))));

        var guarded = vm.GetJitSnapshot().CallSites.Where(static site => site.HasGuardedInline).ToArray();
        Assert.All(guarded, site => Assert.Equal(1, site.TrackedTypes));
        Assert.True(guarded.Length <= 1);
    }

    [Fact]
    public void CallSiteTable_IsBoundedAndOffByDefault()
    {
        var file = Compile(2);
        var limited = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(1) with
        {
            ProfileCallSites = true,
            MaxTrackedCallSites = 0
        });
        limited.Call(file, "drive", 10);
        Assert.Empty(limited.GetJitSnapshot().CallSites);
        Assert.True(limited.GetJitSnapshot().DroppedCallSiteRecords > 0);

        var silent = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(1));
        silent.Call(file, "drive", 10);
        Assert.Empty(silent.GetJitSnapshot().CallSites);
        Assert.Equal(0, silent.GetJitSnapshot().DroppedCallSiteRecords);
    }

    [Fact]
    public void EagerVm_IgnoresProfilingSoSharedDelegatesStayClean()
    {
        var file = Compile(2);
        var vm = VmTieringHarness.Start(file, VmJitPolicy.Eager with { ProfileCallSites = true });
        Assert.Equal(Expected(2, 10), vm.Call(file, "drive", 10));
        Assert.True(vm.GetJitSnapshot().DelegateExecutions > 0);
        Assert.Empty(vm.GetJitSnapshot().CallSites);
        Assert.Equal(0, vm.GetJitSnapshot().DroppedCallSiteRecords);
    }

    private static BytecodeFile Compile(int types) => VmTieringHarness.Compile($$"""
        {{string.Join('\n', Enumerable.Range(0, types).Select(static k =>
            $"class K{k} {{ public func score(x:int):int {{ return x + {k} }} }}"))}}
        items:list <- { {{string.Join(", ", Enumerable.Range(0, types).Select(static k => $"K{k}()"))}} }
        func drive(n:int):int {
            sum:int <- 0
            i:int <- 0
            while i < n {
                target <- items[i % {{types}}]
                sum <- sum + target.score(i)
                i <- i + 1
            }
            return sum
        }
        result <- 0
        """);

    private static int Expected(int types, int calls) => Enumerable.Range(0, calls).Sum(i => i + i % types);
}
