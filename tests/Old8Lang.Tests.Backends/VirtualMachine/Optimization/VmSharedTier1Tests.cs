using System.Runtime.CompilerServices;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.VM;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

/// <summary>跨虚拟机复用 Tier 1 委托：命中、失效、隔离、并发发布、容量与回收。</summary>
public class VmSharedTier1Tests
{
    private const string Code = """
        class Box {
            public v:int <- 0
            public func add(d:int):int { this.v <- this.v + d; return this.v }
        }
        base <- 1
        func setBase(v:int):int { base <- v; return base }
        func leaf(x:int):int { return x + 1 }
        func leafNew(x:int):int { return x + 100 }
        func inlined(n:int):int { return leaf(n) + leaf(n) }
        func fact(n:int):int { if n < 2 { return 1 } return n * fact(n - 1) }
        func run(n:int):int { return fact(n) + base }
        func boxed(n:int):int {
            b <- Box()
            i:int <- 0
            while i < n { b.add(1); i <- i + 1 }
            return b.v
        }
        func fail(n:int):int { return n % 0 }
        func loop(n:int):int {
            sum:int <- 0
            i:int <- 0
            while i < n { sum <- sum + i; i <- i + 1 }
            return sum
        }
        result <- 0
        """;
    private static readonly string[] candidateNames = [ "leaf", "leafNew", "run" ];

    private static VmJitPolicy Shared(int entries, int backEdges = 0) =>
        VmTieringHarness.Adaptive(entries, backEdges) with { ShareTier1 = true };

    private static VM Warm(BytecodeFile file, VmJitPolicy policy, string name, int argument)
    {
        var vm = VmTieringHarness.Start(file, policy);
        for (var i = 0; i < policy.EntryThreshold; i++)
        {
            vm.Call(file, name, argument);
        }

        Assert.Equal(FunctionTier.Tier1, vm.GetJitSnapshot().Find(name)!.Tier);
        return vm;
    }

    [Theory]
    [InlineData("leaf", 5, 6)]
    [InlineData("inlined", 5, 12)]
    [InlineData("run", 5, 121)]
    [InlineData("boxed", 7, 7)]
    public void SecondVm_AdoptsOnFirstEntryWithoutBuilding(string name, int argument, int expected)
    {
        var file = VmTieringHarness.Compile(Code);
        Warm(file, Shared(3), name, argument);

        var vm = VmTieringHarness.Start(file, Shared(3));
        Assert.Equal(expected, vm.Call(file, name, argument));
        var snapshot = vm.GetJitSnapshot();
        Assert.Equal(FunctionTier.Tier1, snapshot.Find(name)!.Tier);
        Assert.Equal(1, snapshot.Find(name)!.Entries);
        Assert.Equal(0, snapshot.CompileAttempts);
        Assert.True(snapshot.SharedAdoptions >= 1);
        Assert.True(snapshot.DelegateExecutions >= 1);
    }

    [Fact]
    public void SharingIsOptIn_AndIgnoredByInstanceBoundConfigurations()
    {
        var file = VmTieringHarness.Compile(Code);
        Warm(file, Shared(3), "leaf", 5);
        Assert.False(VmJitPolicy.Default.SharesTier1);
        Assert.False(VmJitPolicy.Adaptive.SharesTier1);
        foreach (var policy in new[]
                 {
                     VmTieringHarness.Adaptive(3), Shared(3) with { ObserveOnly = true },
                     Shared(3) with { Specialize = true }, Shared(3) with { ProfileCallSites = true }, Shared(4)
                 })
        {
            var vm = VmTieringHarness.Start(file, policy);
            Assert.Equal(6, vm.Call(file, "leaf", 5));
            Assert.Equal(0, vm.GetJitSnapshot().SharedAdoptions);
            Assert.Equal(0, vm.GetJitSnapshot().DelegateExecutions);
        }
    }

    [Fact]
    public void ColdScript_BuildsAndSharesNothing()
    {
        var file = VmTieringHarness.Compile(Code);
        for (var i = 0; i < 5; i++)
        {
            var vm = VmTieringHarness.Start(file, Shared(3, 100));
            Assert.Equal(45, vm.Call(file, "loop", 10));
            Assert.Equal(0, vm.GetJitSnapshot().CompileAttempts);
        }

        Assert.Equal(0, SharedTier1Cache.For(file).Count);
    }

