using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Compiler.Verification;
using Old8Lang.Interpreter;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Backends.Compiler.Async;

/// <summary>
/// B2：await 受控交错矩阵与失败探针。
/// 宿主侧用 TaskCompletionSource/Barrier 控制完成时机，环形记录调用、分支、线程与结果；
/// 失败时把 seed、源码、MoveNext 反汇编与事件环落盘，便于固定 seed 重放。
/// </summary>
[Collection("Sequential")]
public sealed partial class AwaitInterleavingMatrixTests : IDisposable
{
    private const string Source = """
        async func fastTask(signal:object) -> string { await signal; return "fast" }
        async func slowTask(signal:object) -> string { await signal; return "slow" }
        async func choose(useFast:bool, fast:object, slow:object) -> string {
            // 分支内首次赋值属于块作用域（与解释器/VM 一致），先声明函数级变量再在分支里写穿。
            result <- ""
            if useFast { result <- await fastTask(fast) }
            else { result <- await slowTask(slow) }
            return result
        }
        async func outer(useFast:bool, fast:object, slow:object) -> string {
            merged <- await choose(useFast, fast, slow)
            return "outer:" + merged
        }
        """;

    private readonly string _tempDir;
    private readonly ITestOutputHelper _output;
    private readonly AssemblyLoadContext _context;
    private readonly Assembly _assembly;
    private readonly MethodInfo _choose;
    private readonly MethodInfo _outer;
    private readonly string _moveNextIl;
    private readonly int _seed;
    private bool _probeEnabled;
    private readonly EventRing _ring = new(capacity: 4096);
    private readonly ConcurrentDictionary<string, int> _outcomes = new();
    private int _invocationCounter;
    private int _instanceCounter;

