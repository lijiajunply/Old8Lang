using System.Collections.Frozen;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Old8Lang.Compiler;
using Old8Lang.Concurrency;
using Old8Lang.Hosting;
using Old8Lang.LangParser;
using Old8Lang.Modules.Official;

var mode = args.Length > 0 ? args[0] : "help";
switch (mode)
{
    case "minimal":
        Console.WriteLine("minimal-ok");
        break;
    case "rwlock":
        RwLockProbe.Run();
        break;
    case "await":
        await AwaitProbe.Run(
            args.Length > 1 ? int.Parse(args[1]) : 200,
            args.Length > 2 ? int.Parse(args[2]) : 10,
            args.Length > 3 ? int.Parse(args[3]) : 10);
        break;
    case "channel":
        ChannelProbe.Run();
        break;
    case "keyword":
        KeywordProbe.Run();
        break;
    case "parse":
        ParseProbe.Run();
        break;
    default:
        Console.WriteLine("usage: rwlock | await <iterations> <rounds> <slowDelayMs> | channel | keyword | parse | minimal");
        break;
}

static class Host
{
    public static (Old8Lang.Hosting.Old8Host Host, Old8Lang.Interpreter.LangInterpreter Interpreter) Create()
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        var host = builder.Build();
        host.InstallAsDefault();
        return (host, host.CreateInterpreter());
    }

    public static object? ExecuteVm(string code, params string[] globalNames)
    {
        var (host, interpreter) = Create();
        var ast = interpreter.Build(code);
        var bytecode = host.CreateBytecodeCompiler().Compile(ast);
        var vm = host.CreateVirtualMachine(bytecode);
        vm.Execute();
        return globalNames.Length == 0 ? null : vm.GetGlobalVariable(globalNames[0]);
    }
}

static class RwLockProbe
{
    public static void Run()
    {
        // 门闩保证三个读者都持有读锁并都读取 racyMax=0 后才执行一次 CAS。
        const string racyScript = """
            rwLock <- ReadWriteLockCreate()
            readerCount <- AtomicIntCreate(0)
            racyMax <- AtomicIntCreate(0)
            correctMax <- AtomicIntCreate(0)
            entered <- CountDownLatchCreate(3)

            func reader(id:int) -> void {
                ReadLockAcquire(rwLock)
                current <- AtomicIntIncrement(readerCount)
                observed <- AtomicIntGet(racyMax)
                CountDownLatchCountDown(entered)
                CountDownLatchWaitTimeout(entered, 5000)
                if current > observed {
                    AtomicIntCompareAndSet(racyMax, observed, current)
                }
                looping <- true
                while looping {
                    old <- AtomicIntGet(correctMax)
                    if current <= old {
                        looping <- false
                    } elif AtomicIntCompareAndSet(correctMax, old, current) {
                        looping <- false
                    }
                }
                Sleep(20)
                AtomicIntDecrement(readerCount)
                ReadLockRelease(rwLock)
            }

            a <- spawn(() -> reader(1))
            b <- spawn(() -> reader(2))
            c <- spawn(() -> reader(3))
            a.Start()
            b.Start()
            c.Start()
            a.Join()
            b.Join()
            c.Join()
            racy <- AtomicIntGet(racyMax)
            correct <- AtomicIntGet(correctMax)
            AtomicIntDispose(readerCount)
            AtomicIntDispose(racyMax)
            AtomicIntDispose(correctMax)
            CountDownLatchDispose(entered)
            ReadWriteLockDispose(rwLock)
            """;

        var barrierRuns = new List<object>();
        for (var i = 0; i < 20; i++)
        {
            var (host, interpreter) = Host.Create();
            var ast = interpreter.Build(racyScript);
            var vm = host.CreateVirtualMachine(host.CreateBytecodeCompiler().Compile(ast));
            vm.Execute();
            barrierRuns.Add(new
            {
                run = i,
                racyMax = Convert.ToInt32(vm.GetGlobalVariable("racy")),
                correctMax = Convert.ToInt32(vm.GetGlobalVariable("correct"))
            });
        }

        // 旧用例原脚本（无门闩、固定 Sleep 窗口、CAS 无重试）的分布对照。
        const string oldScript = """
            rwLock <- ReadWriteLockCreate()
            readerCount <- AtomicIntCreate(0)
            maxCount <- AtomicIntCreate(0)

            func reader(id:int) -> void {
                ReadLockAcquire(rwLock)
                current <- AtomicIntIncrement(readerCount)
                max <- AtomicIntGet(maxCount)
                if current > max {
                    AtomicIntCompareAndSet(maxCount, max, current)
                }
                Sleep(400)
                AtomicIntDecrement(readerCount)
                ReadLockRelease(rwLock)
            }

            a <- spawn(() -> reader(1))
            b <- spawn(() -> reader(2))
            c <- spawn(() -> reader(3))
            a.Start()
            b.Start()
            c.Start()
            Sleep(1000)
            result <- AtomicIntGet(maxCount)
            AtomicIntDispose(readerCount)
            AtomicIntDispose(maxCount)
            ReadWriteLockDispose(rwLock)
            """;

        var oldRuns = new List<object>();
        for (var i = 0; i < 10; i++)
        {
            var (host, interpreter) = Host.Create();
            var ast = interpreter.Build(oldScript);
            var vm = host.CreateVirtualMachine(host.CreateBytecodeCompiler().Compile(ast));
            vm.Execute();
            oldRuns.Add(new { run = i, max = Convert.ToInt32(vm.GetGlobalVariable("result")) });
        }

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            barrierRuns,
            barrierRacyOne = barrierRuns.Count(r => (int)r.GetType().GetProperty("racyMax")!.GetValue(r)! == 1),
            barrierCorrectThree = barrierRuns.Count(r => (int)r.GetType().GetProperty("correctMax")!.GetValue(r)! == 3),
            oldRuns
        }));
    }
}

