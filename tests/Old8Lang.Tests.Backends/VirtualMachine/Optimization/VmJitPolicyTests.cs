using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Debugger;
using Old8Lang.Bytecode.Profiler;
using Old8Lang.Bytecode.VM;
using Old8Lang.Error;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

/// <summary>编译委托的执行资格与跨策略、跨虚拟机隔离。</summary>
public class VmJitPolicyTests
{
    private const string Code = """
        func leaf(x:int):int {
            r:int <- 0
            j:int <- 0
            while j < 2 { r <- r + x; j <- j + 1 }
            return r
        }
        func run(n:int):int {
            sum:int <- 0
            i:int <- 0
            while i < n { sum <- sum + leaf(i); i <- i + 1 }
            return sum
        }
        result <- run(3)
        """;

    private static BytecodeFile Compile() => VmTieringHarness.RoundTrip(VmTieringHarness.Compile(Code));

    [Fact]
    public void Off_NeverUsesDelegatesPreparedByEagerVm()
    {
        var file = Compile();
        var eager = VmTieringHarness.Start(file, VmJitPolicy.Eager);
        Assert.True(eager.GetJitSnapshot().DelegateExecutions > 0);

        var off = VmTieringHarness.Start(file, VmJitPolicy.Off);
        Assert.Equal(20, off.Call(file, "run", 5));
        AssertNoCompiledCode(off);

        // 关闭策略不留下永久否定：之后的即时策略仍可命中共享产物。
        var again = VmTieringHarness.Start(file, VmJitPolicy.Eager).GetJitSnapshot();
        Assert.True(again.DelegateExecutions > 0);
        Assert.Equal(0, again.CompileAttempts);
    }

    [Fact]
    public void OffFirst_DoesNotPoisonSharedCache()
    {
        var file = Compile();
        AssertNoCompiledCode(VmTieringHarness.Start(file, VmJitPolicy.Off));
        var eager = VmTieringHarness.Start(file, VmJitPolicy.Eager).GetJitSnapshot();
        Assert.True(eager.CompileSuccesses > 0);
        Assert.True(eager.DelegateExecutions > 0);
    }

    [Fact]
    public void Adaptive_IgnoresHeatAndDelegatesFromOtherVms()
    {
        var file = Compile();
        VmTieringHarness.Start(file, VmJitPolicy.Eager);
        var hot = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(1));
        Assert.True(hot.GetJitSnapshot().DelegateExecutions > 0);

