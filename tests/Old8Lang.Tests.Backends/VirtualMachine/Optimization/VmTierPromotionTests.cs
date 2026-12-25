using Old8Lang.Bytecode;
using Old8Lang.Bytecode.VM;
using Old8Lang.Error;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

/// <summary>入口与回跳热度、晋级时机、失败分类和预算。</summary>
public class VmTierPromotionTests
{
    private const string LoopCode = """
        func spin(n:int):int {
            sum:int <- 0
            i:int <- 0
            while i < n { sum <- sum + i; i <- i + 1 }
            return sum
        }
        result <- 0
        """;

    [Theory]
    [InlineData(2, 0, 0)]
    [InlineData(3, 1, 1)]
    [InlineData(4, 1, 2)]
    public void EntryThreshold_PromotesExactlyOnce(int calls, int attempts, int delegates)
    {
        var file = VmTieringHarness.Compile(LoopCode);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(3));
        for (var i = 0; i < calls; i++)
        {
            Assert.Equal(3, vm.Call(file, "spin", 3));
        }

        var snapshot = vm.GetJitSnapshot();
        Assert.Equal(attempts, snapshot.CompileAttempts);
        Assert.Equal(delegates, snapshot.DelegateExecutions);
        Assert.Equal(calls, snapshot.Find("spin")!.Entries);
    }

    [Theory]
    [InlineData(3, 3, 0, false)]
    [InlineData(4, 4, 2, true)]
    [InlineData(5, 4, 2, true)]
    public void BackEdgeThreshold_PromotesOnNextEntryOnly(
        int iterations, int recorded, int readyAtEntry, bool promoted)
    {
        var file = VmTieringHarness.Compile(LoopCode);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(1_000, 4));
        Assert.Equal(iterations * (iterations - 1) / 2, vm.Call(file, "spin", iterations));

        var first = vm.GetJitSnapshot();
        Assert.Equal(recorded, first.Find("spin")!.BackEdges);
        Assert.Equal(0, first.CompileAttempts);

        Assert.Equal(0, vm.Call(file, "spin", 0));
        var second = vm.GetJitSnapshot().Find("spin")!;
        Assert.Equal(readyAtEntry, second.ReadyAtEntry);
        Assert.Equal(promoted ? FunctionTier.Tier1 : FunctionTier.Cold, second.Tier);
    }

    [Fact]
    public void BackEdgeQuota_StopsAtZeroInsteadOfWrapping()
    {
        var file = VmTieringHarness.Compile(LoopCode);
        var policy = VmTieringHarness.Adaptive(1_000, 1);
        var observed = new FunctionTierState(file.Function("spin"));
        var quota = 1;
        Assert.Equal(9, VM.TakeBranch(9, 5, ref quota, observed));
        Assert.Equal(1, quota);
        Assert.False(observed.IsReady(policy, hasCapacity: true));
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(2, VM.TakeBranch(2, 5, ref quota, observed));
            Assert.Equal(0, quota);
        }

        Assert.True(observed.IsReady(policy, hasCapacity: true));

        // 未分配额度的帧不计数，因此回绕后也不会误标达标。
        var unobserved = new FunctionTierState(file.Function("spin"));
        Assert.Equal(2, VM.TakeBranch(2, 5, ref quota, unobserved));
        Assert.Equal(0, quota);
        Assert.False(unobserved.IsReady(policy, hasCapacity: true));
    }

    [Theory]
    [InlineData("while i < 5 { i <- i + 1 }", 5)]
    [InlineData("while i < 0 { i <- i + 1 }", 0)]
    [InlineData("while i < 6 { i <- i + 1\n if i % 2 == 0 { continue }\n hits <- hits + 1 }", 6)]
    [InlineData("while i < 6 { i <- i + 1\n if i == 4 { break } }", 3)]
    [InlineData("while i < 5 { i <- i + 1\n try { if i % 2 == 0 { continue } } finally { hits <- hits + 1 } }", 5)]
    [InlineData("while i < 5 { i <- i + 1\n try { if i == 3 { return 0 } } finally { hits <- hits + 1 } }", 2)]
    public void ObserveOnly_CountsTakenBackEdgesExactly(string loop, int expected)
    {
        var file = VmTieringHarness.Compile($$"""
            func body():int {
                hits:int <- 0
                i:int <- 0
                {{loop}}
                return hits
            }
            result <- 0
            """);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(1, 100) with { ObserveOnly = true });
        vm.Call(file, "body");

        var snapshot = vm.GetJitSnapshot();
        Assert.Equal(expected, snapshot.Find("body")!.BackEdges);
        Assert.Equal(1, snapshot.Find("body")!.ReadyAtEntry);
        Assert.Equal(0, snapshot.CompileAttempts);
        Assert.Equal(0, snapshot.DelegateExecutions);
    }

    [Fact]
    public void BackEdges_MergeAcrossRecursionAndSurviveExceptions()
    {
        var file = VmTieringHarness.Compile("""
            func nest(depth:int):int {
                i:int <- 0
                while i < 2 { i <- i + 1 }
                while depth > 0 { return nest(depth - 1) }
                return depth
            }
            func fail(n:int):int {
                i:int <- 0
                while true {
                    i <- i + 1
                    if i > n { throw "done" }
                }
                return i
            }
            result <- 0
            """);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(1_000, 100));
        Assert.Equal(0, vm.Call(file, "nest", 3));
        Assert.Equal(8, vm.GetJitSnapshot().Find("nest")!.BackEdges);
        Assert.Equal(4, vm.GetJitSnapshot().Find("nest")!.Entries);

        var failure = Assert.Throws<VmException>(() => vm.Call(file, "fail", 3));
        Assert.Equal("done", failure.Value);
        Assert.Equal(3, vm.GetJitSnapshot().Find("fail")!.BackEdges);
    }

    [Fact]
    public void CompiledCaller_CountsColdAndHotCalleeOncePerCall()
    {
        var file = VmTieringHarness.Compile("""
            func leaf(x:int):int {
                r:int <- 0
                j:int <- 0
                while j < 2 { r <- r + x; j <- j + 1 }
                return r
            }
            func small(x:int):int { return x + 1 }
            func run(n:int):int { return leaf(n) + leaf(n) + small(n) }
            result <- 0
            """);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(5));
        for (var i = 0; i < 8; i++)
        {
            Assert.Equal(11, vm.Call(file, "run", 2));
        }

        var snapshot = vm.GetJitSnapshot();
        Assert.Equal(8, snapshot.Find("run")!.Entries);
        Assert.Equal(16, snapshot.Find("leaf")!.Entries);
        // 第 5 次起 run 已编译并内联 small，内联不再计作 small 的进入。
        Assert.Equal(4, snapshot.Find("small")!.Entries);
        Assert.Equal(FunctionTier.Cold, snapshot.Find("small")!.Tier);
        Assert.Equal(2, snapshot.CompileAttempts);
    }

    [Fact]
    public void CompiledCaller_LeavesColdCalleeUncompiled()
    {
        var file = VmTieringHarness.Compile("""
            func rare(x:int):int {
                r:int <- 0
                j:int <- 0
                while j < 2 { r <- r + x; j <- j + 1 }
                return r
            }
            func run(n:int):int {
                while n > 100 { return rare(n) }
                return n
            }
            result <- 0
            """);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(2));
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(7, vm.Call(file, "run", 7));
        }

        Assert.Equal(1, vm.GetJitSnapshot().CompileSuccesses);
        Assert.Equal(202, vm.Call(file, "run", 101));
        Assert.Equal(FunctionTier.Cold, vm.GetJitSnapshot().Find("rare")!.Tier);
        Assert.Equal(1, vm.GetJitSnapshot().Find("rare")!.Entries);
    }

    [Fact]
    public void BuildFailure_RetriesOnceThenStops()
    {
        var file = VmTieringHarness.Compile(LoopCode);
        var policy = VmTieringHarness.Adaptive(2) with
        {
            RetryInterval = 3,
            BeforeBuild = static _ => throw new InvalidOperationException("注入失败")
        };
        var vm = VmTieringHarness.Start(file, policy);
        var tiers = new List<FunctionTier>();
        for (var i = 0; i < 12; i++)
        {
            Assert.Equal(6, vm.Call(file, "spin", 4));
            tiers.Add(vm.GetJitSnapshot().Find("spin")!.Tier);
        }

        Assert.Equal(
            [FunctionTier.Cold, FunctionTier.CoolingDown, FunctionTier.CoolingDown, FunctionTier.CoolingDown,
                FunctionTier.Rejected], tiers.Take(5));
        var snapshot = vm.GetJitSnapshot();
        Assert.Equal(2, snapshot.CompileAttempts);
        Assert.Equal(0, snapshot.DelegateExecutions);
        Assert.Equal(VmJitRejection.BuildFailure, snapshot.Find("spin")!.Rejection);
        Assert.Equal("InvalidOperationException: 注入失败", snapshot.Find("spin")!.FailureDetail);
    }

    [Fact]
    public void BuildFailure_CanRecoverOnRetry()
    {
        var file = VmTieringHarness.Compile(LoopCode);
        var builds = 0;
        var policy = VmTieringHarness.Adaptive(2) with
        {
            RetryInterval = 2,
            BeforeBuild = _ =>
            {
                if (builds++ == 0)
                {
                    throw new InvalidOperationException("仅首次失败");
                }
            }
        };
        var vm = VmTieringHarness.Start(file, policy);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(6, vm.Call(file, "spin", 4));
        }

        var spin = vm.GetJitSnapshot().Find("spin")!;
        Assert.Equal(FunctionTier.Tier1, spin.Tier);
        Assert.Null(spin.FailureDetail);
        Assert.Equal(2, vm.GetJitSnapshot().DelegateExecutions);
    }

    [Fact]
    public void FatalBuildException_IsNotSwallowed()
    {
        var file = VmTieringHarness.Compile(LoopCode);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(2) with
        {
            BeforeBuild = static _ => throw new OutOfMemoryException()
        });
        Assert.Equal(6, vm.Call(file, "spin", 4));
        Assert.Throws<OutOfMemoryException>(() => vm.Call(file, "spin", 4));
    }

    [Fact]
    public void UnsupportedFunction_IsRejectedWithoutRetry()
    {
        var file = VmTieringHarness.Compile("""
            func guard(x:int):int {
                try { return x + 1 } catch e { return 0 }
            }
            result <- 0
            """);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(2) with { RetryInterval = 1 });
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(3, vm.Call(file, "guard", 2));
        }

        Assert.Equal(1, vm.GetJitSnapshot().CompileAttempts);
        Assert.Equal(VmJitRejection.UnsupportedFunction, vm.GetJitSnapshot().Find("guard")!.Rejection);
    }

    [Fact]
    public void RootCapacity_BypassesWithoutBuildingUntilReleased()
    {
        var file = VmTieringHarness.Compile("""
            func a(x:int):int { return x + 1 }
            func b(x:int):int { return x + 2 }
            result <- 0
            """);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(2) with { MaxCompiledRoots = 1 });
        Assert.Equal(2, vm.Call(file, "a", 1));
        Assert.Equal(2, vm.Call(file, "a", 1));
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(3, vm.Call(file, "b", 1));
        }

        Assert.Equal(1, vm.GetJitSnapshot().CompileAttempts);
        Assert.Equal(1, vm.GetJitSnapshot().BudgetBypasses);
        Assert.Equal(FunctionTier.CapacityBypass, vm.GetJitSnapshot().Find("b")!.Tier);
    }

    [Fact]
    public void BuildBudget_DropsInliningBeforeRejectingRoot()
    {
        const string code = """
            func small(x:int):int { return x + 1 }
            func run(n:int):int { return small(n) + small(n) }
            result <- 0
            """;
        var file = VmTieringHarness.Compile(code);
        var single = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(2) with { MaxFunctionsPerBuild = 1 });
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(6, single.Call(file, "run", 2));
        }

        Assert.Equal(FunctionTier.Tier1, single.GetJitSnapshot().Find("run")!.Tier);
        Assert.Equal(8, single.GetJitSnapshot().Find("small")!.Entries);

        var tiny = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(1) with { MaxInstructionsPerBuild = 1 });
        Assert.Equal(6, tiny.Call(file, "run", 2));
        Assert.Equal(VmJitRejection.BuildBudget, tiny.GetJitSnapshot().Find("run")!.Rejection);
        Assert.Equal(0, tiny.GetJitSnapshot().DelegateExecutions);
    }

    [Fact]
    public void ProfileCapacity_LeavesExtraFunctionsOnBytecode()
    {
        var file = VmTieringHarness.Compile("""
            func a(x:int):int { return x + 1 }
            func b(x:int):int { return x + 2 }
            result <- 0
            """);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(1) with { MaxTrackedFunctions = 2 });
        Assert.Equal(2, vm.Call(file, "a", 1));
        Assert.Equal(3, vm.Call(file, "b", 1));
        Assert.Equal(3, vm.Call(file, "b", 1));

        // 顶层入口与 a 占满两个名额。
        var snapshot = vm.GetJitSnapshot();
        Assert.Equal(2, snapshot.Functions.Count);
        Assert.Null(snapshot.Find("b"));
        Assert.Equal(2, snapshot.UntrackedEntries);
    }

    [Fact]
    public void SignatureAnnotatedCopies_DoNotConsumeProfileCapacity()
    {
        var file = VmTieringHarness.Compile("""
            func apply(f:(int) -> int, x:int):int { return f(x) }
            func run(x:int):int { return apply((v) -> { return v + 1 }, x) }
            result <- 0
            """);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(1_000));
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(i + 1, vm.Call(file, "run", i));
        }

        // 顶层入口、run、apply；每次调用附着签名产生的 lambda 副本不登记。
        Assert.Equal(3, vm.GetJitSnapshot().Functions.Count);
    }

    [Fact]
    public void RecursiveCallGraph_BuildsEachFunctionOnce()
    {
        var file = VmTieringHarness.Compile("""
            func even(n:int):int {
                while n == 0 { return 1 }
                return odd(n - 1)
            }
            func odd(n:int):int {
                while n == 0 { return 0 }
                return even(n - 1)
            }
            result <- even(50)
            """);
        var snapshot = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(4)).GetJitSnapshot();
        Assert.Equal(2, snapshot.Functions.Count(static function => function.Tier == FunctionTier.Tier1));
        Assert.Equal(26, snapshot.Find("even")!.Entries);
        Assert.Equal(25, snapshot.Find("odd")!.Entries);
    }
}