static class AwaitProbe
{
    public static async Task Run(int iterations, int rounds, int slowDelayMs)
    {
        var code = $$"""
            async func value(useFast:bool, delay:int) -> string {
                await Task.Delay(delay)
                if useFast { return "fast" }
                return "slow"
            }
            async func choose(useFast:bool, delay:int) -> string {
                if useFast { r <- await value(true, delay) }
                else { r <- await value(false, delay) }
                return r
            }
            async func stress(n:int, rounds:int, slowDelay:int) -> int {
                fails:int <- 0
                bad:string <- ""
                i:int <- 0
                while i < n {
                    a <- await choose(true, 0)
                    b <- await choose(false, slowDelay)
                    if a != "fast" { fails <- fails + 1 }
                    if b != "slow" {
                        fails <- fails + 1
                        if bad == "" { bad <- b }
                    }
                    i <- i + 1
                }
                if fails > 0 {
                    PrintLine("fails=" + fails.ToStr() + " bad=[" + bad + "] round=" + rounds.ToStr())
                }
                return fails
            }
            total:int <- 0
            round:int <- 0
            while round < {{rounds}} {
                total <- total + await stress({{iterations}}, round, {{slowDelayMs}})
                round <- round + 1
            }
            PrintLine("await-probe total=" + total.ToStr())
            Assert.Equal(0, total)
            """;

        var (_, interpreter) = Host.Create();
        var ast = interpreter.Build(code);
        var action = Old8Lang.Compiler.Compiler.Compile(ast, "await-probe", interpreter);
        var sw = Stopwatch.StartNew();
        action();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            iterations,
            rounds,
            slowDelayMs,
            calls = iterations * rounds * 2,
            ms = sw.Elapsed.TotalMilliseconds,
            processId = Environment.ProcessId
        }));
    }
}

static class ChannelProbe
{
    private const int Ops = 200_000;

    public static void Run()
    {
        var rows = new List<object>();

        var raw = Channel.CreateBounded<object>(new BoundedChannelOptions(Ops + 8)
            { SingleReader = false, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait, AllowSynchronousContinuations = true });
        var id = ResourceManager.CreateBoundedChannel(Ops + 8);

        // 预热
        for (var i = 0; i < 1000; i++)
        {
            raw.Writer.TryWrite(i);
            raw.Reader.TryRead(out _);
            ResourceManager.SendChannel(id, i);
            ResourceManager.TryReceiveChannel(id, 0);
        }
        Drain(raw);
        Drain(id);

        for (var round = 0; round < 7; round++)
        {
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < Ops; i++)
            {
                if (!raw.Writer.TryWrite(i)) throw new Exception("raw write");
            }
            for (var i = 0; i < Ops; i++)
            {
                if (!raw.Reader.TryRead(out var v) || (int)v! != i) throw new Exception("raw read");
            }
            var rawMs = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            for (var i = 0; i < Ops; i++) ResourceManager.SendChannel(id, i);
            for (var i = 0; i < Ops; i++)
            {
                var r = ResourceManager.TryReceiveChannel(id, 0);
                if (!r.Success || (int)r.Value! != i) throw new Exception("wrapper read");
            }
            var wrappedMs = sw.Elapsed.TotalMilliseconds;

            rows.Add(new
            {
                round,
                ops = Ops,
                rawNsPerPair = rawMs * 1_000_000 / Ops,
                wrappedNsPerPair = wrappedMs * 1_000_000 / Ops,
                wrapperOverheadNsPerPair = (wrappedMs - rawMs) * 1_000_000 / Ops
            });
        }

