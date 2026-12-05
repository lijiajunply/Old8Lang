using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;
using Old8Lang.Concurrency;

// Keep the minimal control outside methods referencing Old8 assemblies: no eager JIT of host setup.
if (args[0] == "minimal") { Console.WriteLine("4950"); return; }
if (args[0] == "startup") { Startup(); return; }
RunChannels();

[MethodImpl(MethodImplOptions.NoInlining)]
static void Startup()
{
    var times = new Dictionary<string, double>();
    var sw = Stopwatch.StartNew();
    var builder = new Old8HostBuilder();
    times["builderMs"] = sw.Elapsed.TotalMilliseconds;
    sw.Restart();
    OfficialModules.RegisterAll(builder);
    times["modulesMs"] = sw.Elapsed.TotalMilliseconds;
    sw.Restart();
    var host = builder.Build();
    var interpreter = host.CreateInterpreter();
    times["hostInterpreterMs"] = sw.Elapsed.TotalMilliseconds;
    sw.Restart();
    var ast = interpreter.Build("result:int <- 0; for i <- 0, i < 100, i <- i + 1 { result <- result + i }");
    times["parseMs"] = sw.Elapsed.TotalMilliseconds;
    sw.Restart();
    var bytecode = host.CreateBytecodeCompiler().Compile(ast);
    times["compileMs"] = sw.Elapsed.TotalMilliseconds;
    sw.Restart();
    var vm = host.CreateVirtualMachine(bytecode);
    vm.Execute();
    times["vmExecuteMs"] = sw.Elapsed.TotalMilliseconds;
    if (Convert.ToInt32(vm.GetGlobalVariable("result")) != 4950) throw new Exception("startup result");
    Console.WriteLine(JsonSerializer.Serialize(times));
}

static void RunChannels()
{
    var builder = new Old8HostBuilder();
    OfficialModules.RegisterAll(builder);
    var host = builder.Build();
    host.InstallAsDefault();
    var rows = new List<object>();
    foreach (var weak in new[] { false, true })
    foreach (var workers in new[] { 1, 2, 4, 8 })
    foreach (var sharded in new[] { false, true })
    foreach (var backend in new[] { "Native", "ResourceManager", "VM" })
    {
        int perWorker = weak ? 10000 : 40000 / workers;
        int total = workers * perWorker;
        Action run;
        if (backend == "VM")
        {
            var ast = host.CreateInterpreter().Build(VmCode(workers, perWorker, sharded));
            var bc = host.CreateBytecodeCompiler().Compile(ast);
            run = () => {
                var vm = host.CreateVirtualMachine(bc);
                vm.Execute();
                if (Convert.ToInt32(vm.GetGlobalVariable("result")) != total ||
                    Convert.ToInt32(vm.GetGlobalVariable("checksum")) != (long)total * 999 / 2)
                    throw new Exception("VM integrity");
            };
        }
        else run = () => Channels(backend == "Native", workers, perWorker, sharded);
        Console.Error.WriteLine($"{backend} {workers} {sharded} {weak}");
        for (int i = 0; i < 3; i++) run();
        for (int i = 0; i < 11; i++)
        {
            var cpuBefore = Process.GetCurrentProcess().TotalProcessorTime;
            var sw = Stopwatch.StartNew();
            run();
            sw.Stop();
            rows.Add(new { backend, workers, sharded, weak, total, sample = i,
                ms = sw.Elapsed.TotalMilliseconds,
                cpuMs = (Process.GetCurrentProcess().TotalProcessorTime - cpuBefore).TotalMilliseconds });
        }
    }
    Console.WriteLine(JsonSerializer.Serialize(rows));
}

