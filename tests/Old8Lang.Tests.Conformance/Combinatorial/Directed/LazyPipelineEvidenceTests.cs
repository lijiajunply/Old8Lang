using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.Error;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.TypeSystem;
using Xunit.Abstractions;
using System.Globalization;

namespace Old8Lang.Tests.Conformance.Combinatorial.Directed;

/// <summary>
/// P6 证据测量：冷/热启动拆分、进程级 GC 分配字节、释放后存活、吞吐/延迟与编译耗时。
/// 仅输出实测数字并断言宽裕的结构性边界，不对性能做超出测量值的宣称。
/// 分配计数使用 <see cref="GC.GetTotalAllocatedBytes(bool)"/>（进程级、跨线程），
/// 不使用 <see cref="GC.GetAllocatedBytesForCurrentThread"/> 冒充异步分配。
/// </summary>
[Trait("Category", "Performance")]
public class LazyPipelineEvidenceTests
{
    private readonly ITestOutputHelper _output;

    public LazyPipelineEvidenceTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private const string LazyTake10Code = """
        func gen() {
            i <- 1
            while i <= 200000 {
                yield i
                i <- i + 1
            }
        }
        evens <- Where(gen(), (x) -> x % 2 == 0)
        head <- ToList(Take(evens, 10))
        Assert.Equal(10, head.Count())
        Assert.Equal(2, head[0])
        Assert.Equal(20, head[9])
        """;

    private const string EagerFullConsumeCode = """
        func gen() {
            i <- 1
            while i <= 200000 {
                yield i
                i <- i + 1
            }
        }
        evens <- Where(gen(), (x) -> x % 2 == 0)
        all <- ToList(evens)
        Assert.Length(all, 100000)
        """;

    private const string AsyncParallelMapCode = """
        xs <- [1~64]
        result <- await ToListAsync(ParallelMap(xs, async (x) -> x * 2, 4, 8, true))
        Assert.Equal(64, result.Count())
        Assert.Equal(2, result[0])
        Assert.Equal(128, result[63])
        """;

    [Fact]
    public void Interpreter_ColdParseVsHotExecution_LazyTake10()
    {
        var coldRunTimes = new List<double>();
        var parseTimes = new List<double>();
        var coldFirstRunTimes = new List<double>();
        var coldHostTimes = new List<double>();

        for (var round = 0; round < 3; round++)
        {
            var hostWatch = Stopwatch.StartNew();
            var host = new Old8HostBuilder().Build();
            var interpreter = host.CreateInterpreter();
            hostWatch.Stop();
            coldHostTimes.Add(hostWatch.Elapsed.TotalMilliseconds);

            var parseWatch = Stopwatch.StartNew();
            var ast = interpreter.Build(LazyTake10Code);
            parseWatch.Stop();
            parseTimes.Add(parseWatch.Elapsed.TotalMilliseconds);

            var runWatch = Stopwatch.StartNew();
            ast.Run(interpreter.Manager);
            runWatch.Stop();
            coldFirstRunTimes.Add(runWatch.Elapsed.TotalMilliseconds);

            coldRunTimes.Add(hostWatch.Elapsed.TotalMilliseconds + parseWatch.Elapsed.TotalMilliseconds
                + runWatch.Elapsed.TotalMilliseconds);
        }

        var hotHost = new Old8HostBuilder().Build();
        var hotInterpreter = hotHost.CreateInterpreter();
        var hotAst = hotInterpreter.Build(LazyTake10Code);
        hotAst.Run(hotInterpreter.Manager);

        var hotRunTimes = new List<double>();
        for (var round = 0; round < 5; round++)
        {
            var watch = Stopwatch.StartNew();
            hotAst.Run(hotInterpreter.Manager);
            watch.Stop();
            hotRunTimes.Add(watch.Elapsed.TotalMilliseconds);
        }

        var hotSamples = hotRunTimes.Skip(1).ToList();
        _output.WriteLine(
            $"冷路径(主机+解释器)={Fmt(coldHostTimes)}ms 解析={Fmt(parseTimes)}ms 首次执行={Fmt(coldFirstRunTimes)}ms 合计中位={Median(coldRunTimes):F2}ms");
        _output.WriteLine(
            $"热执行(已解析, 同一解释器) rounds={Fmt(hotRunTimes)}ms 中位(含首轮)={Median(hotRunTimes):F2}ms 中位(去首轮)={Median(hotSamples):F2}ms");
        _output.WriteLine(
            $"取前10延迟: 冷首次={Median(coldFirstRunTimes):F2}ms 热中位={Median(hotSamples):F2}ms");

        Assert.True(Median(hotSamples) > 0);
    }

