using Old8Lang.Bytecode;
using Old8Lang.Bytecode.VM;
using Old8Lang.Error;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

/// <summary>基于反馈的单态特化：触发条件、保护失败回退、降级与次数上限。</summary>
public class VmTierSpecializationTests
{
    private const string Code = """
        class Base {
            public func score(x:int):int { return x }
            public func only(x:int):int { return x + 5 }
        }
        class Left : Base { public func score(x:int):int { return x + 1 } }
        class Right : Base { public func score(x:int):int { return x + 2 } }
        class Box {
            public total:int <- 0
            public func add(x:int):int {
                this.total <- this.total + x
                return this.total
            }
        }
        class Loud {
            public func score(x:int):int {
                while x > 1000 { throw "loud" }
                return x
            }
        }
        class Bag {
            public total:int <- 0
            public func Add(x:int) { this.total <- this.total + x }
        }
        class Vault {
            public total:int <- 1
            public func read(x:int):int { return this.total + x }
        }
        class Hidden : Vault { private total:int <- 5 }
        evaluated:int <- 0
        func arg(x:int):int { evaluated <- evaluated + 1; return x }
        func drive(target, x:int):int { return target.score(arg(x)) }
        func inherited(target, x:int):int { return target.only(x) }
        func fill(target, x:int):int { return target.add(x) }
        func push(target, x:int):int { target.Add(x); return x }
        func peek(target, x:int):int { return target.read(x) }
        func sweep(items, n:int):int {
            sum:int <- 0
            i:int <- 0
            while i < n {
                target <- items[i]
                sum <- sum + target.score(i)
                i <- i + 1
            }
            return sum
        }
        plain <- Base()
        left <- Left()
        right <- Right()
        hidden <- Hidden()
        loud <- Loud()
        box <- Box()
        bag <- Bag()
        list <- {}
        result <- 0
        """;

    private static VmJitPolicy Policy { get; } = VmTieringHarness.Adaptive(1) with
    {
        Specialize = true,
        SpecializationMinSamples = 8,
        SpecializationWindow = 4,
        SpecializationCooldown = 6,
        GuardFailureWindow = 8,
        GuardFailureLimit = 2
    };

    [Fact]
    public void StableReceiver_IsSpecializedAfterSamplesAndWindows()
    {
        var (file, vm) = Start(Policy);
        // 第 1 次调用只填充内联缓存；前 8 次采样期间保持 Tier 1，第 9 次入口发布特化。
        Drive(vm, file, "left", 8, 1);
        Assert.Equal(FunctionTier.Tier1, Tier(vm, "drive"));
        Drive(vm, file, "left", 1, 1);
        Assert.Equal(FunctionTier.Tier2, Tier(vm, "drive"));

        var scoreEntries = Entries(vm, "Left.score");
        Drive(vm, file, "left", 10, 1);
        Assert.Equal(scoreEntries, Entries(vm, "Left.score"));
        Assert.Equal(19, vm.GetGlobalVariable("evaluated"));
        Assert.Equal(1, vm.GetJitSnapshot().Specializations);
    }

    [Fact]
    public void Specialization_IsOffByDefault()
    {
        var (file, vm) = Start(VmTieringHarness.Adaptive(1));
        Drive(vm, file, "left", 2_000, 1);
        Assert.Equal(FunctionTier.Tier1, Tier(vm, "drive"));
        Assert.Equal(0, vm.GetJitSnapshot().Specializations);
    }