static void Channels(bool native, int workers, int perWorker, bool sharded)
{
    int count = sharded ? workers : 1;
    var channels = Enumerable.Range(0, count).Select(_ => Channel.CreateBounded<object>(new BoundedChannelOptions(2048)
        { SingleReader = false, SingleWriter = false, AllowSynchronousContinuations = true })).ToArray();
    var ids = native ? [] : Enumerable.Range(0, count).Select(_ => ResourceManager.CreateBoundedChannel(2048)).ToArray();
    var done = new int[count];
    long sum = 0;
    int received = 0;
    using var gate = new ManualResetEventSlim(false);
    var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
    var threads = new List<Thread>();
    try
    {
        for (int w = 0; w < workers; w++)
        {
            int index = w;
            int ch = sharded ? w : 0;
            threads.Add(new Thread(() => {
                try {
                    gate.Wait();
                    for (int i = 0; i < perWorker; i++) {
                        object value = (index * perWorker + i) % 1000;
                        if (native) {
                            if (!channels[ch].Writer.TryWrite(value)) channels[ch].Writer.WriteAsync(value).AsTask().GetAwaiter().GetResult();
                        } else ResourceManager.SendChannel(ids[ch], value);
                    }
                    if (Interlocked.Increment(ref done[ch]) == (sharded ? 1 : workers)) {
                        if (native) channels[ch].Writer.Complete(); else ResourceManager.CloseChannel(ids[ch]);
                    }
                } catch (Exception ex) { errors.Enqueue(ex); }
            }) { IsBackground = true });
            threads.Add(new Thread(() => {
                try {
                    gate.Wait();
                    long localSum = 0;
                    int localCount = 0;
                    while (true) {
                        object? value;
                        if (native) {
                            try { value = channels[ch].Reader.ReadAsync().AsTask().GetAwaiter().GetResult(); }
                            catch (ChannelClosedException) { break; }
                        } else {
                            var item = ResourceManager.TryReceiveChannel(ids[ch], -1);
                            if (item.IsChannelClosed) break;
                            if (!item.Success) continue;
                            value = item.Value;
                        }
                        localSum += (int)value!;
                        localCount++;
                    }
                    Interlocked.Add(ref sum, localSum);
                    Interlocked.Add(ref received, localCount);
                } catch (Exception ex) { errors.Enqueue(ex); }
            }) { IsBackground = true });
        }
        foreach (var thread in threads) thread.Start();
        gate.Set();
        foreach (var thread in threads) if (!thread.Join(TimeSpan.FromSeconds(30))) throw new TimeoutException();
        if (errors.TryPeek(out var error)) throw error;
        int total = workers * perWorker;
        if (received != total || sum != (long)total * 999 / 2) throw new Exception("C# integrity");
    }
    finally { foreach (var id in ids) ResourceManager.DisposeChannel(id); }
}

static string VmCode(int workers, int perWorker, bool sharded)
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
                try { v <- ChannelTryReceive(ch, 10) } catch { break }
                if v != null { count <- count + 1; sum <- sum + v }
                elif AtomicIntGet(done) == required { break }
            }
            AtomicIntAdd(consumed, count)
            AtomicIntAdd(sums, sum)
        }
        """);
    for (int c = 0; c < (sharded ? workers : 1); c++)
        code.AppendLine($"ch{c} <- ChannelCreateBounded(2048)\nd{c} <- AtomicIntCreate(0)");
    for (int w = 0; w < workers; w++)
        code.AppendLine($"p{w} <- spawn(producer, ch{(sharded ? w : 0)}, d{(sharded ? w : 0)}, {w * perWorker}, {(w + 1) * perWorker}, {(sharded ? 1 : workers)})\nc{w} <- spawn(consumer, ch{(sharded ? w : 0)}, d{(sharded ? w : 0)}, {(sharded ? 1 : workers)})");
    for (int w = 0; w < workers; w++) code.AppendLine($"p{w}.Start()\nc{w}.Start()");
    for (int w = 0; w < workers; w++) code.AppendLine($"p{w}.Join()\nc{w}.Join()");
    code.AppendLine("result <- AtomicIntGet(consumed)\nchecksum <- AtomicIntGet(sums)\nAtomicIntDispose(consumed)\nAtomicIntDispose(sums)");
    for (int c = 0; c < (sharded ? workers : 1); c++) code.AppendLine($"ChannelDispose(ch{c})\nAtomicIntDispose(d{c})");
    return code.ToString();
}