    [Fact]
    public void LazyTake10_AllocationAndThroughput_VsEagerFullConsume()
    {
        var lazyAlloc = new List<long>();
        var eagerAlloc = new List<long>();
        var lazyTimes = new List<double>();
        var eagerTimes = new List<double>();

        for (var round = 0; round < 3; round++)
        {
            var lazy = MeasureRun(LazyTake10Code);
            var eager = MeasureRun(EagerFullConsumeCode);
            lazyAlloc.Add(lazy.AllocatedBytes);
            eagerAlloc.Add(eager.AllocatedBytes);
            lazyTimes.Add(lazy.ElapsedMs);
            eagerTimes.Add(eager.ElapsedMs);
        }

        var lazyMedian = Median(lazyAlloc);
        var eagerMedian = Median(eagerAlloc);
        var throughput = 200000.0 / Math.Max(1.0, Median(eagerTimes)) * 1000.0;

        _output.WriteLine(
            $"惰性 Take(10) 进程级分配={string.Join(", ", lazyAlloc)}B 中位={lazyMedian}B ({lazyMedian / 1024.0 / 1024.0:F2}MB)");
        _output.WriteLine(
            $"立即全量(生成器 200000) 进程级分配={string.Join(", ", eagerAlloc)}B 中位={eagerMedian}B ({eagerMedian / 1024.0 / 1024.0:F2}MB)");
        _output.WriteLine(
            $"分配比(立即/惰性)={eagerMedian / (double)Math.Max(1, lazyMedian):F1}x 惰性耗时={string.Join(", ", lazyTimes.Select(t => t.ToString("F2", CultureInfo.InvariantCulture)))}ms 立即耗时={string.Join(", ", eagerTimes.Select(t => t.ToString("F2", CultureInfo.InvariantCulture)))}ms");
        _output.WriteLine($"全量消费吞吐(中位)={throughput:F0} 元素/秒");

        Assert.True(lazyMedian * 20 < eagerMedian);
        Assert.True(lazyMedian < 32L * 1024 * 1024);
    }

    [Fact]
    public void LazyFullConsume_RetainedMemoryBounded_AndReleasesAfterDrop()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var baseline = GC.GetTotalMemory(true);

