using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.Concurrency;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Concurrency;

/// <summary>
/// VM 线程生命周期、组合方法兼容性与 GC 自动回收回归测试
/// </summary>
[Collection("Sequential")]
public class VMThreadLifecycleAndReclamationTests
{
    private static VM ExecuteVm(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        var bytecodeFile = new BytecodeCompiler().Compile(ast);
        var vm = new VM(bytecodeFile);
        vm.Execute();
        return vm;
    }

    private static int GetInt(object? value) => value switch
    {
        int i => i,
        long l => (int)l,
        IntLangValue ilv => ilv.Value,
        _ => Convert.ToInt32(value)
    };

    private static void ForceFullGc()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
    }

    [Fact]
    public void Spawn_RepeatedJoinAndIsAliveAfterJoin_WorksConsistently()
    {
        var vm = ExecuteVm("""
            func compute(x:int) -> int {
                return x * 3
            }

            t <- spawn(compute, 14)
            t.Start()
            r1 <- t.Join()
            r2 <- t.Join()
            aliveAfter <- t.IsAlive()
            """);

        Assert.Equal(42, GetInt(vm.GetGlobalVariable("r1")));
        Assert.Equal(42, GetInt(vm.GetGlobalVariable("r2")));
        Assert.Equal(false, vm.GetGlobalVariable("aliveAfter"));
    }

    [Fact]
    public void Spawn_RetryAfterJoinAndChainedRetry_ReExecutesPayload()
    {
        var vm = ExecuteVm("""
            counter <- AtomicIntCreate(0)
            func step() -> int {
                return AtomicIntIncrement(counter)
            }

            t <- spawn(step)
            t.Start()
            first <- t.Join()

            t2 <- t.Retry(1)
            t2.Start()
            second <- t2.Join()

            t3 <- t2.Retry(1)
            t3.Start()
            third <- t3.Join()

            AtomicIntDispose(counter)
            """);

        Assert.Equal(1, GetInt(vm.GetGlobalVariable("first")));
        Assert.Equal(2, GetInt(vm.GetGlobalVariable("second")));
        Assert.Equal(3, GetInt(vm.GetGlobalVariable("third")));
    }

    [Fact]
    public void Spawn_RetrySucceedsAfterTransientFailures()
    {
        var vm = ExecuteVm("""
            attempts <- AtomicIntCreate(0)
            func flaky() -> int {
                n <- AtomicIntIncrement(attempts)
                if n < 3 {
                    throw "transient failure"
                }
                return 99
            }

            t <- spawn(flaky)
            r <- t.Retry(3)
            r.Start()
            result <- r.Join()
            totalAttempts <- AtomicIntGet(attempts)
            AtomicIntDispose(attempts)
            """);

        Assert.Equal(99, GetInt(vm.GetGlobalVariable("result")));
        Assert.Equal(3, GetInt(vm.GetGlobalVariable("totalAttempts")));
    }

    [Fact]
    public void Spawn_ThenWithTimeoutAndCancel_WorkWithManagedOwnership()
    {
        var vm = ExecuteVm("""
            func baseWork(x:int) -> int {
                return x + 10
            }
            func doubleWork(x:int) -> int {
                return x * 2
            }

            t1 <- spawn(baseWork, 5)
            t1.Start()
            t2 <- t1.Then((v) -> spawn(doubleWork, v))
            t2.Start()
            thenResult <- t2.Join()

            t3 <- spawn(baseWork, 7)
            t3.Start()
            t4 <- t3.WithTimeout(2000)
            t4.Start()
            timeoutOkResult <- t4.Join()

            t5 <- spawn(baseWork, 1)
            t5.Cancel()
            t5.Start()
            cancelCaught <- false
            try {
                t5.Join()
            } catch (e) {
                cancelCaught <- true
            }
            """);

        Assert.Equal(30, GetInt(vm.GetGlobalVariable("thenResult")));
        Assert.Equal(17, GetInt(vm.GetGlobalVariable("timeoutOkResult")));
        Assert.Equal(true, vm.GetGlobalVariable("cancelCaught"));
    }

    [Fact]
    public void Spawn_ExplicitDispose_InvalidatesSubsequentAccess()
    {
        var vm = ExecuteVm("""
            func work() -> int { return 7 }
            t <- spawn(work)
            t.Start()
            before <- t.Join()
            t.Dispose()

            joinAfterDisposeFailed <- false
            try {
                t.Join()
            } catch (e) {
                joinAfterDisposeFailed <- true
            }
            """);

        Assert.Equal(7, GetInt(vm.GetGlobalVariable("before")));
        Assert.Equal(true, vm.GetGlobalVariable("joinAfterDisposeFailed"));
    }

    [Fact]
    public void Spawn_UsingStatement_DisposesThreadAutomatically()
    {
        var vm = ExecuteVm("""
            func work() -> int { return 21 }
            result <- 0
            using t <- spawn(work) {
                t.Start()
                result <- t.Join()
            }
            """);

        Assert.Equal(21, GetInt(vm.GetGlobalVariable("result")));
    }

    [Fact]
    public void Spawn_FireAndForgetWithoutJoin_CompletesSafely()
    {
        var vm = ExecuteVm("""
            done <- AtomicIntCreate(0)
            latch <- CountDownLatchCreate(8)
            func worker() -> void {
                AtomicIntIncrement(done)
                CountDownLatchCountDown(latch)
            }

            for i <- 0, i < 8, i <- i + 1 {
                t <- spawn(worker)
                t.Start()
            }

            CountDownLatchWait(latch)
            completed <- AtomicIntGet(done)
            CountDownLatchDispose(latch)
            AtomicIntDispose(done)
            """);

        Assert.Equal(8, GetInt(vm.GetGlobalVariable("completed")));
    }

    [Fact]
    public void Spawn_CompletedAndUnstartedThreads_AreReclaimedByGcWithoutDispose()
    {
        var (completedRef, unstartedRef) = CreateCompletedAndUnstartedThreadWeakRefs();

        // Join() 由 RunCore() 在退出栈帧前唤醒，工作线程退栈可能需要数微秒，循环触发 Full GC 等待回收
        var reclaimed = SpinWait.SpinUntil(() =>
        {
            ForceFullGc();
            return !completedRef.TryGetTarget(out _) && !unstartedRef.TryGetTarget(out _);
        }, millisecondsTimeout: 2000);

        Assert.True(reclaimed,
            $"VMThreadLangValue 未被 GC 回收: completedAlive={completedRef.TryGetTarget(out _)}, unstartedAlive={unstartedRef.TryGetTarget(out _)}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference<VMThreadLangValue> Completed, WeakReference<VMThreadLangValue> Unstarted)
        CreateCompletedAndUnstartedThreadWeakRefs()
    {
        var vm = ExecuteVm("""
            func work() -> int { return 123 }
            completedThread <- spawn(work)
            completedThread.Start()
            r <- completedThread.Join()
            unstartedThread <- spawn(work)
            """);

        var completed = Assert.IsType<VMThreadLangValue>(vm.GetGlobalVariable("completedThread"));
        var unstarted = Assert.IsType<VMThreadLangValue>(vm.GetGlobalVariable("unstartedThread"));
        return (new WeakReference<VMThreadLangValue>(completed), new WeakReference<VMThreadLangValue>(unstarted));
    }

    [Fact]
    public void VMThreadWrapper_ClearsDelegateAfterCompletion_ReleasingCapturedObjects()
    {
        var (wrapper, capturedRef) = CreateWrapperWithCapturedPayload();
        wrapper.Start();
        var result = wrapper.Join();
        Assert.Equal(1024, result);

        ForceFullGc();

        // 即使 wrapper 本身仍被强引用，其执行委托捕获的大对象也应已被释放
        Assert.False(capturedRef.TryGetTarget(out _), "VMThreadWrapper 执行完毕后应清空入口委托，释放捕获对象");
        GC.KeepAlive(wrapper);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (VMThreadWrapper Wrapper, WeakReference<byte[]> CapturedRef) CreateWrapperWithCapturedPayload()
    {
        var buffer = new byte[1024];
        var weakRef = new WeakReference<byte[]>(buffer);
        var wrapper = new VMThreadWrapper(() => buffer.Length);
        return (wrapper, weakRef);
    }

    [Fact]
    public void ResourceManager_RawThreadIdPath_RemainsCompatibleAndShutdownClearsPayloads()
    {
        var id = ResourceManager.CreateThread(() => { });
        ResourceManager.RegisterThreadPayload(id, "dummy-func", [1, 2]);
        Assert.True(ResourceManager.TryGetThreadPayload(id, out var funcObj, out var args));
        Assert.Equal("dummy-func", funcObj);
        Assert.Equal(2, args.Length);

        ResourceManager.StartThread(id);
        ResourceManager.JoinThread(id);
        Assert.False(ResourceManager.IsThreadAlive(id));

        ResourceManager.Shutdown();
        Assert.False(ResourceManager.TryGetThreadPayload(id, out _, out _));
        Assert.Throws<ArgumentException>(() => ResourceManager.JoinThread(id));
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void Spawn_RepeatedJoinWithoutDispose_DoesNotLeakManagedHeap()
    {
        const string code = """
            func work(x:int) -> int {
                return x + 1
            }

            sum <- 0
            for i <- 0, i < 400, i <- i + 1 {
                t <- spawn(work, i)
                t.Start()
                sum <- sum + t.Join()
            }
            """;

        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        var bytecodeFile = new BytecodeCompiler().Compile(ast);

        // 预热
        new VM(bytecodeFile).Execute();
        ForceFullGc();
        var baselineBytes = GC.GetTotalMemory(forceFullCollection: true);

        // 连续运行 5 轮（共 2,000 个 spawn 线程，均不显式 Dispose）
        for (var round = 0; round < 5; round++)
        {
            var vm = new VM(bytecodeFile);
            vm.Execute();
            Assert.Equal(80_200, GetInt(vm.GetGlobalVariable("sum")));
        }

        ForceFullGc();
        var afterBytes = GC.GetTotalMemory(forceFullCollection: true);
        var deltaBytes = Math.Max(0, afterBytes - baselineBytes);

        // 修复前每线程泄漏 ~2.2 KB（2,000 线程 > 4.4 MB）；修复后稳定存活增量应远低于 2 MB 粗阈值
        Assert.True(deltaBytes < 2 * 1024 * 1024,
            $"2,000 次 spawn+Join 后托管存活堆增长过大: {deltaBytes:N0} B (baseline={baselineBytes:N0}, after={afterBytes:N0})");
    }
}