    public AwaitInterleavingMatrixTests(ITestOutputHelper output)
    {
        _output = output;
        _tempDir = Path.Combine(Path.GetTempPath(), $"old8_await_matrix_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _seed = int.TryParse(Environment.GetEnvironmentVariable("O8_AWAIT_SEED"), out var seed)
            ? seed
            : 20261205;
        _probeEnabled = Environment.GetEnvironmentVariable("O8_AWAIT_PROBE") is not "0";

        string path = Path.Combine(_tempDir, "AwaitMatrix.dll");
        var result = PersistedIlCompiler.CompileToDll(Source, new DllCompilationOptions
        {
            OutputPath = path,
            OutputKind = DllOutputKind.ClassLibrary
        }, new LangInterpreter());
        Assert.True(result.Success, result.ErrorMessage);

        _context = new AssemblyLoadContext($"AwaitMatrix-{Guid.NewGuid():N}", isCollectible: true);
        _assembly = _context.LoadFromAssemblyPath(path);
        var programType = _assembly.GetType("Old8Program")!;
        _choose = programType.GetMethod("choose")!;
        _outer = programType.GetMethod("outer")!;

        var stateMachine = FindStateMachine("choose");
        var moveNext = stateMachine.GetMethod("MoveNext",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            ?? stateMachine.GetMethod("System.Runtime.CompilerServices.IAsyncStateMachine.MoveNext",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(moveNext);
        _moveNextIl = IlDisassembler.Disassemble(moveNext);
    }

    public void Dispose()
    {
        _context.Unload();
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 临时目录清理占用不影响测试结论
        }
    }

    private static bool IsRoslynEngine =>
        Old8Lang.Compiler.Compiler.ResolveIlEngine() == Old8Lang.Runtime.Contracts.IlEngineKind.RoslynCSharp;

    private Type FindStateMachine(string functionName)
    {
        if (IsRoslynEngine)
        {
            var generated = _assembly.GetTypes().FirstOrDefault(t =>
                t.Name.StartsWith($"<__fn_{functionName}>d__", StringComparison.Ordinal));
            if (generated is not null) return generated;
            return _assembly.GetTypes().Single(t =>
                t.Name.StartsWith($"<{functionName}>d__", StringComparison.Ordinal));
        }

        return _assembly.GetTypes().Single(t =>
            t.Name.StartsWith($"AsyncStateMachine_{functionName}_", StringComparison.Ordinal));
    }

    [Fact]
    public void StateMachine_StaticShape_HasUniqueStateAndAwaiterSlots()
    {
        var type = FindStateMachine("choose");
        if (IsRoslynEngine)
        {
            AssertRoslynStateMachineShape(type);
            WriteMoveNextIl();
            return;
        }

        Assert.NotNull(type.GetField("<>1__state"));
        Assert.NotNull(type.GetField("<>t__builder"));
        Assert.NotNull(type.GetField("<>r__returnValue"));

        var legacyAwaiterFields = type.GetFields()
            .Where(f => f.Name.StartsWith("<>u__", StringComparison.Ordinal))
            .Select(f => f.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(new[] { "<>u__0", "<>u__1" }, legacyAwaiterFields);

        Assert.Contains("<>u__0", _moveNextIl, StringComparison.Ordinal);
        Assert.Contains("<>u__1", _moveNextIl, StringComparison.Ordinal);
        Assert.Contains("<>r__returnValue", _moveNextIl, StringComparison.Ordinal);
        Assert.True(_moveNextIl.Length > 0);

        string[] il = _moveNextIl.Split('\n', StringSplitOptions.TrimEntries);
        Assert.Single(il, line => line.Contains(": stfld ", StringComparison.Ordinal) &&
                                  line.Contains("::<>u__0", StringComparison.Ordinal));
        Assert.Single(il, line => line.Contains(": stfld ", StringComparison.Ordinal) &&
                                  line.Contains("::<>u__1", StringComparison.Ordinal));
        Assert.Contains(il, line => line.Contains(": ldfld ", StringComparison.Ordinal) &&
                                    line.Contains("::<>u__0", StringComparison.Ordinal));
        Assert.Contains(il, line => line.Contains(": ldfld ", StringComparison.Ordinal) &&
                                    line.Contains("::<>u__1", StringComparison.Ordinal));
        // 声明处写一次，随后两支各写一次；两处写入后合流到同一段读取。
        Assert.Equal(3, il.Count(line => line.Contains(": stfld ", StringComparison.Ordinal) &&
                                         line.Contains("::result", StringComparison.Ordinal)));
        int lastWrite = Array.FindLastIndex(il, line => line.Contains(": stfld ", StringComparison.Ordinal) &&
                                                        line.Contains("::result", StringComparison.Ordinal));
        Assert.True(lastWrite >= 0, "缺少 result 写入");
        Assert.Contains(il.Skip(lastWrite), line => line.Contains(": ldfld ", StringComparison.Ordinal) &&
                                                    line.Contains("::result", StringComparison.Ordinal));
        // 返回槽只由合流路径写入，完成时只调用一次 SetResult；异常路径只调用一次 SetException。
        Assert.Contains(il, line => line.Contains(": stfld ", StringComparison.Ordinal) &&
                                    line.Contains("::<>r__returnValue", StringComparison.Ordinal));
        Assert.Contains(il, line => line.Contains(": ldfld ", StringComparison.Ordinal) &&
                                    line.Contains("::<>r__returnValue", StringComparison.Ordinal));
        Assert.Single(il, line => line.Contains("call", StringComparison.Ordinal) &&
                                  line.Contains(".SetResult", StringComparison.Ordinal));
        Assert.Single(il, line => line.Contains("call", StringComparison.Ordinal) &&
                                  line.Contains(".SetException", StringComparison.Ordinal));

        static bool HasStateStore(string[] lines, string constant)
        {
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Contains(": stfld ", StringComparison.Ordinal) &&
                    lines[i].Contains("::<>1__state", StringComparison.Ordinal) &&
                    lines[i - 1].Contains(constant, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        Assert.True(HasStateStore(il, "ldc.i4.0"), "缺少 state=0 的挂起点");
        Assert.True(HasStateStore(il, "ldc.i4.1"), "缺少 state=1 的挂起点");
        Assert.True(HasStateStore(il, "ldc.i4.m1"), "缺少恢复时 state=-1");
        Assert.True(HasStateStore(il, "ldc.i4.s -2"), "缺少完成时 state=-2");

        WriteMoveNextIl();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ControlledInterleavingMatrix_PreservesBothBranches(bool asynchronousContinuations)
    {
        var options = asynchronousContinuations
            ? TaskCreationOptions.RunContinuationsAsynchronously
            : TaskCreationOptions.None;
        var modes = new[]
        {
            CompletionMode.BeforeInvoke,
            CompletionMode.SuspendedCaller,
            CompletionMode.SuspendedThreadPool,
            CompletionMode.RacingInvokeAndComplete,
            CompletionMode.NestedAwait
        };

        foreach (var mode in modes)
        {
            foreach (bool useFast in new[] { true, false })
            {
                for (int i = 0; i < 50; i++)
                {
                    await RunControlledCase(options, mode, useFast, i);
                }
            }
        }
    }

    private async Task RunControlledCase(
        TaskCreationOptions options,
        CompletionMode mode,
        bool useFast,
        int iteration)
    {
        int invocationId = Interlocked.Increment(ref _invocationCounter);
        int instanceId = Interlocked.Increment(ref _instanceCounter);
        var fast = new TaskCompletionSource<object>(options);
        var slow = new TaskCompletionSource<object>(options);
        var selected = useFast ? fast : slow;
        string expected = (mode == CompletionMode.NestedAwait ? "outer:" : "") + (useFast ? "fast" : "slow");
        int invokeThread = Environment.CurrentManagedThreadId;
        int completeThread = 0;
        var start = Stopwatch.GetTimestamp();
        Task<object>? task = null;

        try
        {
            switch (mode)
            {
                case CompletionMode.BeforeInvoke:
                    selected.SetResult(useFast ? "fast" : "slow");
                    completeThread = Environment.CurrentManagedThreadId;
                    task = Invoke(useFast, fast.Task, slow.Task, nested: false);
                    break;

                case CompletionMode.SuspendedCaller:
                    task = Invoke(useFast, fast.Task, slow.Task, nested: false);
                    Assert.False(task.IsCompleted);
                    selected.SetResult(useFast ? "fast" : "slow");
                    completeThread = Environment.CurrentManagedThreadId;
                    break;

                case CompletionMode.SuspendedThreadPool:
                    task = Invoke(useFast, fast.Task, slow.Task, nested: false);
                    Assert.False(task.IsCompleted);
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                        Interlocked.Exchange(ref completeThread, Environment.CurrentManagedThreadId);
                        selected.SetResult(useFast ? "fast" : "slow");
                    });
                    {
                        var deadline = Stopwatch.StartNew();
                        while (Volatile.Read(ref completeThread) == 0 && deadline.Elapsed < TimeSpan.FromSeconds(10))
                            Thread.Yield();
                        Assert.True(Volatile.Read(ref completeThread) != 0, "线程池完成未在预算内启动");
                    }
                    break;

                case CompletionMode.RacingInvokeAndComplete:
                {
                    using var barrier = new Barrier(2);
                    var completer = new Thread(() =>
                    {
                        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                        barrier.SignalAndWait();
                        Interlocked.Exchange(ref completeThread, Environment.CurrentManagedThreadId);
                        selected.SetResult(useFast ? "fast" : "slow");
                    }) { IsBackground = true };
                    completer.Start();
                    barrier.SignalAndWait();
                    task = Invoke(useFast, fast.Task, slow.Task, nested: false);
                    Assert.True(completer.Join(TimeSpan.FromSeconds(10)), "完成线程未在预算内结束");
                    break;
                }

                case CompletionMode.NestedAwait:
                    task = Invoke(useFast, fast.Task, slow.Task, nested: true);
                    Assert.False(task.IsCompleted);
                    selected.SetResult(useFast ? "fast" : "slow");
                    completeThread = Environment.CurrentManagedThreadId;
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
            }

            var result = await task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(expected, result);
            Assert.Equal(TaskStatus.RanToCompletion, task.Status);
            Record("pass", mode, useFast, asynchronousContinuations: options == TaskCreationOptions.RunContinuationsAsynchronously,
                invocationId, instanceId, invokeThread, completeThread, start, iteration,
                result.ToString() ?? "<null>");
        }
        catch (Exception ex)
        {
            Record($"fail:{ex.GetType().Name}", mode, useFast,
                asynchronousContinuations: options == TaskCreationOptions.RunContinuationsAsynchronously,
                invocationId, instanceId, invokeThread, completeThread, start, iteration,
                task is null ? "<no-task>" : $"status={task.Status};result={SafeResult(task)};error={ex.Message}");
            string path = DumpFailure($"matrix-{mode}-{useFast}-{iteration}", ex);
            throw new Xunit.Sdk.XunitException(
                $"await 受控交错失败：mode={mode}, useFast={useFast}, iteration={iteration}, seed={_seed}。证据：{path}");
        }
    }

    private Task<object> Invoke(bool useFast, Task<object> fast, Task<object> slow, bool nested)
    {
        var method = nested ? _outer : _choose;
        return Assert.IsAssignableFrom<Task<object>>(method.Invoke(null, [useFast, fast, slow]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ControlledCompletion_FaultAndCancellation_Propagate(bool asynchronousContinuations)
    {
        var options = asynchronousContinuations
            ? TaskCreationOptions.RunContinuationsAsynchronously
            : TaskCreationOptions.None;

        foreach (var completion in new[] { CompletionMode.SuspendedCaller, CompletionMode.SuspendedThreadPool })
        {
            var fast = new TaskCompletionSource<object>(options);
            var slow = new TaskCompletionSource<object>(options);
            var task = Invoke(true, fast.Task, slow.Task, nested: false);
            Assert.False(task.IsCompleted);
            var failure = new InvalidOperationException("await-matrix-boom");
            if (completion == CompletionMode.SuspendedCaller) fast.SetException(failure);
            else ThreadPool.QueueUserWorkItem(_ => fast.SetException(failure));

            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
                () => task.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal("await-matrix-boom", thrown.Message);
        }

        foreach (var completion in new[] { CompletionMode.SuspendedCaller, CompletionMode.SuspendedThreadPool })
        {
            var fast = new TaskCompletionSource<object>(options);
            var slow = new TaskCompletionSource<object>(options);
            var task = Invoke(true, fast.Task, slow.Task, nested: false);
            Assert.False(task.IsCompleted);
            if (completion == CompletionMode.SuspendedCaller) fast.SetCanceled();
            else ThreadPool.QueueUserWorkItem(_ => fast.SetCanceled());

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => task.WaitAsync(TimeSpan.FromSeconds(10)));
        }

        // 故障/取消不能污染后续实例
        var fast2 = new TaskCompletionSource<object>(options);
        var slow2 = new TaskCompletionSource<object>(options);
        var ok = Invoke(true, fast2.Task, slow2.Task, nested: false);
        fast2.SetResult("fast");
        Assert.Equal("fast", await ok.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task ConcurrentInstances_CompleteOutOfOrder_KeepResultsSeparate()
    {
        for (int i = 0; i < 100; i++)
        {
            var fast1 = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            var slow1 = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            var fast2 = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            var slow2 = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

            var first = Invoke(true, fast1.Task, slow1.Task, nested: false);
            var second = Invoke(false, fast2.Task, slow2.Task, nested: false);
            Assert.False(first.IsCompleted);
            Assert.False(second.IsCompleted);

            slow2.SetResult("slow");
            Assert.Equal("slow", await second.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.False(first.IsCompleted);

            fast1.SetResult("fast");
            Assert.Equal("fast", await first.WaitAsync(TimeSpan.FromSeconds(10)));
        }
    }

    [Fact]
    public async Task ProbeDisabledAndEnabled_ProduceSameResults()
    {
        var enabled = await RunDigest(record: true);
        var disabled = await RunDigest(record: false);
        Assert.Equal(disabled, enabled);
    }

    private async Task<string> RunDigest(bool record)
    {
        bool previous = _probeEnabled;
        try
        {
            _probeEnabled = record;
            var builder = new StringBuilder();
            foreach (bool useFast in new[] { true, false })
            {
                for (int i = 0; i < 10; i++)
                {
                    var fast = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var slow = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var task = Invoke(useFast, fast.Task, slow.Task, nested: i % 2 == 0);
                    (useFast ? fast : slow).SetResult(useFast ? "fast" : "slow");
                    string result = (await task.WaitAsync(TimeSpan.FromSeconds(10))).ToString() ?? "<null>";
                    builder.Append(useFast).Append(':').Append(result).Append(';');
                }
            }

            return builder.ToString();
        }
        finally
        {
            _probeEnabled = previous;
        }
    }

    private bool ProbeEnabled => _probeEnabled;

    [Fact]
    [Trait("Category", "Performance")]
    public async Task ConcurrentInterleavingStress_UnderCpuAndGcPressure_NoCorruption()
    {
        int workers = Math.Max(8, Environment.ProcessorCount * 2);
        int perWorker = 500;
        _output.WriteLine(
            $"B2 stress workers={workers} perWorker={perWorker} total={workers * perWorker} " +
            $"processorCount={Environment.ProcessorCount} seed={_seed}");
        var barrier = new Barrier(workers);
        var failures = new ConcurrentQueue<string>();
        var calls = 0;

        var tasks = Enumerable.Range(0, workers).Select(worker => Task.Run(async () =>
        {
            var random = new Random(_seed + worker * 7919);
            barrier.SignalAndWait(TimeSpan.FromSeconds(30));
            for (int i = 0; i < perWorker; i++)
            {
                bool useFast = random.Next(2) == 0;
                bool nested = random.Next(3) == 0;
                int invocationId = Interlocked.Increment(ref _invocationCounter);
                int instanceId = Interlocked.Increment(ref _instanceCounter);
                var options = random.Next(2) == 0
                    ? TaskCreationOptions.RunContinuationsAsynchronously
                    : TaskCreationOptions.None;
                var fast = new TaskCompletionSource<object>(options);
                var slow = new TaskCompletionSource<object>(options);
                var selected = useFast ? fast : slow;
                string expected = (nested ? "outer:" : "") + (useFast ? "fast" : "slow");
                int invokeThread = Environment.CurrentManagedThreadId;
                int completeThread = 0;
                var start = Stopwatch.GetTimestamp();
                try
                {
                    var task = Invoke(useFast, fast.Task, slow.Task, nested);
                    if (random.Next(2) == 0)
                    {
                        Interlocked.Exchange(ref completeThread, Environment.CurrentManagedThreadId);
                        selected.SetResult(useFast ? "fast" : "slow");
                    }
                    else
                    {
                        ThreadPool.QueueUserWorkItem(_ =>
                        {
                            Interlocked.Exchange(ref completeThread, Environment.CurrentManagedThreadId);
                            selected.SetResult(useFast ? "fast" : "slow");
                        });
                    }

                    string actual = (await task.WaitAsync(TimeSpan.FromSeconds(15))).ToString() ?? "<null>";
                    if (actual != expected)
                        failures.Enqueue($"worker={worker} i={i} expected={expected} actual={actual}");
                    // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                    Interlocked.Increment(ref calls);
                    Record("stress-pass", CompletionMode.SuspendedThreadPool, useFast, options == TaskCreationOptions.RunContinuationsAsynchronously,
                        invocationId, instanceId, invokeThread, completeThread, start, i, actual);
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    failures.Enqueue($"worker={worker} i={i} {ex.GetType().Name}: {ex.Message}");
                    Record($"stress-fail:{ex.GetType().Name}", CompletionMode.SuspendedThreadPool, useFast,
                        options == TaskCreationOptions.RunContinuationsAsynchronously,
                        invocationId, instanceId, invokeThread, completeThread, start, i, ex.Message);
                }

                if (i % 64 == 0)
                {
                    _ = new byte[8192];
                    Thread.SpinWait(2_000);
                }

                if (i % 256 == 0)
                {
                    GC.Collect(0, GCCollectionMode.Forced, blocking: false);
                }
            }
        })).ToArray();

        try
        {
            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(180));
        }
        catch (TimeoutException)
        {
            string path = DumpFailure("stress-timeout", new TimeoutException(
                $"calls={Volatile.Read(ref calls)}/{workers * perWorker}"));
            throw new Xunit.Sdk.XunitException(
                $"await 压力矩阵超时：{Volatile.Read(ref calls)}/{workers * perWorker}，seed={_seed}。证据：{path}");
        }
        catch (Exception ex)
        {
            string path = DumpFailure("stress-failure", ex);
            throw new Xunit.Sdk.XunitException(
                $"await 压力矩阵失败：{string.Join(" | ", failures.Take(8))}；seed={_seed}。证据：{path}");
        }

        if (Volatile.Read(ref calls) != workers * perWorker || !failures.IsEmpty)
        {
            string path = DumpFailure("stress-assert", new InvalidOperationException(
                $"calls={Volatile.Read(ref calls)}/{workers * perWorker}; failures={failures.Count}"));
            throw new Xunit.Sdk.XunitException(
                $"await 压力矩阵结果不符：calls={Volatile.Read(ref calls)}/{workers * perWorker}，failures={failures.Count}，" +
                $"{string.Join(" | ", failures.Take(8))}；seed={_seed}。证据：{path}");
        }
    }

    private void Record(
        string outcome,
        CompletionMode mode,
        bool useFast,
        bool asynchronousContinuations,
        int invocationId,
        int instanceId,
        int invokeThread,
        int completeThread,
        long start,
        int iteration,
        string detail)
    {
        _outcomes.AddOrUpdate($"{outcome}|{mode}", 1, static (_, current) => current + 1);
        if (!ProbeEnabled && !outcome.StartsWith("fail", StringComparison.Ordinal) &&
            !outcome.StartsWith("stress-fail", StringComparison.Ordinal))
        {
            return;
        }

        var recorded = new AwaitEvent(
            ThreadId: Environment.CurrentManagedThreadId,
            InvocationId: invocationId,
            InstanceId: instanceId,
            Mode: mode.ToString(),
            UseFast: useFast,
            AsyncContinuations: asynchronousContinuations,
            InvokeThreadId: invokeThread,
            CompleteThreadId: completeThread,
            Outcome: outcome,
            Iteration: iteration,
            ElapsedTicks: Stopwatch.GetTimestamp() - start,
            Detail: detail);
        _ring.Write(recorded);

        var eventsOut = Environment.GetEnvironmentVariable("O8_AWAIT_EVENTS_OUT");
        if (!string.IsNullOrWhiteSpace(eventsOut))
        {
            lock (_ring)
            {
                var dir = Path.GetDirectoryName(eventsOut);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                using var writer = new StreamWriter(eventsOut, append: true);
                writer.WriteLine(JsonSerializer.Serialize(recorded));
            }
        }
    }

    private string DumpFailure(string label, Exception exception)
    {
        try
        {
            string? root = Environment.GetEnvironmentVariable("O8_AWAIT_DIAG_DIR");
            if (string.IsNullOrWhiteSpace(root)) root = Path.GetTempPath();
            string dir = Path.Combine(root, $"await-matrix-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{label}-{_seed}");
            Directory.CreateDirectory(dir);

            File.WriteAllText(Path.Combine(dir, "source.old8"), Source);
            File.WriteAllText(Path.Combine(dir, "movenext.il"), _moveNextIl);
            File.WriteAllText(Path.Combine(dir, "meta.json"), JsonSerializer.Serialize(new
            {
                seed = _seed,
                label,
                error = exception.ToString(),
                dotnet = Environment.Version.ToString(),
                os = Environment.OSVersion.ToString(),
                processId = Environment.ProcessId,
                utc = DateTime.UtcNow,
                ilShape = BuildIlShape(),
                outcomes = _outcomes.ToDictionary(kv => kv.Key, kv => kv.Value)
            }, new JsonSerializerOptions { WriteIndented = true }));

            using var writer = new StreamWriter(Path.Combine(dir, "events.jsonl"));
            foreach (var item in _ring.Snapshot()) writer.WriteLine(JsonSerializer.Serialize(item));
            return dir;
        }
        catch (Exception dumpError) when (dumpError is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            return $"<dump-failed: {dumpError.Message}>";
        }
    }

    [Fact]
    public void FailureDump_InjectedHostError_WritesSourceMoveNextMetaAndEventsWithSeedAndThreadIds()
    {
        var diagRoot = Path.Combine(Path.GetTempPath(), $"old8_await_diag_verify_{Guid.NewGuid():N}");
        var prevDiagDir = Environment.GetEnvironmentVariable("O8_AWAIT_DIAG_DIR");
        Directory.CreateDirectory(diagRoot);
        try
        {
            Environment.SetEnvironmentVariable("O8_AWAIT_DIAG_DIR", diagRoot);

            var invokeThread = Environment.CurrentManagedThreadId;
            var start = Stopwatch.GetTimestamp();
            Record(
                outcome: "fail-injected",
                mode: CompletionMode.RacingInvokeAndComplete,
                useFast: true,
                asynchronousContinuations: true,
                invocationId: 9001,
                instanceId: 77,
                invokeThread: invokeThread,
                completeThread: invokeThread,
                start: start,
                iteration: 1,
                detail: "expected=fast actual=injected-mismatch");

            var dumpedDir = DumpFailure("injected-host-fault", new InvalidOperationException("injected host mismatch"));
            Assert.True(Directory.Exists(dumpedDir), $"诊断目录未生成: {dumpedDir}");

            var sourcePath = Path.Combine(dumpedDir, "source.old8");
            var ilPath = Path.Combine(dumpedDir, "movenext.il");
            var metaPath = Path.Combine(dumpedDir, "meta.json");
            var eventsPath = Path.Combine(dumpedDir, "events.jsonl");

            Assert.True(File.Exists(sourcePath));
            Assert.True(File.Exists(ilPath));
            Assert.True(File.Exists(metaPath));
            Assert.True(File.Exists(eventsPath));

            var sourceText = File.ReadAllText(sourcePath);
            Assert.Contains("async func choose", sourceText, StringComparison.Ordinal);

            var ilText = File.ReadAllText(ilPath);
            if (IsRoslynEngine)
            {
                Assert.Contains("<>u__1", ilText, StringComparison.Ordinal);
                Assert.Contains("<>u__2", ilText, StringComparison.Ordinal);
            }
            else
            {
                Assert.Contains("<>u__0", ilText, StringComparison.Ordinal);
                Assert.Contains("<>u__1", ilText, StringComparison.Ordinal);
            }

            Assert.Contains(".SetResult", ilText, StringComparison.Ordinal);

            using var metaDoc = JsonDocument.Parse(File.ReadAllText(metaPath));
            var root = metaDoc.RootElement;
            Assert.Equal(_seed, root.GetProperty("seed").GetInt32());
            Assert.Equal("injected-host-fault", root.GetProperty("label").GetString());
            Assert.Contains("injected host mismatch", root.GetProperty("error").GetString(), StringComparison.Ordinal);
            Assert.True(root.GetProperty("processId").GetInt32() > 0);
            Assert.True(root.GetProperty("ilShape").GetProperty("awaiter0_save").GetInt32() >= 1);

            var eventLines = File.ReadAllLines(eventsPath).Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();
            Assert.NotEmpty(eventLines);
            using var lastEvent = JsonDocument.Parse(eventLines[^1]);
            Assert.Equal("fail-injected", lastEvent.RootElement.GetProperty("Outcome").GetString());
            Assert.Equal(invokeThread, lastEvent.RootElement.GetProperty("InvokeThreadId").GetInt32());
            Assert.Equal(9001, lastEvent.RootElement.GetProperty("InvocationId").GetInt32());
        }
        finally
        {
            Environment.SetEnvironmentVariable("O8_AWAIT_DIAG_DIR", prevDiagDir);
            try { if (Directory.Exists(diagRoot)) Directory.Delete(diagRoot, recursive: true); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }
        }
    }

    private static string SafeResult(Task<object> task)
    {
        if (!task.IsCompleted) return "<pending>";
        if (task.IsFaulted) return task.Exception?.GetBaseException().Message ?? "<faulted>";
        if (task.IsCanceled) return "<canceled>";
        return task.Result.ToString() ?? "<null>";
    }

    private Dictionary<string, int> BuildIlShape()
    {
        string[] il = _moveNextIl.Split('\n', StringSplitOptions.TrimEntries);
        var firstAwaiter = IsRoslynEngine ? "::<>u__1" : "::<>u__0";
        var secondAwaiter = IsRoslynEngine ? "::<>u__2" : "::<>u__1";
        int Count(string op, string field) =>
            il.Count(line => line.Contains($": {op} ", StringComparison.Ordinal) &&
                             line.Contains(field, StringComparison.Ordinal));
        int CountStateValue(string constant) =>
            il.Select((line, index) => (line, index))
                .Count(x => x.line.Contains(": stfld ", StringComparison.Ordinal) &&
                            x.line.Contains("::<>1__state", StringComparison.Ordinal) &&
                            x.index > 0 && il[x.index - 1].Contains(constant, StringComparison.Ordinal));

        return new Dictionary<string, int>
        {
            ["state_store_0"] = CountStateValue("ldc.i4.0"),
            ["state_store_1"] = CountStateValue("ldc.i4.1"),
            ["state_restore_minus1"] = CountStateValue("ldc.i4.m1"),
            ["state_complete_minus2"] = CountStateValue("ldc.i4.s -2"),
            ["awaiter0_save"] = Count("stfld", firstAwaiter),
            ["awaiter0_load"] = Count("ldfld", firstAwaiter),
            ["awaiter1_save"] = Count("stfld", secondAwaiter),
            ["awaiter1_load"] = Count("ldfld", secondAwaiter),
            ["return_slot_save"] = Count("stfld", "::<>r__returnValue"),
            ["return_slot_load"] = Count("ldfld", "::<>r__returnValue"),
            ["set_result_calls"] = il.Count(line =>
                line.Contains(": call ", StringComparison.Ordinal) &&
                line.Contains(".SetResult", StringComparison.Ordinal)),
            ["set_exception_calls"] = il.Count(line =>
                line.Contains(": call ", StringComparison.Ordinal) &&
                line.Contains(".SetException", StringComparison.Ordinal))
        };
    }

    [Fact]
    public async Task OutputCapture_BothConditionalBranches_ReturnAndPrintNonEmpty()
    {
        const string outputSource = """
            async func branch(useFast: bool, fast: object, slow: object) -> string {
                result <- ""
                if useFast {
                    result <- await fast
                } else {
                    result <- await slow
                }
                PrintLine("out:" + result)
                return result
            }
            """;

        var tempDir = Path.Combine(_tempDir, "output-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var dllPath = Path.Combine(tempDir, "AwaitOutputMatrix.dll");
        var compiled = PersistedIlCompiler.CompileToDll(outputSource, new DllCompilationOptions
        {
            OutputPath = dllPath,
            OutputKind = DllOutputKind.ClassLibrary
        }, new LangInterpreter());
        Assert.True(compiled.Success, compiled.ErrorMessage);

        var context = new AssemblyLoadContext($"AwaitOutputMatrix-{Guid.NewGuid():N}", isCollectible: true);
        try
        {
            var assembly = context.LoadFromAssemblyPath(dllPath);
            var branch = assembly.GetType("Old8Program")!
                .GetMethod("branch")!;

            foreach (var useFast in new[] { true, false })
            {
                var fast = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
                var slow = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
                var selected = useFast ? fast : slow;
                var expected = useFast ? "fast" : "slow";
                var invokeThread = Environment.CurrentManagedThreadId;
                var start = Stopwatch.GetTimestamp();
                var invocationId = Interlocked.Increment(ref _invocationCounter);
                var instanceId = Interlocked.Increment(ref _instanceCounter);

                var writer = new StringWriter();
                var originalOut = TestOutput.Out;
                string? output;
                try
                {
                    TestOutput.SetOut(writer);
                    var task = Assert.IsAssignableFrom<Task<object>>(
                        branch.Invoke(null, [useFast, fast.Task, slow.Task]));
                    Assert.False(task.IsCompleted);
                    selected.SetResult(expected);
                    var result = await task.WaitAsync(TimeSpan.FromSeconds(10));
                    Assert.Equal(expected, result);
                    output = writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Trim();
                }
                finally
                {
                    TestOutput.SetOut(originalOut);
                }

                Assert.False(string.IsNullOrEmpty(output));
                Assert.Equal("out:" + expected, output);
                Assert.Equal(TaskStatus.RanToCompletion,
                    (useFast ? fast.Task : slow.Task).Status);
                Record("pass-output", CompletionMode.SuspendedCaller, useFast,
                    asynchronousContinuations: true, invocationId, instanceId,
                    invokeThread, Environment.CurrentManagedThreadId, start, 0, output);
            }
        }
        finally
        {
            context.Unload();
            try { Directory.Delete(tempDir, recursive: true); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }
        }
    }

    private enum CompletionMode
    {
        BeforeInvoke,
        SuspendedCaller,
        SuspendedThreadPool,
        RacingInvokeAndComplete,
        NestedAwait
    }

    private sealed record AwaitEvent(
        int ThreadId,
        int InvocationId,
        int InstanceId,
        string Mode,
        bool UseFast,
        bool AsyncContinuations,
        int InvokeThreadId,
        int CompleteThreadId,
        string Outcome,
        int Iteration,
        long ElapsedTicks,
        string Detail);

    private sealed class EventRing(int capacity)
    {
        private readonly AwaitEvent?[] _items = new AwaitEvent?[capacity];
        private long _sequence;

        public void Write(AwaitEvent item)
        {
            long index = Interlocked.Increment(ref _sequence) - 1;
            Volatile.Write(ref _items[(int)(index % capacity)], item);
        }

        public IEnumerable<AwaitEvent> Snapshot()
        {
            long count = Math.Min(Interlocked.Read(ref _sequence), capacity);
            for (long i = 0; i < count; i++)
            {
                var item = Volatile.Read(ref _items[(int)(i % capacity)]);
                if (item is not null) yield return item;
            }
        }
    }
}