        // 空通道等待路径：timeout=0 立即返回；timeout=10 当前实现为 SpinWait 轮询。
        var emptyPolls = new List<object>();
        Drain(id);
        for (var round = 0; round < 5; round++)
        {
            var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
            var sw = Stopwatch.StartNew();
            var calls = 0;
            while (sw.ElapsedMilliseconds < 200)
            {
                ResourceManager.TryReceiveChannel(id, 0);
                calls++;
            }
            sw.Stop();
            var cpu = Process.GetCurrentProcess().TotalProcessorTime - cpu0;

            var cpu1 = Process.GetCurrentProcess().TotalProcessorTime;
            var sw2 = Stopwatch.StartNew();
            var timeoutCalls = 0;
            while (sw2.ElapsedMilliseconds < 500)
            {
                ResourceManager.TryReceiveChannel(id, 10);
                timeoutCalls++;
            }
            sw2.Stop();
            var cpuTimeout = Process.GetCurrentProcess().TotalProcessorTime - cpu1;

            emptyPolls.Add(new
            {
                round,
                zeroTimeoutCalls = calls,
                zeroTimeoutCpuMs = cpu.TotalMilliseconds,
                tenMsTimeoutCalls = timeoutCalls,
                tenMsTimeoutCpuMs = cpuTimeout.TotalMilliseconds,
                wallMs = sw2.Elapsed.TotalMilliseconds
            });
        }

        var vmRows = new List<object>();
        foreach (var sharded in new[] { false, true })
        foreach (var timeout in new[] { 0, 10 })
        {
            var code = VmChannelCode(4, 8000, sharded, timeout);
            var (host, interpreter) = Host.Create();
            var ast = interpreter.Build(code);
            var bytecode = host.CreateBytecodeCompiler().Compile(ast);
            for (var i = 0; i < 2; i++)
            {
                var warm = host.CreateVirtualMachine(bytecode);
                warm.Execute();
            }
            for (var i = 0; i < 5; i++)
            {
                var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
                var sw = Stopwatch.StartNew();
                var vm = host.CreateVirtualMachine(bytecode);
                vm.Execute();
                sw.Stop();
                vmRows.Add(new
                {
                    sharded,
                    timeout,
                    total = 4 * 8000,
                    sample = i,
                    ms = sw.Elapsed.TotalMilliseconds,
                    cpuMs = (Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalMilliseconds,
                    received = Convert.ToInt32(vm.GetGlobalVariable("result")),
                    checksum = Convert.ToInt32(vm.GetGlobalVariable("checksum"))
                });
            }
        }

        ResourceManager.DisposeChannel(id);
        Console.WriteLine(JsonSerializer.Serialize(new { wrapperRows = rows, emptyPolls, vmRows }));
    }

    private static void Drain(Channel<object> channel)
    {
        while (channel.Reader.TryRead(out _)) { }
    }

    private static void Drain(int id)
    {
        while (ResourceManager.TryReceiveChannel(id, 0).Success) { }
    }

