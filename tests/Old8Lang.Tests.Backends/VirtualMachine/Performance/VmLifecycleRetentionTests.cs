using System.Runtime.CompilerServices;
using Old8Lang.Bytecode;
using Old8Lang.Concurrency;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;
using VmEngine = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Performance;

/// <summary>
/// 阶段 1 独立生命周期与引用清理回归测试：
/// 验证重复 VM 执行、逃逸闭包、池化帧/槽位、指令内联缓存与并发线程资源不滞留对象。
/// </summary>
[Collection("Sequential")]
public class VmLifecycleRetentionTests
{
    private static Old8Host CreateHost()
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        return builder.Build();
    }

    [Fact]
    public void RepeatedVmExecution_WithClosuresAndCaches_DoesNotRetainOldVmInstances()
    {
        var host = CreateHost();
        const string code = """
            class Box {
                public v:int <- 0
                func init(x:int) -> void {
                    this.v <- x
                }
                public func get() -> int {
                    return this.v
                }
            }

            func makeAdder(seed:int) -> object {
                b:Box <- Box(seed)
                return (x:int) -> {
                    return x + b.get()
                }
            }

            fn <- makeAdder(41)
            result:int <- fn(1)
            """;

        var ast = host.CreateInterpreter().Build(code);
        var bytecode = host.CreateBytecodeCompiler().Compile(ast);

        var weakVms = new List<WeakReference>();
        var weakClosures = new List<WeakReference>();

        RunIsolatedVmBatch(host, bytecode, 30, weakVms, weakClosures);

        // 再执行一次新 VM，覆盖指令上的最后一个单槽 InlineCache / CachedGlobalSlot，
        // 避免最后一次执行刚巧挂在 Instruction 缓存上。
        RunSingleVm(host, bytecode);

        for (int i = 0; i < 4; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }

        int aliveVms = weakVms.Count(static wr => wr.IsAlive);
        int aliveClosures = weakClosures.Count(static wr => wr.IsAlive);

        Assert.Equal(0, aliveVms);
        Assert.Equal(0, aliveClosures);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunIsolatedVmBatch(
        Old8Host host,
        BytecodeFile bytecode,
        int count,
        List<WeakReference> weakVms,
        List<WeakReference> weakClosures)
    {
        for (int i = 0; i < count; i++)
        {
            var vm = host.CreateVirtualMachine(bytecode);
            vm.Execute();
            Assert.Equal(42, vm.GetGlobalVariable("result"));
            var closure = vm.GetGlobalVariable("fn");
            Assert.NotNull(closure);
            weakVms.Add(new WeakReference(vm));
            weakClosures.Add(new WeakReference(closure));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunSingleVm(Old8Host host, BytecodeFile bytecode)
    {
        var vm = host.CreateVirtualMachine(bytecode);
        vm.Execute();
        Assert.Equal(42, vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void ThreadAndChannelLifecycle_ReleasesAllTrackedConcurrencyResources()
    {
        var host = CreateHost();
        const string code = """
            ch <- ChannelCreateBounded(64)
            done <- AtomicIntCreate(0)
            func worker(n:int) -> void {
                i:int <- 0
                while i < n {
                    ChannelSend(ch, i)
                    i <- i + 1
                }
                AtomicIntIncrement(done)
                ChannelClose(ch)
            }
            func reader() -> void {
                while true {
                    v <- null
                    try { v <- ChannelTryReceive(ch, 50) } catch { break }
                    if v == null && AtomicIntGet(done) == 1 { break }
                }
            }
            p <- spawn(worker, 200)
            c <- spawn(reader)
            p.Start()
            c.Start()
            p.Join()
            c.Join()
            AtomicIntDispose(done)
            ChannelDispose(ch)
            result:int <- 1
            """;

        var ast = host.CreateInterpreter().Build(code);
        var bytecode = host.CreateBytecodeCompiler().Compile(ast);

        var before = ResourceManager.GetActiveResourceSnapshot();

        for (int i = 0; i < 20; i++)
        {
            var vm = host.CreateVirtualMachine(bytecode);
            vm.Execute();
            Assert.Equal(1, vm.GetGlobalVariable("result"));
        }

        var after = ResourceManager.GetActiveResourceSnapshot();

        // 快照是进程级全局状态：其他集合的并发资源可能在 before/after 之间被清理而减少。
        // 本用例要证明的是「不新增滞留资源」，因此逐项断言不超过基线，而不是要求完全相等。
        AssertSnapshotDidNotGrow(before, after);
    }

    private static void AssertSnapshotDidNotGrow(ResourceSnapshot before, ResourceSnapshot after)
    {
        Assert.True(after.Threads <= before.Threads, $"线程资源泄漏: {before.Threads} -> {after.Threads}");
        Assert.True(after.ThreadPayloads <= before.ThreadPayloads, $"线程负载泄漏: {before.ThreadPayloads} -> {after.ThreadPayloads}");
        Assert.True(after.Channels <= before.Channels, $"通道泄漏: {before.Channels} -> {after.Channels}");
        Assert.True(after.AtomicInts <= before.AtomicInts, $"原子整数泄漏: {before.AtomicInts} -> {after.AtomicInts}");
        Assert.True(after.Mutexes <= before.Mutexes, $"互斥量泄漏: {before.Mutexes} -> {after.Mutexes}");
        Assert.True(after.Semaphores <= before.Semaphores, $"信号量泄漏: {before.Semaphores} -> {after.Semaphores}");
        Assert.True(after.ReadWriteLocks <= before.ReadWriteLocks, $"读写锁泄漏: {before.ReadWriteLocks} -> {after.ReadWriteLocks}");
        Assert.True(after.CountDownLatches <= before.CountDownLatches, $"倒计数闩锁泄漏: {before.CountDownLatches} -> {after.CountDownLatches}");
        Assert.True(after.CyclicBarriers <= before.CyclicBarriers, $"循环屏障泄漏: {before.CyclicBarriers} -> {after.CyclicBarriers}");
        Assert.True(after.CancellationTokenSources <= before.CancellationTokenSources, $"取消令牌源泄漏: {before.CancellationTokenSources} -> {after.CancellationTokenSources}");
        Assert.True(after.TotalTrackedResources <= before.TotalTrackedResources, $"并发资源总数泄漏: {before.TotalTrackedResources} -> {after.TotalTrackedResources}");
    }

    [Fact]
    public void SharedBytecodeAcrossDifferentHosts_DoesNotLeakGlobalSlotsOrInlineCaches()
    {
        var hostA = CreateHost();
        var hostB = CreateHost();

        const string code = """
            g:int <- 10
            func compute(x:int) -> int {
                g <- g + x
                return g
            }
            result:int <- compute(5)
            """;

        var ast = hostA.CreateInterpreter().Build(code);
        var bytecode = hostA.CreateBytecodeCompiler().Compile(ast);

        var vmA = hostA.CreateVirtualMachine(bytecode);
        var vmB = hostB.CreateVirtualMachine(bytecode);

        vmA.Execute();
        Assert.Equal(15, vmA.GetGlobalVariable("result"));
        Assert.Equal(15, vmA.GetGlobalVariable("g"));

        vmB.Execute();
        Assert.Equal(15, vmB.GetGlobalVariable("result"));
        Assert.Equal(15, vmB.GetGlobalVariable("g"));

        // 再次调用 vmA 的 compute 函数，确认 vmA 全局状态变化不会污染 vmB
        vmA.Execute();
        Assert.Equal(15, vmA.GetGlobalVariable("g"));
        Assert.Equal(15, vmB.GetGlobalVariable("g"));
    }
}