        var cold = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(100));
        AssertNoCompiledCode(cold);
        Assert.Equal(1, cold.GetJitSnapshot().Find("run")!.Entries);
        Assert.Equal(3, cold.GetJitSnapshot().Find("leaf")!.Entries);
    }

    [Fact]
    public void MissingDynamicCodeSupport_VetoesEveryPolicy()
    {
        var file = Compile();
        VmTieringHarness.Start(file, VmJitPolicy.Eager);
        VmJitPolicy[] policies = [VmJitPolicy.Eager, VmTieringHarness.Adaptive(1)];
        Assert.All(policies, policy =>
        {
            var vm = VmTieringHarness.Start(file, policy with { DenyDynamicCode = true });
            Assert.Equal(6, vm.GetGlobalVariable("result"));
            Assert.False(vm.GetJitSnapshot().CompiledCodeAllowed);
            AssertNoCompiledCode(vm);
        });
    }

    [Theory]
    [InlineData("eager")]
    [InlineData("adaptive")]
    public void Tooling_SuspendsDelegatesAndRestoresThemAfterDetach(string mode)
    {
        // 行号不随字节码持久化，断点需要未经往返的文件。
        var file = VmTieringHarness.Compile(Code);
        var vm = VmTieringHarness.Start(file, Policy(mode));
        Assert.Equal(20, vm.Call(file, "run", 5));
        var before = vm.GetJitSnapshot().DelegateExecutions;
        Assert.True(before > 0);

        var profiler = new VMProfiler();
        vm.Profiler = profiler;
        Assert.Equal(20, vm.Call(file, "run", 5));
        Assert.Equal(before, vm.GetJitSnapshot().DelegateExecutions);
        Assert.Contains(profiler.GetFunctionProfiles(), profile => profile.Name == "leaf");
        vm.Profiler = null;

        var debugger = new VMDebugger(file.DebugInfo);
        debugger.Start();
        vm.Debugger = debugger;
        Assert.NotEmpty(vm.AddBreakpointsAtLine(5));
        var pauses = 0;
        vm.DebugPaused = (_, _, _) => { pauses++; debugger.Continue(); };
        Assert.Equal(20, vm.Call(file, "run", 5));
        Assert.Equal(5, pauses);
        Assert.Equal(before, vm.GetJitSnapshot().DelegateExecutions);
        vm.Debugger = null;

        Assert.Equal(20, vm.Call(file, "run", 5));
        Assert.True(vm.GetJitSnapshot().DelegateExecutions > before);
    }

    [Theory]
    [InlineData("eager")]
    [InlineData("adaptive")]
    public void ConcurrentGlobalsAndForeignThreads_UseBytecode(string mode)
    {
        var file = Compile();
        var vm = VmTieringHarness.Start(file, Policy(mode));
        Assert.Equal(20, vm.Call(file, "run", 5));
        var before = vm.GetJitSnapshot();
        Assert.True(before.DelegateExecutions > 0);

        object? foreign = null;
        var thread = new Thread(() => foreign = vm.Call(file, "run", 5));
        thread.Start();
        thread.Join();
        Assert.Equal(20, foreign);
        Assert.Equal(before.DelegateExecutions, vm.GetJitSnapshot().DelegateExecutions);
        Assert.Equal(before.Find("run")?.Entries, vm.GetJitSnapshot().Find("run")?.Entries);

        vm.EnableConcurrentGlobals();
        Assert.Equal(20, vm.Call(file, "run", 5));
        Assert.Equal(before.DelegateExecutions, vm.GetJitSnapshot().DelegateExecutions);
    }

    [Theory]
    [InlineData("eager")]
    [InlineData("adaptive")]
    public void ConcurrencyEnabledInsideCompiledCaller_StopsFurtherDelegateEntries(string mode)
    {
        const string code = """
            func leaf(x:int):int {
                r:int <- 0
                j:int <- 0
                while j < 2 { r <- r + x; j <- j + 1 }
                return r
            }
            func noop(x:int):int { return x }
            go <- (flag:int) -> {
                if flag == 1 {
                    t <- spawn(noop, 1)
                    t.Start()
                    t.Join()
                }
                return 0
            }
            func run(flag:int):int {
                a:int <- leaf(1)
                return a + go(flag) + leaf(2) + leaf(3)
            }
            result <- run(0) + run(0)
            """;
        var file = VmTieringHarness.Compile(code);
        var vm = VmTieringHarness.Start(file, Policy(mode));
        Assert.Equal(24, vm.GetGlobalVariable("result"));
        Assert.Equal(12, vm.Call(file, "run", 0));
        var before = vm.GetJitSnapshot().DelegateExecutions;
        Assert.True(before > 0);

        Assert.Equal(12, vm.Call(file, "run", 1));
        // run 自身与首次 leaf 仍在并发开启前进入委托，其后两次 leaf 必须改走字节码。
        Assert.Equal(before + 2, vm.GetJitSnapshot().DelegateExecutions);
    }

    public static TheoryData<string, int> DirectCallArities()
    {
        var data = new TheoryData<string, int>();
        for (var arity = 0; arity <= 8; arity++)
        {
            data.Add("eager", arity);
            data.Add("adaptive", arity);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(DirectCallArities))]
    public void DirectCall_KeepsEveryArgumentWhenConcurrencyStartsMidCall(string mode, int arity)
    {
        // 每个实参占结果的一位，漏传、错位或默认值都会改变结果；并发开启后直调改走建帧路径。
        var positions = Enumerable.Range(1, arity).ToArray();
        var file = VmTieringHarness.Compile($$"""
            func leaf({{string.Join(", ", positions.Select(static k => $"p{k}:int"))}}):int {
                r:int <- 0
                j:int <- 0
                while j < 1 {
                    r <- 9
            {{string.Join("\n", positions.Select(static k => $"        r <- r * 10 + p{k}"))}}
                    j <- j + 1
                }
                return r
            }
            func noop(x:int):int { return x }
            go <- (flag:int) -> {
                if flag == 1 {
                    t <- spawn(noop, 1)
                    t.Start()
                    t.Join()
                }
                return 0
            }
            func run(flag:int, last):int {
                x:int <- go(flag)
                return x + leaf({{string.Join(", ", positions.Select(k => k == arity ? "last" : $"{k}"))}})
            }
            result <- run(0, {{arity}}) + run(0, {{arity}})
            """);
        var expected = positions.Aggregate(9, static (value, k) => value * 10 + k);
        var vm = VmTieringHarness.Start(file, Policy(mode));
        Assert.Equal(2 * expected, vm.GetGlobalVariable("result"));
        Assert.Equal(expected, vm.Call(file, "run", 0, arity));
        var mismatch = arity == 0 ? null : Assert.Throws<TypeError>(() => vm.Call(file, "run", 0, "s"));

        var before = vm.GetJitSnapshot().DelegateExecutions;
        Assert.Equal(expected, vm.Call(file, "run", 1, arity));
        Assert.Equal(before + 1, vm.GetJitSnapshot().DelegateExecutions);

        if (mismatch is not null)
        {
            var switched = VmTieringHarness.Start(file, Policy(mode));
            Assert.Equal(expected, switched.Call(file, "run", 0, arity));
            var cold = Assert.Throws<TypeError>(() => switched.Call(file, "run", 1, "s"));
            Assert.Equal((mismatch.OriginalMessage, $"{mismatch.Position}"), (cold.OriginalMessage, $"{cold.Position}"));
        }
    }

    [Theory]
    [InlineData("eager")]
    [InlineData("adaptive")]
    public void TaskCallbackRegistration_StopsFurtherDelegateEntriesBeforeCallbackRuns(string mode)
    {
        // arm 含 try，始终执行字节码，不影响两次 run 的委托计数差。
        const string code = """
            func leaf(x:int):int {
                r:int <- 0
                j:int <- 0
                while j < 2 { r <- r + x; j <- j + 1 }
                return r
            }
            held <- null
            func arm():int {
                try { held <- Task.Delay(100).Then((x) -> "done") } catch e { return 1 }
                return 0
            }
            go <- (flag:int) -> {
                if flag == 1 { arm() }
                return 0
            }
            func run(flag:int):int {
                a:int <- leaf(1)
                return a + go(flag) + leaf(2) + leaf(3)
            }
            func finish():string { return held.Await().ToStr() }
            result <- run(0) + run(0)
            """;
        var file = VmTieringHarness.Compile(code);
        var vm = VmTieringHarness.Start(file, Policy(mode));
        long Executions() => vm.GetJitSnapshot().DelegateExecutions;

        Assert.Equal(12, vm.Call(file, "run", 0));
        var before = Executions();
        Assert.Equal(12, vm.Call(file, "run", 0));
        var plain = Executions() - before;
        Assert.InRange(plain, 4, long.MaxValue);

        // 回调还在等定时器，但登记返回后就必须停用委托：其后两次 leaf 走字节码。
        before = Executions();
        Assert.Equal(12, vm.Call(file, "run", 1));
        Assert.Equal(plain - 2, Executions() - before);
        Assert.Equal("done", $"{vm.Call(file, "finish")}");
    }

    [Theory]
    [InlineData("off", 0)]
    [InlineData("adaptive", 0)]
    [InlineData("eager", 2)]
    public void ModuleFunction_KeepsItsOwnHelpersWhenConcurrencyStartsMidCall(string mode, int minimumDelegates)
    {
        // 模块初始化先让 outer 编译；主文件有同名函数，按名称或按主文件索引解析都会取错。
        RunWithModule("tier_helpers", """
            func pick(x:int):int {
                r:int <- 0
                j:int <- 0
                while j < 2 { r <- r + x; j <- j + 1 }
                return r
            }
            func nested(x:int):int { return pick(x) }
            func outer(action, x:int):int {
                a:int <- pick(x)
                action()
                return a * 10000 + pick(x) * 100 + nested(x)
            }
            warm <- outer(() -> { return 0 }, 1)
            """, """
            import { outer } from "tier_helpers"
            func pick(x:int):int { return 7 }
            func nested(x:int):int { return 8 }
            func noop(x:int):int { return x }
            start <- () -> {
                t <- spawn(noop, 1)
                t.Start()
                t.Join()
                return 0
            }
            result <- outer(start, 3)
            again <- outer(start, 4)
            """, mode, vm =>
        {
            Assert.Equal(60606, vm.GetGlobalVariable("result"));
            Assert.Equal(80808, vm.GetGlobalVariable("again"));
            Assert.InRange(vm.GetJitSnapshot().DelegateExecutions, minimumDelegates, long.MaxValue);
        });
    }

    [Theory]
    [InlineData("off", "byName", 0)]
    [InlineData("off", "byValue", 0)]
    [InlineData("off", "byMethod", 0)]
    [InlineData("adaptive", "byName", 2)]
    [InlineData("adaptive", "byValue", 2)]
    [InlineData("adaptive", "byMethod", 2)]
    [InlineData("eager", "byName", 15)]
    [InlineData("eager", "byValue", 15)]
    [InlineData("eager", "byMethod", 18)]
    public void ModuleCode_KeepsItsOwnHelpersWhenEnteredFromCompiledCaller(
        string mode, string entry, int minimumDelegates)
    {
        // 编译后的主文件函数把主文件作为调用点文件传进模块委托；并发中途开启后，
        // nested 的帧仍须归属模块，它再调用的 pick 才不会取到主文件的同名函数。
        RunWithModule("tier_entry", """
            func pick(x:int):int {
                r:int <- 0
                j:int <- 0
                while j < 2 { r <- r + x; j <- j + 1 }
                return r
            }
            func nested(x:int):int { return pick(x) }
            func outer(action, x:int):int {
                a:int <- pick(x)
                action()
                return a * 10000 + pick(x) * 100 + nested(x)
            }
            class Worker {
                public func work(action, x:int):int { return outer(action, x) }
            }
            idle <- () -> { return 0 }
            sample <- Worker()
            warm <- outer(idle, 1) + sample.work(idle, 1)
            """, $$"""
            import { outer, Worker } from "tier_entry"
            func pick(x:int):int { return 7 }
            func nested(x:int):int { return 8 }
            func noop(x:int):int { return x }
            quiet <- () -> { return 0 }
            start <- () -> {
                t <- spawn(noop, 1)
                t.Start()
                t.Join()
                return 0
            }
            worker <- Worker()
            func byName(action, x:int):int { return outer(action, x) }
            func byValue(action, x:int):int {
                target <- outer
                return target(action, x)
            }
            func byMethod(action, x:int):int { return worker.work(action, x) }
            before <- {{entry}}(quiet, 1) + {{entry}}(quiet, 1)
            result <- {{entry}}(start, 3)
            again <- {{entry}}(start, 4)
            """, mode, vm =>
        {
            Assert.Equal(40404, vm.GetGlobalVariable("before"));
            Assert.Equal(60606, vm.GetGlobalVariable("result"));
            Assert.Equal(80808, vm.GetGlobalVariable("again"));
            // 即时策略：预热两次各至少 6 次进入，并发开启前再有 3 次，方法入口每次另加 1 次；
            // 入口函数没有编译就达不到下限。
            Assert.InRange(vm.GetJitSnapshot().DelegateExecutions, minimumDelegates, long.MaxValue);
        });
    }

    [Theory]
    [InlineData("eager")]
    [InlineData("adaptive")]
    public void ImportedClassAlias_IsAcceptedByCompiledDirectCall(string mode)
    {
        RunWithModule("tier_alias", """
            class Plain { public size:int <- 3 }
            """, """
            import { Plain as P } from "tier_alias"
            func measure(p:P):int { return p.size }
            func run():int {
                p <- P()
                return measure(p) + measure(p)
            }
            result <- run()
            """, mode, vm =>
        {
            Assert.Equal(6, vm.GetGlobalVariable("result"));
            Assert.InRange(vm.GetJitSnapshot().DelegateExecutions, 2, long.MaxValue);
        });
    }

    [Fact]
    public void ModuleVm_InheritsPolicyWithIndependentProfile()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "tier_fixture.old8"), """
                func twice(x:int):int { return x * 2 }
                ready <- twice(4) + twice(5)
                """);
            var file = VmTieringHarness.Compile("""
                import { ready } from "tier_fixture"
                func twice(x:int):int { return x * 3 }
                result <- ready + twice(1)
                """);

            var built = new List<string>();
            var vm = VM.Create(file, VmTieringHarness.Adaptive(2) with { BeforeBuild = f => built.Add(f.Name) },
                directory.FullName);
            vm.Execute();
            Assert.Equal(21, vm.GetGlobalVariable("result"));
            // 只有模块初始化虚拟机里的 twice 达到两次；主虚拟机的同名函数保持冷态。
            Assert.Equal(["twice"], built);
            Assert.Equal(1, vm.GetJitSnapshot().Find("twice")!.Entries);
            Assert.Equal(0, vm.GetJitSnapshot().CompileAttempts);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void DefaultConstructor_KeepsEagerPolicy()
    {
        Assert.Equal(VmJitMode.Eager, new VM(Compile()).GetJitSnapshot().Mode);
    }

    private static VmJitPolicy Policy(string mode) => mode switch
    {
        "off" => VmJitPolicy.Off,
        "eager" => VmJitPolicy.Eager,
        _ => VmTieringHarness.Adaptive(1)
    };

    private static void RunWithModule(string name, string module, string main, string mode, Action<VM> verify)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, $"{name}.old8"), module);
            var vm = VM.Create(VmTieringHarness.Compile(main), Policy(mode), directory.FullName);
            vm.Output = TextWriter.Null;
            vm.Execute();
            verify(vm);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void AssertNoCompiledCode(VM vm)
    {
        var snapshot = vm.GetJitSnapshot();
        Assert.Equal(0, snapshot.CompileAttempts);
        Assert.Equal(0, snapshot.DelegateExecutions);
    }
}