    [Fact]
    public void ChangingReceivers_DegradeCoolDownAndSpecializeAtMostTwice()
    {
        var (file, vm) = Start(Policy);
        var calls = 0;
        void Run(string receiver, int count, int offset)
        {
            Drive(vm, file, receiver, count, offset);
            calls += count;
        }

        Run("left", 12, 1);
        Assert.Equal(FunctionTier.Tier2, Tier(vm, "drive"));

        // 单次失败不降级；窗口内第二次失败后续入口回到 Tier 1。
        Run("right", 1, 2);
        Assert.Equal(FunctionTier.Tier2, Tier(vm, "drive"));
        Run("right", 1, 2);
        Assert.Equal(FunctionTier.Tier1, Tier(vm, "drive"));

        Run("right", 40, 2);
        Assert.Equal(FunctionTier.Tier2, Tier(vm, "drive"));
        Run("left", 80, 1);
        Run("right", 80, 2);

        var drive = vm.GetJitSnapshot().Find("drive")!;
        Assert.Equal(FunctionTier.Tier1, drive.Tier);
        Assert.Equal(2, drive.Specializations);
        Assert.Equal(2, drive.Despecializations);
        Assert.Equal(4, drive.GuardFailures);
        // 实参表达式的副作用恰好一次，保护失败不重放。
        Assert.Equal(calls, vm.GetGlobalVariable("evaluated"));
    }

    [Fact]
    public void ReceiverChangeAfterStability_WithdrawsPendingRequest()
    {
        var (file, vm) = Start(Policy);
        // 同一次执行里先稳定在 Left，再整窗换成 Right；下次入口不得按过期类型特化。
        Assert.Equal(140, Sweep(vm, file, ("left", 12), ("right", 4)));
        var attempts = vm.GetJitSnapshot().CompileAttempts;
        Assert.Equal(6, Sweep(vm, file, ("left", 3)));
        Assert.Equal(FunctionTier.Tier1, Tier(vm, "sweep"));
        Assert.Equal(0, vm.GetJitSnapshot().Specializations);
        Assert.Equal(attempts, vm.GetJitSnapshot().CompileAttempts);
    }

    [Fact]
    public void AlternatingReceivers_StopSamplingAfterUnstableWindows()
    {
        var (file, vm) = Start(Policy with { MaxUnstableWindows = 2 });
        var mixed = Enumerable.Range(0, 20).Select(static i => (i % 2 == 0 ? "left" : "right", 1)).ToArray();
        Assert.Equal(220, Sweep(vm, file, mixed));
        var attempts = vm.GetJitSnapshot().CompileAttempts;
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(210, Sweep(vm, file, ("left", 20)));
        }