    private static string VmChannelCode(int workers, int perWorker, bool sharded, int timeout)
    {
        var code = new StringBuilder("consumed <- AtomicIntCreate(0)\nsums <- AtomicIntCreate(0)\n");
        code.AppendLine($$"""
            func producer(ch:int, done:int, start:int, end:int, required:int) -> void {
                for i <- start, i < end, i <- i + 1 { ChannelSend(ch, i % 1000) }
                n <- AtomicIntIncrement(done)
                if n == required { ChannelClose(ch) }
            }
            func consumer(ch:int, done:int, required:int) -> void {
                count:int <- 0
                sum:int <- 0
                while true {
                    v <- null
                    try { v <- ChannelTryReceive(ch, {{timeout}}) } catch { break }
                    if v != null { count <- count + 1; sum <- sum + v }
                    elif AtomicIntGet(done) == required { break }
                }
                AtomicIntAdd(consumed, count)
                AtomicIntAdd(sums, sum)
            }
            """);
        for (var c = 0; c < (sharded ? workers : 1); c++)
            code.AppendLine($"ch{c} <- ChannelCreateBounded(2048)\nd{c} <- AtomicIntCreate(0)");
        for (var w = 0; w < workers; w++)
            code.AppendLine(
                $"p{w} <- spawn(producer, ch{(sharded ? w : 0)}, d{(sharded ? w : 0)}, {w * perWorker}, {(w + 1) * perWorker}, {(sharded ? 1 : workers)})\n" +
                $"c{w} <- spawn(consumer, ch{(sharded ? w : 0)}, d{(sharded ? w : 0)}, {(sharded ? 1 : workers)})");
        for (var w = 0; w < workers; w++) code.AppendLine($"p{w}.Start()\nc{w}.Start()");
        for (var w = 0; w < workers; w++) code.AppendLine($"p{w}.Join()\nc{w}.Join()");
        code.AppendLine(
            "result <- AtomicIntGet(consumed)\nchecksum <- AtomicIntGet(sums)\n" +
            "AtomicIntDispose(consumed)\nAtomicIntDispose(sums)");
        for (var c = 0; c < (sharded ? workers : 1); c++)
            code.AppendLine($"ChannelDispose(ch{c})\nAtomicIntDispose(d{c})");
        return code.ToString();
    }
}

static class KeywordProbe
{
    public static void Run()
    {
        var names = Enum.GetNames<KeywordType>().Select(x => x.ToLowerInvariant()).ToArray();
        var rows = new List<object>();
        for (var round = 0; round < 7; round++)
        {
            var sw = Stopwatch.StartNew();
            var normalSet = names.ToHashSet();
            var normalDict = names.ToDictionary(x => x, x => x.Length);
            var initNormal = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            var frozenSet = names.ToFrozenSet();
            var frozenDict = names.ToFrozenDictionary(x => x, x => x.Length);
            var initFrozen = sw.Elapsed.TotalMilliseconds;

            const int lookups = 2_000_000;
            sw.Restart();
            var sink = 0;
            for (var i = 0; i < lookups; i++)
            {
                var key = names[i % names.Length];
                if (normalSet.Contains(key)) sink++;
                if (normalDict.TryGetValue(key, out var v)) sink += v;
            }
            var lookupNormal = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            for (var i = 0; i < lookups; i++)
            {
                var key = names[i % names.Length];
                if (frozenSet.Contains(key)) sink++;
                if (frozenDict.TryGetValue(key, out var v)) sink += v;
            }
            var lookupFrozen = sw.Elapsed.TotalMilliseconds;

            rows.Add(new
            {
                round,
                count = names.Length,
                initNormalMs = initNormal,
                initFrozenMs = initFrozen,
                lookupNormalNsPerOp = lookupNormal * 1_000_000 / lookups,
                lookupFrozenNsPerOp = lookupFrozen * 1_000_000 / lookups,
                sink
            });
        }

        RuntimeHelpers.RunClassConstructor(typeof(LangTokenizer).TypeHandle);
        Console.WriteLine(JsonSerializer.Serialize(rows));
    }
}

static class ParseProbe
{
    public static void Run()
    {
        var source = BuildSource();
        var initWatch = Stopwatch.StartNew();
        RuntimeHelpers.RunClassConstructor(typeof(LangTokenizer).TypeHandle);
        var tokenizerInitMs = initWatch.Elapsed.TotalMilliseconds;

        var samples = new List<object>();
        for (var i = 0; i < 25; i++)
        {
            var sw = Stopwatch.StartNew();
            var (tokens, directives) = LangTokenizer.TokenizeWithDirectives(source);
            var tokenizeMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            var parser = new Old8Lang.LangParser.LangParser(tokens!, directives, source);
            var ast = parser.ParseProgram();
            samples.Add(new
            {
                iteration = i,
                tokenizeMs,
                parseMs = sw.Elapsed.TotalMilliseconds,
                statements = ast.Total
            });
        }

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            tokenizerInitMs,
            sourceChars = source.Length,
            lines = source.Count(c => c == '\n'),
            samples
        }));
    }

    private static string BuildSource()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < 500; i++)
        {
            sb.AppendLine($"v{i}:int <- {i}");
            sb.AppendLine($"if v{i} % 2 == 0 {{ v{i} <- v{i} + 1 }} else {{ v{i} <- v{i} - 1 }}");
        }
        sb.AppendLine("result <- v0 + v499");
        return sb.ToString();
    }
}