        var result = MeasureRun(EagerFullConsumeCode);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var peak = GC.GetTotalMemory(true);
        var retained = Math.Max(0, peak - baseline);
        _output.WriteLine(
            $"全量消费 200000 元素: 分配={result.AllocatedBytes}B 执行={result.ElapsedMs:F2}ms 强制 GC 后保留={retained}B ({retained / 1024.0 / 1024.0:F2}MB)");
        Assert.True(retained < 64L * 1024 * 1024);
    }

    [Fact]
    public void LazySequenceValue_ReleasesAfterInterpreterDrops()
    {
        var (weak, weakManager) = CreateLazyValueAndDrop();

        // 两个既有进程级静态根会保留最近一次解析/初始化的解释器，与惰性序列无关：
        // TypeChecker 以 [ThreadStatic] 持有最近初始化的管理器；Build 会把解释器写入
        // Old8Exception.CurrentSourceContextProvider（用于错误窗口呈现）。显式中和后判定弱引用。
        TypeChecker.Initialize(new VariateManager { StandardLibraries = StandardLibraryCatalog.Empty });
        Old8Exception.CurrentSourceContextProvider = null;

        for (var attempt = 0; attempt < 5 && (weak.IsAlive || weakManager.IsAlive); attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        _output.WriteLine($"解释器与变量作用域释放并强制 GC 后，惰性序列仍存活={weak.IsAlive} 管理器仍存活={weakManager.IsAlive}");
        Assert.False(weakManager.IsAlive);
        Assert.False(weak.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference LazyValue, WeakReference Manager) CreateLazyValueAndDrop()
    {
        var host = new Old8HostBuilder().Build();
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build("seq <- Take((x for x in [1~1000]), 5)");
        ast.Run(interpreter.Manager);
        var value = interpreter.Manager.GetValue(new LangId("seq"));
        Assert.NotNull(value); Assert.NotNull(value);
        return (new WeakReference(value), new WeakReference(interpreter.Manager));
    }

    [Fact]
    public void LazySequenceValue_ReleasesWhileHostManagerStaysAlive()
    {
        var (weakSeq, manager) = CreateFunctionScopedLazyValueAndDropKeepingManager();

        TypeChecker.Initialize(new VariateManager { StandardLibraries = StandardLibraryCatalog.Empty });
        Old8Exception.CurrentSourceContextProvider = null;

        for (var attempt = 0; attempt < 5 && weakSeq.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        _output.WriteLine($"宿主管理器存活期间，已丢弃的惰性序列仍存活={weakSeq.IsAlive}");
        GC.KeepAlive(manager);
        Assert.False(weakSeq.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Seq, object Manager) CreateFunctionScopedLazyValueAndDropKeepingManager()
    {
        var host = new Old8HostBuilder().Build();
        var interpreter = host.CreateInterpreter();
        interpreter.Build("""
            func makeSeq() {
                seq <- Take((x for x in [1~1000]), 5)
                return seq
            }
            seq <- makeSeq()
            ToList(seq)
            """).Run(interpreter.Manager);

        var value = interpreter.Manager.GetValue(new LangId("seq"));
        Assert.NotNull(value); Assert.NotNull(value);
        var weak = new WeakReference(value);

        // 移除语言层最后一个强引用，宿主管理器本身继续保持存活
        interpreter.Build("del seq").Run(interpreter.Manager);
        return (weak, interpreter.Manager);
    }

    [Fact]
    public void LongLivedHost_BatchCreateRelease_DoesNotAccumulateFrameListeners()
    {
        var host = new Old8HostBuilder().Build();
        var interpreter = host.CreateInterpreter();
        interpreter.Build("""
            func makeAndConsume() {
                seq <- Take((x for x in [1~50]), 3)
                count <- ToList(seq).Count()
            }
            """).Run(interpreter.Manager);
        var call = interpreter.Build("makeAndConsume()");

        const int batches = 500;
        for (var i = 0; i < batches; i++)
        {
            call.Run(interpreter.Manager);
        }

        var manager = interpreter.Manager;
        var listenersField = typeof(VariateManager).GetField("_framePoppingListeners",
            BindingFlags.Instance | BindingFlags.NonPublic);
        var capturedFrameField = typeof(VariateManager).GetField("_capturedFrame",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(listenersField); Assert.NotNull(listenersField);
        Assert.NotNull(capturedFrameField); Assert.NotNull(capturedFrameField);

        var listeners = (System.Collections.IList)listenersField.GetValue(manager)!;
        var capturedFrame = capturedFrameField.GetValue(manager);

        _output.WriteLine(
            $"长寿命宿主批量创建/释放 {batches} 次后：帧出栈监听器={listeners.Count}，捕获环境={(capturedFrame is null ? "已解绑" : "仍保留")}");
        Assert.Empty(listeners);
        Assert.Null(capturedFrame);
    }

    [Fact]
    public void AsyncParallelMap_ProcessWideAllocationAndLatency()
    {
        var allocations = new List<long>();
        var times = new List<double>();

        for (var round = 0; round < 3; round++)
        {
            var result = MeasureRun(AsyncParallelMapCode);
            allocations.Add(result.AllocatedBytes);
            times.Add(result.ElapsedMs);
        }

        _output.WriteLine(
            "异步 ParallelMap(64 项, 并发 4, 容量 8, 有序) 进程级分配=" +
            $"{string.Join(", ", allocations)}B 中位={Median(allocations)}B ({Median(allocations) / 1024.0 / 1024.0:F2}MB)");
        _output.WriteLine(
            $"异步耗时={string.Join(", ", times.Select(t => t.ToString("F2", CultureInfo.InvariantCulture)))}ms 中位={Median(times):F2}ms 单项延迟约={Median(times) / 64.0:F3}ms");
        _output.WriteLine("说明：分配计数为进程级 GC 总量（含线程池工作线程），未使用线程局部计数。");

        Assert.True(Median(allocations) > 0);
    }

    [Fact]
    public void CompileTimes_ILAndBytecode_ForLazyTake10()
    {
        var ilHost = new Old8HostBuilder().Build();
        var ilInterpreter = ilHost.CreateInterpreter();
        var ilAst = ilInterpreter.Build(LazyTake10Code);
        var ilWatch = Stopwatch.StartNew();
        var ilAction = Compiler.Compiler.Compile(ilAst, "p6-evidence-il", ilInterpreter);
        ilWatch.Stop();
        ilAction();

        var vmHost = new Old8HostBuilder().Build();
        var vmInterpreter = vmHost.CreateInterpreter();
        var vmAst = vmInterpreter.Build(LazyTake10Code);
        var vmWatch = Stopwatch.StartNew();
        var bytecode = vmHost.CreateBytecodeCompiler().Compile(vmAst);
        Assert.NotEmpty(bytecode.Functions);
        vmWatch.Stop();
        vmHost.CreateVirtualMachine(bytecode).Execute();

        var parseWatch = Stopwatch.StartNew();
        _ = new Old8HostBuilder().Build().CreateInterpreter().Build(LazyTake10Code);
        parseWatch.Stop();

        _output.WriteLine($"解析={parseWatch.Elapsed.TotalMilliseconds:F2}ms IL编译={ilWatch.Elapsed.TotalMilliseconds:F2}ms VM字节码编译={vmWatch.Elapsed.TotalMilliseconds:F2}ms");
    }

    private static (long AllocatedBytes, double ElapsedMs) MeasureRun(string code)
    {
        var host = new Old8HostBuilder().Build();
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(code);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var before = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        ast.Run(interpreter.Manager);
        watch.Stop();
        var after = GC.GetTotalAllocatedBytes(true);

        GC.KeepAlive(ast);
        return (Math.Max(0, after - before), watch.Elapsed.TotalMilliseconds);
    }

    private static string Fmt(IEnumerable<double> values) =>
        string.Join(", ", values.Select(v => v.ToString("F2", CultureInfo.InvariantCulture)));

    private static double Median(IReadOnlyList<double> values)
    {
        var ordered = values.OrderBy(v => v).ToList();
        return ordered.Count == 0 ? 0 : ordered[ordered.Count / 2];
    }

    private static long Median(IReadOnlyList<long> values)
    {
        var ordered = values.OrderBy(v => v).ToList();
        return ordered.Count == 0 ? 0 : ordered[ordered.Count / 2];
    }
}