    [Fact]
    public void SingleEntryLoop_SharesHeatThenDelegate()
    {
        var file = VmTieringHarness.Compile(Code);
        var policy = Shared(1_000, 50);
        int[] attempts = [0, 1, 0];
        int[] adoptions = [0, 0, 1];
        for (var i = 0; i < attempts.Length; i++)
        {
            var vm = VmTieringHarness.Start(file, policy);
            Assert.Equal(4_950, vm.Call(file, "loop", 100));
            Assert.Equal(attempts[i], vm.GetJitSnapshot().CompileAttempts);
            Assert.Equal(adoptions[i], vm.GetJitSnapshot().SharedAdoptions);
        }
    }

    [Fact]
    public void AdoptedDelegate_UsesOwnGlobalsAndOwnTargetTiers()
    {
        var file = VmTieringHarness.Compile(Code);
        var first = Warm(file, Shared(2), "run", 5);
        var second = VmTieringHarness.Start(file, Shared(2));
        first.Call(file, "setBase", 1_000);
        second.Call(file, "setBase", 2_000);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(1_120, first.Call(file, "run", 5));
            Assert.Equal(2_120, second.Call(file, "run", 5));
        }

        // 直调目标的进入次数只计入各自的虚拟机。
        var before = first.GetJitSnapshot().Find("fact")!.Entries;
        second.Call(file, "run", 5);
        Assert.Equal(before, first.GetJitSnapshot().Find("fact")!.Entries);
    }

    [Theory]
    [InlineData("leaf", 105)]
    [InlineData("inlined", 210)]
    public void ChangedRootOrInlinedDependency_IsNotAdopted(string name, int expected)
    {
        var file = VmTieringHarness.Compile(Code);
        var old = Warm(file, Shared(2), name, 5);
        file.Function("leaf").Instructions = [.. file.Function("leafNew").Instructions];

        var vm = VmTieringHarness.Start(file, Shared(2));
        Assert.Equal(expected, vm.Call(file, name, 5));
        Assert.Equal(0, vm.GetJitSnapshot().SharedAdoptions);
        Assert.Equal(expected, vm.Call(file, name, 5));
        Assert.Equal(FunctionTier.Tier1, vm.GetJitSnapshot().Find(name)!.Tier);
        Assert.Equal(0, vm.GetJitSnapshot().SharedAdoptions);

        // 已采用旧版本的虚拟机失效后改用新发布的版本，不再自行构建。
        var attempts = old.GetJitSnapshot().CompileAttempts;
        Assert.Equal(expected, old.Call(file, name, 5));
        Assert.Equal(1, old.GetJitSnapshot().SharedAdoptions);
        Assert.Equal(attempts, old.GetJitSnapshot().CompileAttempts);
    }

    [Fact]
    public void ReloadedBytecode_StartsCold()
    {
        var file = VmTieringHarness.Compile(Code);
        Warm(file, Shared(2), "leaf", 5);
        var reloaded = VmTieringHarness.RoundTrip(file);
        var vm = VmTieringHarness.Start(reloaded, Shared(2));
        Assert.Equal(6, vm.Call(reloaded, "leaf", 5));
        Assert.Equal(0, vm.GetJitSnapshot().DelegateExecutions);
    }

    [Fact]
    public void AdoptedDelegate_ReportsSameErrorAsBytecode()
    {
        var file = VmTieringHarness.Compile(Code);
        var policy = Shared(1);
        var expected = Error(VmTieringHarness.Start(file, VmJitPolicy.Off));
        Assert.Equal(expected, Error(VmTieringHarness.Start(file, policy)));
        var adopter = VmTieringHarness.Start(file, policy);
        Assert.Equal(expected, Error(adopter));
        Assert.Equal(0, adopter.GetJitSnapshot().CompileAttempts);
        Assert.Equal(FunctionTier.Tier1, adopter.GetJitSnapshot().Find("fail")!.Tier);

        string Error(VM vm)
        {
            var failure = Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() => vm.Call(file, "fail", 1));
            return $"{failure.GetType().Name}|{failure.Position}|{failure.OriginalMessage}";
        }
    }

    [Fact]
    public void FailedBuild_IsNotRepeatedByLaterVms()
    {
        var file = VmTieringHarness.Compile(Code);
        var policy = Shared(1_000, 50);
        VmTieringHarness.Start(file, policy).Call(file, "loop", 100);
        var failing = VmTieringHarness.Start(
            file, policy with { BeforeBuild = static _ => throw new InvalidOperationException("注入") });
        Assert.Equal(4_950, failing.Call(file, "loop", 100));
        Assert.Equal(1, failing.GetJitSnapshot().CompileAttempts);

        var later = VmTieringHarness.Start(file, policy);
        Assert.Equal(4_950, later.Call(file, "loop", 100));
        Assert.Equal(0, later.GetJitSnapshot().CompileAttempts);
    }

    /// <summary>方法调用的访问检查需要查询本文件之外的基类：结论取决于各虚拟机的类解析，不得发布。</summary>
    [Fact]
    public void ExternalBaseClass_IsNotShared()
    {
        var file = VmTieringHarness.Compile("""
            class Problem : RuntimeError {
                public size:int <- 3
                public func current():int { return this.size }
                public func grow(d:int):int { this.size <- this.size + d; return this.current() }
            }
            item <- Problem("x")
            result <- item.grow(1) + item.grow(1) + item.grow(1)
            """);
        var grow = file.Classes.Single(type => type.Name == "Problem").Methods
            .Single(method => method.Name == "grow").Function;
        for (var i = 0; i < 3; i++)
        {
            var vm = VmTieringHarness.Start(file, Shared(2));
            Assert.Equal(15, vm.GetGlobalVariable("result"));
            Assert.Equal(FunctionTier.Tier1, vm.GetJitSnapshot().Find(grow.Name)!.Tier);
        }

        // 每个实例都各自编译了 grow，缓存中留下的是不可共享标记。
        Assert.True(SharedTier1Cache.For(file).Count > 0);
        Assert.False(SharedTier1Cache.For(file).IsHot(new SharedTier1Key(grow, Shared(2))));
    }

    [Fact]
    public void Capacity_EvictsLeastRecentlyUsed()
    {
        var file = VmTieringHarness.Compile(Code);
        var cache = new SharedTier1Cache(2);
        SharedTier1Key[] keys =
            [.. candidateNames.Select(name => new SharedTier1Key(file.Function(name), Shared(1)))];
        cache.MarkHot(keys[0]);
        cache.MarkHot(keys[1]);
        Assert.True(cache.IsHot(keys[0]));
        cache.MarkHot(keys[2]);

        Assert.Equal(2, cache.Count);
        Assert.Equal([true, false, true], keys.Select(cache.IsHot));
    }

    [Fact]
    public async Task ConcurrentVms_PublishAndAdoptWithoutCrossTalk()
    {
        var file = VmTieringHarness.Compile(Code);
        const int workers = 8;
        using var barrier = new Barrier(workers);
        var results = await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => Task.Factory.StartNew(
            () =>
            {
                List<(object?, object?)> values = [];
                barrier.SignalAndWait();
                for (var round = 0; round < 5; round++)
                {
                    var vm = VmTieringHarness.Start(file, Shared(2));
                    for (var i = 0; i < 4; i++)
                    {
                        values.Add((vm.Call(file, "fact", 6), vm.Call(file, "loop", 20)));
                    }
                }

                return values;
            },
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

        Assert.Equal(workers * 20, results.Sum(static values => values.Count));
        Assert.All(results.SelectMany(static values => values), static value => Assert.Equal((720, 190), value));
        var last = VmTieringHarness.Start(file, Shared(2));
        Assert.Equal(720, last.Call(file, "fact", 6));
        Assert.Equal(0, last.GetJitSnapshot().CompileAttempts);
    }

    [Fact]
    public void Cache_RetainsNeitherVmsNorBytecodeFile()
    {
        var (vms, reference) = RunAndDrop();
        Collect();
        Assert.All(vms, static vm => Assert.False(vm.IsAlive));
        Assert.False(reference.IsAlive);
    }

    [Fact]
    public void LiveBytecodeFile_DoesNotRetainPublishingVm()
    {
        var file = VmTieringHarness.Compile(Code);
        var publisher = Publish(file);

        // 覆盖指令上仍指向发布者的单槽内联缓存，剩下的引用只可能来自共享缓存。
        Overwrite(file);
        Collect();
        Assert.False(publisher.IsAlive);
        Assert.True(SharedTier1Cache.For(file).Count > 0);
        var adopter = VmTieringHarness.Start(file, Shared(2));
        Assert.Equal(121, adopter.Call(file, "run", 5));
        Assert.Equal(0, adopter.GetJitSnapshot().CompileAttempts);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Publish(BytecodeFile file) => new(Warm(file, Shared(2), "run", 5));

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Overwrite(BytecodeFile file) =>
            Assert.Equal(121, VmTieringHarness.Start(file, VmJitPolicy.Off).Call(file, "run", 5));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (List<WeakReference> Vms, WeakReference File) RunAndDrop()
    {
        var file = VmTieringHarness.Compile(Code);
        List<WeakReference> vms = [];
        for (var i = 0; i < 4; i++)
        {
            vms.Add(new WeakReference(Warm(file, Shared(2), "run", 5)));
        }

        return (vms, new WeakReference(file));
    }

    private static void Collect()
    {
        for (var pass = 0; pass < 4; pass++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
    }
}