        Assert.Equal(0, vm.GetJitSnapshot().Specializations);
        Assert.Equal(attempts, vm.GetJitSnapshot().CompileAttempts);
    }

    [Fact]
    public void FailuresFromRetiredFrames_DoNotCountAgainstNextSpecialization()
    {
        var file = VmTieringHarness.Compile(Code);
        var drive = file.Function("drive");
        var state = new FunctionTierState(drive);
        var site = new CallSiteFeedback(state, drive.Instructions[0], Policy, globalsOwnerId: 0);
        var tiers = new FunctionTierTable(1);
        state.Publish(new VM.CompiledFunction { Function = drive }, [site]);
        state.PublishSpecialized(new VM.CompiledFunction { Function = drive }, tiers);
        for (var i = 0; i < 4; i++)
        {
            // 第 2 次触发降级，其后两次来自仍在执行的旧特化帧。
            site.RecordGuardFailure();
        }

        Assert.Equal(1, state.Despecializations);
        state.PublishSpecialized(new VM.CompiledFunction { Function = drive }, tiers);
        site.RecordGuardFailure();
        Assert.Equal(FunctionTier.Tier2, state.Tier);
        site.RecordGuardFailure();
        Assert.Equal(FunctionTier.Tier1, state.Tier);
        Assert.Equal(2, state.Despecializations);
    }

    [Fact]
    public void BaseReceiverSpecialization_DispatchesDerivedOverride()
    {
        var (file, vm) = Start(Policy);
        Drive(vm, file, "plain", 12, 0);
        Assert.Equal(FunctionTier.Tier2, Tier(vm, "drive"));
        Drive(vm, file, "left", 1, 1);
        Assert.Equal(1, vm.GetJitSnapshot().Find("drive")!.GuardFailures);
        Drive(vm, file, "plain", 1, 0);
    }

    [Fact]
    public void DerivedPrivateField_IsNotReadThroughInheritedInline()
    {
        var file = VmTieringHarness.Compile(Code);
        string Peek(VM vm) => Assert.ThrowsAny<Old8Exception>(
            () => vm.Call(file, "peek", vm.GetGlobalVariable("hidden"), 1)).ErrorCode;

        Assert.Equal("ACCESS_VIOLATION_ERROR", Peek(VmTieringHarness.Start(file, VmJitPolicy.Off)));
        var vm = VmTieringHarness.Start(file, Policy);
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal("ACCESS_VIOLATION_ERROR", Peek(vm));
        }

        Assert.Equal(FunctionTier.Tier1, Tier(vm, "peek"));
        Assert.Equal(0, vm.GetJitSnapshot().Specializations);
    }

    [Fact]
    public void InheritedMethod_UsesDeclaringClassBinding()
    {
        var (file, vm) = Start(Policy);
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(i + 5, vm.Call(file, "inherited", vm.GetGlobalVariable("left"), i));
        }

        Assert.Equal(FunctionTier.Tier2, Tier(vm, "inherited"));
    }

    [Fact]
    public void FieldWrites_HappenExactlyOnce()
    {
        var (file, vm) = Start(Policy);
        for (var i = 1; i <= 30; i++)
        {
            Assert.Equal(i * 2, vm.Call(file, "fill", vm.GetGlobalVariable("box"), 2));
        }

        Assert.Equal(FunctionTier.Tier2, Tier(vm, "fill"));
    }

    [Fact]
    public void GuardFailureIntoThrowingTarget_PropagatesWithoutReplay()
    {
        var (file, vm) = Start(Policy);
        Drive(vm, file, "left", 12, 1);
        Assert.Equal(FunctionTier.Tier2, Tier(vm, "drive"));

        var failure = Assert.Throws<VmException>(() => vm.Call(file, "drive", vm.GetGlobalVariable("loud"), 5_000));
        Assert.Equal("loud", failure.Value);
        Assert.Equal(13, vm.GetGlobalVariable("evaluated"));
        Drive(vm, file, "left", 1, 1);
    }

    [Fact]
    public void TargetThatCannotBeInlined_IsTriedOnce()
    {
        var (file, vm) = Start(Policy);
        Drive(vm, file, "loud", 60, 0);
        Assert.Equal(FunctionTier.Tier1, Tier(vm, "drive"));
        Assert.Equal(0, vm.GetJitSnapshot().Specializations);
        // drive、arg 与 Loud.score 的通用构建，加一次未产生特化的尝试。
        Assert.True(vm.GetJitSnapshot().CompileAttempts <= 6);
        var attempts = vm.GetJitSnapshot().CompileAttempts;
        Drive(vm, file, "loud", 60, 0);
        Assert.Equal(attempts, vm.GetJitSnapshot().CompileAttempts);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void BuiltInReceiver_StopsSampling(int listCalls, int expectedSpecializations)
    {
        var (file, vm) = Start(Policy);
        vm.Call(file, "push", vm.GetGlobalVariable("bag"), 1);
        for (var i = 0; i < listCalls; i++)
        {
            vm.Call(file, "push", vm.GetGlobalVariable("list"), 1);
        }

        for (var i = 0; i < 40; i++)
        {
            Assert.Equal(2, vm.Call(file, "push", vm.GetGlobalVariable("bag"), 2));
        }

        Assert.Equal(expectedSpecializations == 1 ? FunctionTier.Tier2 : FunctionTier.Tier1, Tier(vm, "push"));
        Assert.Equal(expectedSpecializations, vm.GetJitSnapshot().Specializations);
    }

    [Fact]
    public void SpecializedCapacity_KeepsGenericDelegate()
    {
        var (file, vm) = Start(Policy with { MaxSpecializedRoots = 0 });
        Drive(vm, file, "left", 40, 1);
        Assert.Equal(FunctionTier.Tier1, Tier(vm, "drive"));
        Assert.Equal(1, vm.GetJitSnapshot().BudgetBypasses);
    }

    [Fact]
    public void FailedSpecializationBuild_KeepsGenericDelegate()
    {
        var armed = false;
        var (file, vm) = Start(Policy with
        {
            BeforeBuild = _ =>
            {
                if (armed)
                {
                    throw new InvalidOperationException("注入失败");
                }
            }
        });
        Drive(vm, file, "left", 8, 1);
        armed = true;
        Drive(vm, file, "left", 30, 1);
        Assert.Equal(FunctionTier.Tier1, Tier(vm, "drive"));
        Assert.Equal(38, Entries(vm, "drive"));
    }

    [Fact]
    public void ReplacedInlinedMethod_InvalidatesSpecialization()
    {
        var (file, vm) = Start(Policy);
        Drive(vm, file, "left", 12, 1);
        Assert.Equal(FunctionTier.Tier2, Tier(vm, "drive"));

        MethodBody(file, "Left").Instructions = [.. MethodBody(file, "Right").Instructions];
        Drive(vm, file, "left", 3, 2);
        // 首次再进入即丢弃两层委托并重新计数。
        Assert.Equal(3, Entries(vm, "drive"));
        Assert.Equal(0, vm.GetJitSnapshot().Find("drive")!.Specializations);
    }

    [Fact]
    public void SpecializationStaysPrivateToItsVm()
    {
        var file = VmTieringHarness.Compile(Code);
        var hot = VmTieringHarness.Start(file, Policy);
        Drive(hot, file, "left", 12, 1);
        Assert.Equal(FunctionTier.Tier2, Tier(hot, "drive"));

        var other = VmTieringHarness.Start(file, Policy);
        Drive(other, file, "right", 12, 2);
        Drive(hot, file, "left", 5, 1);
        Assert.Equal(1, other.GetJitSnapshot().Specializations);
        Assert.Equal(0, hot.GetJitSnapshot().Find("drive")!.GuardFailures);
    }

    [Fact]
    public void InterleavedVms_SpecializeFromTheirOwnBindings()
    {
        var file = VmTieringHarness.Compile(Code);
        var first = VmTieringHarness.Start(file, Policy);
        var second = VmTieringHarness.Start(file, Policy);
        // 两个虚拟机轮流覆盖同一条指令上的内联缓存，各自仍按自己采到的绑定特化。
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(78, Sweep(first, file, ("left", 12)));
            Assert.Equal(90, Sweep(second, file, ("right", 12)));
        }

        Assert.Equal(FunctionTier.Tier2, Tier(first, "sweep"));
        Assert.Equal(FunctionTier.Tier2, Tier(second, "sweep"));
        Assert.Equal(0, first.GetJitSnapshot().Find("sweep")!.GuardFailures);
        Assert.Equal(0, second.GetJitSnapshot().Find("sweep")!.GuardFailures);
    }

    private static object? Sweep(VM vm, BytecodeFile file, params (string Receiver, int Count)[] runs)
    {
        List<object?> items = [.. runs.SelectMany(run => Enumerable.Repeat(vm.GetGlobalVariable(run.Receiver), run.Count))];
        return vm.Call(file, "sweep", items, items.Count);
    }

    private static (BytecodeFile File, VM Vm) Start(VmJitPolicy policy)
    {
        var file = VmTieringHarness.Compile(Code);
        return (file, VmTieringHarness.Start(file, policy));
    }

    private static void Drive(VM vm, BytecodeFile file, string receiver, int count, int offset)
    {
        var target = vm.GetGlobalVariable(receiver);
        for (var i = 0; i < count; i++)
        {
            Assert.Equal(i + offset, vm.Call(file, "drive", target, i));
        }
    }

    private static FunctionTier Tier(VM vm, string name) => vm.GetJitSnapshot().Find(name)!.Tier;

    private static int Entries(VM vm, string name) => vm.GetJitSnapshot().Find(name)!.Entries;

    private static Bytecode.Metadata.FunctionMetadata MethodBody(BytecodeFile file, string className) =>
        file.Classes.Single(item => item.Name == className).Methods.Single(item => item.Name == "score").Function;
}
