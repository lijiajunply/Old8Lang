using System.Collections;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Old8Lang.Concurrency;
using Old8Lang.Hosting;

namespace Diagnostics;

internal static class ChannelWork
{
    internal const int DefaultCapacity = 2048;

    internal static (Old8Host Host, Old8Lang.Interpreter.LangInterpreter Interpreter) CreateHost()
    {
        var builder = new Old8HostBuilder();
        Old8Lang.Modules.Official.OfficialModules.RegisterAll(builder);
        var host = builder.Build();
        host.InstallAsDefault();
        return (host, host.CreateInterpreter());
    }

    private static void WriteJson(string path, object payload)
    {
        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
        Console.WriteLine($"wrote {path}");
    }

    internal sealed class Sample
    {
        public double Ms { get; set; }
        public double CpuMs { get; set; }
        public long AllocB { get; set; }
        public int Received { get; set; }
        public long Checksum { get; set; }
        public int Duplicates { get; set; }
        public int Missing { get; set; }
        public int OrderViolations { get; set; }
        public bool Ok { get; set; }
    }

    internal sealed class Cell
    {
        public string Layer { get; set; } = "";
        public int Workers { get; set; }
        public int Total { get; set; }
        public int TimeoutMs { get; set; }
        public int Capacity { get; set; }
        public List<Sample> Samples { get; set; } = [];
    }

    #region matrix

    internal static void RunMatrix(string outPath)
    {
        var cells = new List<Cell>();
        foreach (var layer in new[] { "native", "rm" })
        {
            foreach (var workers in new[] { 1, 2, 4, 8 })
                cells.Add(RunNativeOrRmCell(layer, workers, 40000, 0, DefaultCapacity, 5));
            cells.Add(RunNativeOrRmCell(layer, 4, 1000, 0, DefaultCapacity, 5));
            cells.Add(RunNativeOrRmCell(layer, 4, 200000, 0, DefaultCapacity, 3));
            cells.Add(RunNativeOrRmCell(layer, 4, 40000, 10, DefaultCapacity, 5));
            cells.Add(RunNativeOrRmCell(layer, 4, 40000, -1, DefaultCapacity, 5));
        }

        foreach (var workers in new[] { 1, 2, 4, 8 })
            cells.Add(RunVmCell(workers, 40000, 0, DefaultCapacity, 5));
        cells.Add(RunVmCell(4, 1000, 0, DefaultCapacity, 5));
        cells.Add(RunVmCell(4, 40000, 10, DefaultCapacity, 5));
        cells.Add(RunVmCell(4, 40000, -1, DefaultCapacity, 5));

        WriteJson(outPath, new
        {
            timestampUtc = DateTime.UtcNow,
            capacity = DefaultCapacity,
            environment = new
            {
                os = Environment.OSVersion.ToString(),
                processors = Environment.ProcessorCount,
                runtime = Environment.Version.ToString(),
                pid = Environment.ProcessId
            },
            cells
        });
    }

    private static Cell RunNativeOrRmCell(string layer, int workers, int total, int timeoutMs, int capacity,
        int samples)
    {
        if (total % workers != 0) throw new ArgumentException("total must divide workers");
        var cell = new Cell { Layer = layer, Workers = workers, Total = total, TimeoutMs = timeoutMs, Capacity = capacity };
        RunNativeOrRmOnce(layer, workers, total / workers, timeoutMs, capacity, warmup: true);
        for (var i = 0; i < samples; i++)
            cell.Samples.Add(RunNativeOrRmOnce(layer, workers, total / workers, timeoutMs, capacity, warmup: false));
        return cell;
    }

    private static Sample RunNativeOrRmOnce(string layer, int workers, int perWorker, int timeoutMs, int capacity,
        bool warmup)
    {
        var total = workers * perWorker;
        var seen = new int[total];
        var done = 0;
        var checksum = 0L;
        var received = 0;
        var orderViolations = 0;
        var orderLast = -1;

        Channel<object>? native = null;
        var channelId = 0;
        if (layer == "native")
        {
            native = Channel.CreateBounded<object>(new BoundedChannelOptions(capacity)
            {
                SingleReader = false,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait,
                AllowSynchronousContinuations = true
            });
        }
        else
        {
            channelId = ResourceManager.CreateBoundedChannel(capacity);
        }

        void Send(object value)
        {
            if (native is not null)
            {
                var writer = native.Writer;
                if (writer.TryWrite(value)) return;
                writer.WriteAsync(value).AsTask().GetAwaiter().GetResult();
            }
            else
            {
                ResourceManager.SendChannel(channelId, value);
            }
        }

        bool TryReceive(out object? value, out bool closed)
        {
            value = null;
            closed = false;
            if (native is not null)
            {
                var reader = native.Reader;
                if (reader.TryRead(out value)) return true;

                if (timeoutMs == 0)
                {
                    closed = reader.Completion.IsCompleted;
                    return false;
                }

                if (timeoutMs < 0)
                {
                    try
                    {
                        value = reader.ReadAsync().AsTask().GetAwaiter().GetResult();
                        return true;
                    }
                    catch (ChannelClosedException)
                    {
                        closed = true;
                        return false;
                    }
                }

                var spin = new SpinWait();
                var deadline = Stopwatch.GetTimestamp() + (long)(timeoutMs * (Stopwatch.Frequency / 1000d));
                while (Stopwatch.GetTimestamp() <= deadline)
                {
                    if (reader.TryRead(out value)) return true;
                    if (reader.Completion.IsCompleted)
                    {
                        closed = true;
                        return false;
                    }

                    spin.SpinOnce();
                }

                return false;
            }

            var result = ResourceManager.TryReceiveChannel(channelId, timeoutMs);
            value = result.Value;
            closed = result.IsChannelClosed;
            return result.Success;
        }

        void Producer(int p)
        {
            var start = p * perWorker;
            for (var k = 0; k < perWorker; k++) Send(start + k);
            if (Interlocked.Increment(ref done) == workers)
            {
                if (native is not null) native.Writer.Complete();
                else ResourceManager.CloseChannel(channelId);
            }
        }

        void Consumer()
        {
            while (true)
            {
                if (TryReceive(out var value, out var closed))
                {
                    var message = (int)value!;
                    Interlocked.Increment(ref seen[message]);
                    Interlocked.Add(ref checksum, message);
                    Interlocked.Increment(ref received);
                    if (workers == 1)
                    {
                        if (message <= orderLast) orderViolations++;
                        orderLast = message;
                    }

                    continue;
                }

                if (closed) break;
                if (Volatile.Read(ref done) == workers) break;
            }
        }

        var producers = new Thread[workers];
        var consumers = new Thread[workers];
        for (var i = 0; i < workers; i++)
        {
            var p = i;
            producers[i] = new Thread(() => Producer(p)) { IsBackground = true };
            consumers[i] = new Thread(Consumer) { IsBackground = true };
        }

        var alloc0 = GC.GetTotalAllocatedBytes(true);
        var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
        var sw = Stopwatch.StartNew();
        foreach (var t in consumers) t.Start();
        foreach (var t in producers) t.Start();
        foreach (var t in producers) t.Join();
        foreach (var t in consumers) t.Join();
        sw.Stop();
        var cpu = Process.GetCurrentProcess().TotalProcessorTime - cpu0;
        var alloc = GC.GetTotalAllocatedBytes(true) - alloc0;

        var duplicates = 0;
        var missing = 0;
        foreach (var count in seen)
        {
            if (count == 0) missing++;
            else if (count > 1) duplicates += count - 1;
        }

        if (native is null) ResourceManager.DisposeChannel(channelId);

        return new Sample
        {
            Ms = warmup ? 0 : sw.Elapsed.TotalMilliseconds,
            CpuMs = warmup ? 0 : cpu.TotalMilliseconds,
            AllocB = warmup ? 0 : alloc,
            Received = received,
            Checksum = checksum,
            Duplicates = duplicates,
            Missing = missing,
            OrderViolations = orderViolations,
            Ok = received == total && missing == 0 && duplicates == 0 && (workers != 1 || orderViolations == 0) &&
                 checksum == (long)total * (total - 1) / 2
        };
    }

    private static Cell RunVmCell(int workers, int total, int timeoutMs, int capacity, int samples,
        bool modulo1000 = false)
    {
        if (total % workers != 0) throw new ArgumentException("total must divide workers");
        var perWorker = total / workers;
        var code = BuildVmScript(workers, perWorker, timeoutMs, capacity, modulo1000);
        var (host, interpreter) = CreateHost();
        var ast = interpreter.Build(code);
        var bytecode = host.CreateBytecodeCompiler().Compile(ast);

        for (var i = 0; i < 2; i++)
        {
            var warm = host.CreateVirtualMachine(bytecode);
            warm.Execute();
        }

        var cell = new Cell { Layer = "vm", Workers = workers, Total = total, TimeoutMs = timeoutMs, Capacity = capacity };
        for (var i = 0; i < samples; i++)
        {
            var vm = host.CreateVirtualMachine(bytecode);
            var alloc0 = GC.GetTotalAllocatedBytes(true);
            var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
            var sw = Stopwatch.StartNew();
            vm.Execute();
            sw.Stop();
            var cpu = Process.GetCurrentProcess().TotalProcessorTime - cpu0;
            var alloc = GC.GetTotalAllocatedBytes(true) - alloc0;

            var received = Convert.ToInt32(vm.GetGlobalVariable("result"));
            var checksum = Convert.ToInt64(vm.GetGlobalVariable("checksum"));
            var violations = Convert.ToInt32(vm.GetGlobalVariable("violationsOut"));
            var expectedChecksum = ExpectedChecksum(total, modulo1000);
            cell.Samples.Add(new Sample
            {
                Ms = sw.Elapsed.TotalMilliseconds,
                CpuMs = cpu.TotalMilliseconds,
                AllocB = alloc,
                Received = received,
                Checksum = checksum,
                OrderViolations = violations,
                Ok = received == total && checksum == expectedChecksum && (workers != 1 || violations == 0)
            });
        }

        return cell;
    }

    private static string BuildVmScript(int workers, int perWorker, int timeoutMs, int capacity,
        bool modulo1000 = false)
    {
        var sumExpression = modulo1000 ? "sum <- sum + (v % 1000)" : "sum <- sum + v";
        var sb = new StringBuilder();
        sb.AppendLine("consumed <- AtomicIntCreate(0)");
        sb.AppendLine("sums <- AtomicIntCreate(0)");
        sb.AppendLine("violations <- AtomicIntCreate(0)");
        sb.AppendLine("done <- AtomicIntCreate(0)");
        sb.AppendLine("""
            func producer(ch:int, start:int, end:int, required:int) -> void {
                i <- start
                while i < end {
                    ChannelSend(ch, i)
                    i <- i + 1
                }
                n <- AtomicIntIncrement(done)
                if n == required { ChannelClose(ch) }
            }
            """);
        sb.AppendLine($$"""
            func consumer(ch:int, required:int) -> void {
                count <- 0
                sum <- 0
                viol <- 0
                last <- -1
                while true {
                    v <- null
                    v <- ChannelTryReceive(ch, {{timeoutMs}})
                    if v != null {
                        count <- count + 1
                        {{sumExpression}}
                        {{(workers == 1 ? "if v <= last { viol <- viol + 1 }\n            last <- v" : "")}}
                    } elif AtomicIntGet(done) == required {
                        break
                    }
                }
                AtomicIntAdd(consumed, count)
                AtomicIntAdd(sums, sum)
                AtomicIntAdd(violations, viol)
            }
            """);
        sb.AppendLine($"ch <- ChannelCreateBounded({capacity})");
        for (var p = 0; p < workers; p++)
            sb.AppendLine($"p{p} <- spawn(producer, ch, {p * perWorker}, {(p + 1) * perWorker}, {workers})");
        for (var c = 0; c < workers; c++)
            sb.AppendLine($"c{c} <- spawn(consumer, ch, {workers})");
        for (var p = 0; p < workers; p++) sb.AppendLine($"p{p}.Start()");
        for (var c = 0; c < workers; c++) sb.AppendLine($"c{c}.Start()");
        for (var p = 0; p < workers; p++) sb.AppendLine($"p{p}.Join()");
        for (var c = 0; c < workers; c++) sb.AppendLine($"c{c}.Join()");
        sb.AppendLine("result <- AtomicIntGet(consumed)");
        sb.AppendLine("checksum <- AtomicIntGet(sums)");
        sb.AppendLine("violationsOut <- AtomicIntGet(violations)");
        sb.AppendLine("AtomicIntDispose(consumed)");
        sb.AppendLine("AtomicIntDispose(sums)");
        sb.AppendLine("AtomicIntDispose(violations)");
        sb.AppendLine("AtomicIntDispose(done)");
        sb.AppendLine("ChannelDispose(ch)");
        return sb.ToString();
    }

    #endregion

    #region validation

    internal static void RunValidation(string outPath)
    {
        var rows = new List<object>();
        foreach (var layer in new[] { "native", "rm" })
        {
            rows.Add(ValidateNativeOrRm(layer, workers: 1, total: 1000, timeoutMs: 0));
            rows.Add(ValidateNativeOrRm(layer, workers: 4, total: 1000, timeoutMs: 0));
            rows.Add(ValidateNativeOrRm(layer, workers: 1, total: 40000, timeoutMs: 0));
        }

        rows.Add(ValidateVm(workers: 1, perWorker: 1000, timeoutMs: 0));
        rows.Add(ValidateVm(workers: 4, perWorker: 250, timeoutMs: 0));
        rows.Add(ValidateVm(workers: 1, perWorker: 40000, timeoutMs: 0));
        rows.Add(ValidateVm(workers: 4, perWorker: 250, timeoutMs: 10));

        WriteJson(outPath, new { timestampUtc = DateTime.UtcNow, rows });
    }

    internal static void RunVmLarge(string outPath)
    {
        var validation = ValidateVm(workers: 4, perWorker: 50000, timeoutMs: 0, modulo1000: true);
        var cell = RunVmCell(workers: 4, total: 200000, timeoutMs: 0, capacity: DefaultCapacity,
            samples: 3, modulo1000: true);
        WriteJson(outPath, new
        {
            timestampUtc = DateTime.UtcNow,
            note = "VM 200k cell: int32 atomic checksum would overflow; checksum is sum(v%1000), " +
                   "uniqueness/missing/order are still validated from the full ID lists",
            validation,
            cell
        });
    }

    internal static void RunScaling(string outPath)
    {
        const int perWorker = 40000;
        var cells = new List<Cell>();
        foreach (var layer in new[] { "native", "rm" })
            foreach (var workers in new[] { 1, 2, 4, 8 })
                cells.Add(RunNativeOrRmCell(layer, workers, perWorker * workers, 0, DefaultCapacity, 3));
        foreach (var workers in new[] { 1, 2, 4, 8 })
            cells.Add(RunVmCell(workers, perWorker * workers, 0, DefaultCapacity, 3, modulo1000: true));

        WriteJson(outPath, new
        {
            timestampUtc = DateTime.UtcNow,
            note = "weak scaling: per-worker total fixed at 40,000, total grows with workers; " +
                   "VM checksum is sum(v%1000) to avoid int32 atomic overflow",
            perWorker,
            capacity = DefaultCapacity,
            environment = new
            {
                os = Environment.OSVersion.ToString(),
                processors = Environment.ProcessorCount,
                runtime = Environment.Version.ToString(),
                pid = Environment.ProcessId
            },
            cells
        });
    }

    private static object ValidateNativeOrRm(string layer, int workers, int total, int timeoutMs)
    {
        var sample = RunNativeOrRmOnce(layer, workers, total / workers, timeoutMs, DefaultCapacity, warmup: false);
        return new
        {
            layer,
            workers,
            total,
            timeoutMs,
            sample.Received,
            expected = total,
            sample.Checksum,
            expectedChecksum = (long)total * (total - 1) / 2,
            sample.Duplicates,
            sample.Missing,
            orderChecked = workers == 1,
            sample.OrderViolations,
            sample.Ok,
            singleWriterOrder = workers == 1 ? (sample.OrderViolations == 0 ? "preserved" : "violated") : "not-applicable"
        };
    }

    private static object ValidateVm(int workers, int perWorker, int timeoutMs, bool modulo1000 = false)
    {
        var code = BuildVmValidationScript(workers, perWorker, timeoutMs, modulo1000);
        var (host, interpreter) = CreateHost();
        var ast = interpreter.Build(code);
        var bytecode = host.CreateBytecodeCompiler().Compile(ast);
        var vm = host.CreateVirtualMachine(bytecode);
        vm.Execute();

        var total = workers * perWorker;
        var expectedChecksum = ExpectedChecksum(total, modulo1000);
        var checksum = Convert.ToInt64(vm.GetGlobalVariable("checksum"));
        var count = Convert.ToInt32(vm.GetGlobalVariable("result"));
        var perConsumer = new List<int[]>();
        for (var c = 0; c < workers; c++)
        {
            var list = vm.GetGlobalVariable($"ids{c}");
            var ids = new List<int>();
            if (list is IEnumerable enumerable)
                foreach (var item in enumerable)
                    ids.Add(Convert.ToInt32(item));
            perConsumer.Add(ids.ToArray());
        }

        var merged = perConsumer.SelectMany(x => x).ToArray();
        var seen = new int[total];
        foreach (var id in merged)
            if (id >= 0 && id < total)
                seen[id]++;

        var duplicates = seen.Sum(x => x > 1 ? x - 1 : 0);
        var missing = seen.Count(x => x == 0);
        var orderViolations = 0;
        foreach (var consumerIds in perConsumer)
        {
            var last = new int[workers];
            Array.Fill(last, -1);
            foreach (var id in consumerIds)
            {
                var producer = id / perWorker;
                var index = id % perWorker;
                if (producer < 0 || producer >= workers || index <= last[producer]) orderViolations++;
                else last[producer] = index;
            }
        }

        return new
        {
            layer = "vm",
            workers,
            total,
            timeoutMs,
            checksumMode = modulo1000 ? "sum(v%1000)" : "sum(v)",
            received = count,
            expected = total,
            checksum,
            expectedChecksum,
            duplicates,
            missing,
            orderChecked = true,
            orderViolations,
            ok = count == total && checksum == expectedChecksum && duplicates == 0 && missing == 0 && orderViolations == 0,
            singleWriterOrder = orderViolations == 0 ? "preserved" : "violated"
        };
    }

    private static long ExpectedChecksum(int total, bool modulo1000)
    {
        if (!modulo1000) return (long)total * (total - 1) / 2;
        long sum = 0;
        for (var i = 0; i < total; i++) sum += i % 1000;
        return sum;
    }

    private static string BuildVmValidationScript(int workers, int perWorker, int timeoutMs, bool modulo1000)
    {
        var sb = new StringBuilder();
        sb.AppendLine("done <- AtomicIntCreate(0)");
        sb.AppendLine("sums <- AtomicIntCreate(0)");
        sb.AppendLine("consumed <- AtomicIntCreate(0)");
        for (var c = 0; c < workers; c++) sb.AppendLine($"ids{c} <- {{}}");
        sb.AppendLine("""
            func producer(ch:int, start:int, end:int, required:int) -> void {
                i <- start
                while i < end {
                    ChannelSend(ch, i)
                    i <- i + 1
                }
                n <- AtomicIntIncrement(done)
                if n == required { ChannelClose(ch) }
            }
            """);
        var sumExpression = modulo1000 ? "sum <- sum + (v % 1000)" : "sum <- sum + v";
        sb.AppendLine($$"""
            func consumer(ch:int, required:int, ids:list) -> void {
                count <- 0
                sum <- 0
                while true {
                    v <- null
                    v <- ChannelTryReceive(ch, {{timeoutMs}})
                    if v != null {
                        count <- count + 1
                        {{sumExpression}}
                        ids.Add(v)
                    } elif AtomicIntGet(done) == required {
                        break
                    }
                }
                AtomicIntAdd(consumed, count)
                AtomicIntAdd(sums, sum)
            }
            """);
        sb.AppendLine($"ch <- ChannelCreateBounded({DefaultCapacity})");
        for (var p = 0; p < workers; p++)
            sb.AppendLine($"p{p} <- spawn(producer, ch, {p * perWorker}, {(p + 1) * perWorker}, {workers})");
        for (var c = 0; c < workers; c++)
            sb.AppendLine($"c{c} <- spawn(consumer, ch, {workers}, ids{c})");
        for (var p = 0; p < workers; p++) sb.AppendLine($"p{p}.Start()");
        for (var c = 0; c < workers; c++) sb.AppendLine($"c{c}.Start()");
        for (var p = 0; p < workers; p++) sb.AppendLine($"p{p}.Join()");
        for (var c = 0; c < workers; c++) sb.AppendLine($"c{c}.Join()");
        sb.AppendLine("result <- AtomicIntGet(consumed)");
        sb.AppendLine("checksum <- AtomicIntGet(sums)");
        sb.AppendLine("AtomicIntDispose(consumed)");
        sb.AppendLine("AtomicIntDispose(sums)");
        sb.AppendLine("AtomicIntDispose(done)");
        sb.AppendLine("ChannelDispose(ch)");
        return sb.ToString();
    }

    #endregion

    #region edges

    internal static void RunEdges(string outPath, string only)
    {
        var rows = new List<object>();
        var cases = new (string Name, Func<object> Run)[]
        {
            ("empty-zero", () => EdgeEmptyPolling("native", 0)),
            ("empty-zero", () => EdgeEmptyPolling("rm", 0)),
            ("empty-ten", () => EdgeEmptyPolling("native", 10)),
            ("empty-ten", () => EdgeEmptyPolling("rm", 10)),
            ("closed-blocked", () => EdgeClosedBlocked("native")),
            ("closed-blocked", () => EdgeClosedBlocked("rm")),
            ("full-trysend-zero", () => EdgeFullTrySend("native", 0)),
            ("full-trysend-zero", () => EdgeFullTrySend("rm", 0)),
            ("full-trysend-ten", () => EdgeFullTrySend("native", 10)),
            ("full-trysend-ten", () => EdgeFullTrySend("rm", 10)),
            ("close-blocked-sender", () => EdgeCloseBlockedSender("native")),
            ("close-blocked-sender", () => EdgeCloseBlockedSender("rm")),
            ("dispose-blocked-receiver", () => EdgeDisposeBlockedReceiver("native")),
            ("dispose-blocked-receiver", () => EdgeDisposeBlockedReceiver("rm")),
            ("dispose-then-op", EdgeDisposeThenOp),
            ("close-twice", EdgeCloseTwice),
            ("vm-empty-zero", EdgeVmEmptyPolling),
            ("vm-dispose-blocked", EdgeVmDisposeBlocked)
        };

        foreach (var (name, run) in cases)
        {
            if (only != "all" && name != only) continue;
            rows.Add(new { @case = name, result = run() });
        }

        WriteJson(outPath, new { timestampUtc = DateTime.UtcNow, rows });
    }

    private static object EdgeEmptyPolling(string layer, int timeoutMs)
    {
        Channel<object>? native = null;
        var id = 0;
        if (layer == "native") native = Channel.CreateUnbounded<object>();
        else id = ResourceManager.CreateChannel();

        var failed = 0;
        var closed = 0;
        var calls = 0;
        var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 500)
        {
            bool success;
            bool isClosed;
            if (native is not null)
            {
                success = NativeTryReadWithPolicy(native.Reader, timeoutMs, out isClosed);
            }
            else
            {
                var r = ResourceManager.TryReceiveChannel(id, timeoutMs);
                success = r.Success;
                isClosed = r.IsChannelClosed;
            }

            if (success) throw new InvalidOperationException("empty channel returned value");
            if (isClosed) closed++; else failed++;
            calls++;
        }

        sw.Stop();
        var cpu = Process.GetCurrentProcess().TotalProcessorTime - cpu0;
        if (native is null) ResourceManager.DisposeChannel(id);
        return new
        {
            layer,
            timeoutMs,
            wallMs = sw.Elapsed.TotalMilliseconds,
            calls,
            failed,
            closed,
            cpuMs = cpu.TotalMilliseconds,
            callsPerMs = calls / sw.Elapsed.TotalMilliseconds
        };
    }

    private static bool NativeTryReadWithPolicy(ChannelReader<object> reader, int timeoutMs, out bool closed)
    {
        closed = false;
        if (reader.TryRead(out _)) return true;
        if (timeoutMs == 0)
        {
            closed = reader.Completion.IsCompleted;
            return false;
        }

        if (timeoutMs < 0)
        {
            try
            {
                reader.ReadAsync().AsTask().GetAwaiter().GetResult();
                return true;
            }
            catch (ChannelClosedException)
            {
                closed = true;
                return false;
            }
        }

        var spinWait = new SpinWait();
        var deadline = Stopwatch.GetTimestamp() + (long)(timeoutMs * (Stopwatch.Frequency / 1000d));
        while (Stopwatch.GetTimestamp() <= deadline)
        {
            if (reader.TryRead(out _)) return true;
            if (reader.Completion.IsCompleted)
            {
                closed = true;
                return false;
            }

            spinWait.SpinOnce();
        }

        return false;
    }

    private static bool NativeTryWriteWithPolicy(Channel<object> channel, object value, int timeoutMs)
    {
        var writer = channel.Writer;
        if (writer.TryWrite(value)) return true;
        if (timeoutMs == 0) return false;

        if (timeoutMs < 0)
        {
            try
            {
                writer.WriteAsync(value).AsTask().GetAwaiter().GetResult();
                return true;
            }
            catch (ChannelClosedException)
            {
                return false;
            }
        }

        var spinWait = new SpinWait();
        var deadline = Stopwatch.GetTimestamp() + (long)(timeoutMs * (Stopwatch.Frequency / 1000d));
        while (Stopwatch.GetTimestamp() <= deadline)
        {
            if (writer.TryWrite(value)) return true;
            if (channel.Reader.Completion.IsCompleted) return false;
            spinWait.SpinOnce();
        }

        return false;
    }

    private static object EdgeClosedBlocked(string layer)
    {
        Channel<object>? native = null;
        var id = 0;
        if (layer == "native") native = Channel.CreateUnbounded<object>();
        else id = ResourceManager.CreateChannel();

        var returned = new ManualResetEventSlim(false);
        var kind = "";
        long wakeTicks = 0;
        var consumer = new Thread(() =>
        {
            try
            {
                if (native is not null)
                {
                    try
                    {
                        native.Reader.ReadAsync().AsTask().GetAwaiter().GetResult();
                        kind = "value";
                    }
                    catch (ChannelClosedException)
                    {
                        kind = "closed";
                    }
                }
                else
                {
                    var r = ResourceManager.TryReceiveChannel(id, -1);
                    kind = r.Success ? "value" : r.IsChannelClosed ? "closed" : "failed";
                }
            }
            catch (Exception ex)
            {
                kind = ex.GetType().Name;
            }
            finally
            {
                wakeTicks = Stopwatch.GetTimestamp();
                returned.Set();
            }
        }) { IsBackground = true };
        consumer.Start();
        Thread.Sleep(100);
        var closeStart = Stopwatch.GetTimestamp();
        if (native is not null) native.Writer.Complete();
        else ResourceManager.CloseChannel(id);
        var woke = returned.Wait(2000);
        var latencyMs = woke ? (wakeTicks - closeStart) * 1000.0 / Stopwatch.Frequency : -1;
        if (native is null) ResourceManager.DisposeChannel(id);
        return new { layer, woke, kind, latencyMs };
    }

    private static object EdgeFullTrySend(string layer, int timeoutMs)
    {
        Channel<object>? native = null;
        var id = 0;
        if (layer == "native")
        {
            native = Channel.CreateBounded<object>(new BoundedChannelOptions(1)
            {
                FullMode = BoundedChannelFullMode.Wait,
                AllowSynchronousContinuations = true
            });
            native.Writer.TryWrite(0);
        }
        else
        {
            id = ResourceManager.CreateBoundedChannel(1);
            ResourceManager.SendChannel(id, 0);
        }

        var results = new List<bool>();
        var latencies = new List<double>();
        var iterations = timeoutMs == 0 ? 100_000 : 50;
        var swTotal = Stopwatch.StartNew();
        for (var i = 0; i < iterations; i++)
        {
            var sw = Stopwatch.StartNew();
            bool ok;
            if (native is not null) ok = NativeTryWriteWithPolicy(native, 1, timeoutMs);
            else ok = ResourceManager.TrySendChannel(id, 1, timeoutMs);
            sw.Stop();
            results.Add(ok);
            latencies.Add(sw.Elapsed.TotalMilliseconds);
        }

        swTotal.Stop();
        latencies.Sort();
        if (native is null)
        {
            ResourceManager.DisposeChannel(id);
        }

        return new
        {
            layer,
            timeoutMs,
            iterations,
            allFalse = results.All(x => !x),
            wallMs = swTotal.Elapsed.TotalMilliseconds,
            meanMs = latencies.Average(),
            p50Ms = latencies[latencies.Count / 2],
            p99Ms = latencies[(int)(latencies.Count * 0.99)]
        };
    }

    private static object EdgeCloseBlockedSender(string layer)
    {
        Channel<object>? native = null;
        var id = 0;
        if (layer == "native")
        {
            native = Channel.CreateBounded<object>(new BoundedChannelOptions(1)
            {
                FullMode = BoundedChannelFullMode.Wait,
                AllowSynchronousContinuations = true
            });
            native.Writer.TryWrite(0);
        }
        else
        {
            id = ResourceManager.CreateBoundedChannel(1);
            ResourceManager.SendChannel(id, 0);
        }

        var senderStarted = new ManualResetEventSlim(false);
        var senderDone = new ManualResetEventSlim(false);
        var outcome = "";
        var sendThread = new Thread(() =>
        {
            senderStarted.Set();
            try
            {
                if (native is not null) native.Writer.WriteAsync(1).AsTask().GetAwaiter().GetResult();
                else ResourceManager.SendChannel(id, 1);
                outcome = "completed";
            }
            catch (ChannelClosedException)
            {
                outcome = "ChannelClosedException";
            }
            catch (Exception ex)
            {
                outcome = ex.GetType().Name + ": " + ex.Message;
            }
            finally
            {
                senderDone.Set();
            }
        }) { IsBackground = true };
        sendThread.Start();
        senderStarted.Wait();
        Thread.Sleep(100);
        var closeSw = Stopwatch.StartNew();
        if (native is not null) native.Writer.Complete();
        else ResourceManager.CloseChannel(id);
        var done = senderDone.Wait(2000);
        closeSw.Stop();
        if (native is null) ResourceManager.DisposeChannel(id);
        return new
        {
            layer,
            senderCompleted = done,
            outcome,
            closeToSenderCompletionMs = done ? closeSw.Elapsed.TotalMilliseconds : -1
        };
    }

    private static object EdgeDisposeBlockedReceiver(string layer)
    {
        Channel<object>? native = null;
        var id = 0;
        if (layer == "native") native = Channel.CreateUnbounded<object>();
        else id = ResourceManager.CreateChannel();

        var started = new ManualResetEventSlim(false);
        var returned = new ManualResetEventSlim(false);
        var kind = "";
        var consumer = new Thread(() =>
        {
            try
            {
                started.Set();
                if (native is not null)
                {
                    try
                    {
                        native.Reader.ReadAsync().AsTask().GetAwaiter().GetResult();
                        kind = "value";
                    }
                    catch (ChannelClosedException)
                    {
                        kind = "closed";
                    }
                }
                else
                {
                    var r = ResourceManager.TryReceiveChannel(id, -1);
                    kind = r.Success ? "value" : r.IsChannelClosed ? "closed" : "failed";
                }
            }
            catch (Exception ex)
            {
                kind = ex.GetType().Name;
            }
            finally
            {
                returned.Set();
            }
        }) { IsBackground = true };
        consumer.Start();
        started.Wait();
        Thread.Sleep(100);
        if (native is not null) { /* dropping the reference is the closest native analogue */ }
        else ResourceManager.DisposeChannel(id);
        var woke = returned.Wait(1500);
        return new
        {
            layer,
            disposition = "dispose",
            receiverReturnedWithin1500ms = woke,
            outcome = woke ? kind : "still-blocked",
            note = "dispose currently removes the resource entry but does not complete the underlying channel"
        };
    }

    private static object EdgeDisposeThenOp()
    {
        var id = ResourceManager.CreateBoundedChannel(4);
        ResourceManager.SendChannel(id, 42);
        ResourceManager.DisposeChannel(id);

        string sendOutcome;
        try
        {
            ResourceManager.SendChannel(id, 43);
            sendOutcome = "completed";
        }
        catch (Exception ex)
        {
            sendOutcome = ex.GetType().Name + ": " + ex.Message;
        }

        string receiveOutcome;
        try
        {
            var r = ResourceManager.TryReceiveChannel(id, 0);
            receiveOutcome = r.Success ? "value" : r.IsChannelClosed ? "closed" : "failed";
        }
        catch (Exception ex)
        {
            receiveOutcome = ex.GetType().Name + ": " + ex.Message;
        }

        return new { layer = "rm", sendAfterDispose = sendOutcome, receiveAfterDispose = receiveOutcome };
    }

    private static object EdgeCloseTwice()
    {
        var native = Channel.CreateBounded<object>(4);
        native.Writer.Complete();
        string secondNative;
        try
        {
            native.Writer.Complete();
            secondNative = "completed";
        }
        catch (Exception ex)
        {
            secondNative = ex.GetType().Name;
        }

        var id = ResourceManager.CreateBoundedChannel(4);
        ResourceManager.CloseChannel(id);
        string secondRm;
        try
        {
            ResourceManager.CloseChannel(id);
            secondRm = "completed";
        }
        catch (Exception ex)
        {
            secondRm = ex.GetType().Name;
        }

        ResourceManager.DisposeChannel(id);
        return new { layer = "native+rm", secondNative, secondRm };
    }

    private static object EdgeVmEmptyPolling()
    {
        var code = """
            ch <- ChannelCreate()
            calls <- 0
            failed <- 0
            i <- 0
            while i < 200000 {
                v <- ChannelTryReceive(ch, 0)
                if v == null { failed <- failed + 1 }
                calls <- calls + 1
                i <- i + 1
            }
            ChannelDispose(ch)
            """;
        try
        {
            var (host, interpreter) = CreateHost();
            var ast = interpreter.Build(code);
            var bytecode = host.CreateBytecodeCompiler().Compile(ast);
            var vm = host.CreateVirtualMachine(bytecode);
            var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
            var sw = Stopwatch.StartNew();
            vm.Execute();
            sw.Stop();
            var cpu = Process.GetCurrentProcess().TotalProcessorTime - cpu0;
            return new
            {
                layer = "vm",
                calls = Convert.ToInt32(vm.GetGlobalVariable("calls")),
                failed = Convert.ToInt32(vm.GetGlobalVariable("failed")),
                wallMs = sw.Elapsed.TotalMilliseconds,
                cpuMs = cpu.TotalMilliseconds,
                note = "VM-side polling loop; compare per-call cost with native/RM cells"
            };
        }
        catch (Exception ex)
        {
            return new { layer = "vm", error = ex.GetType().Name + ": " + ex.Message };
        }
    }

    private static object EdgeVmDisposeBlocked()
    {
        var code = """
            ch <- ChannelCreate()
            started <- AtomicIntCreate(0)
            func consumer(ch:int, started:int) -> void {
                AtomicIntIncrement(started)
                v <- null
                v <- ChannelTryReceive(ch, -1)
            }
            t <- spawn(consumer, ch, started)
            t.Start()
            while AtomicIntGet(started) == 0 { Sleep(1) }
            Sleep(100)
            ChannelDispose(ch)
            Sleep(1000)
            alive <- t.IsAlive()
            AtomicIntDispose(started)
            """;
        try
        {
            var (host, interpreter) = CreateHost();
            var ast = interpreter.Build(code);
            var bytecode = host.CreateBytecodeCompiler().Compile(ast);
            var vm = host.CreateVirtualMachine(bytecode);
            vm.Execute();
            return new
            {
                layer = "vm",
                consumerAliveAfterDispose = Convert.ToBoolean(vm.GetGlobalVariable("alive")),
                note = "blocked consumer is not released by ChannelDispose"
            };
        }
        catch (Exception ex)
        {
            return new { layer = "vm", error = ex.GetType().Name + ": " + ex.Message };
        }
    }

    #endregion

    #region latency

    private sealed class LatencyMessage
    {
        public int Id { get; init; }
        public long Timestamp { get; init; }
    }

    internal static void RunLatency(string outPath)
    {
        var rows = new List<object>
        {
            MeasureLatency("native", 40000, 7),
            MeasureLatency("rm", 40000, 7)
        };
        WriteJson(outPath, new { timestampUtc = DateTime.UtcNow, rows });
    }

    private static object MeasureLatency(string layer, int total, int samples)
    {
        var rows = new List<object>();
        for (var sample = 0; sample < samples; sample++)
        {
            Channel<object>? native = null;
            var id = 0;
            if (layer == "native") native = Channel.CreateUnbounded<object>();
            else id = ResourceManager.CreateChannel();

            var latencies = new double[total];
            var received = 0;
            var consumer = new Thread(() =>
            {
                while (received < total)
                {
                    object? value = null;
                    var got = false;
                    if (native is not null)
                    {
                        if (native.Reader.TryRead(out value)) got = true;
                    }
                    else
                    {
                        var r = ResourceManager.TryReceiveChannel(id, 0);
                        if (r.Success)
                        {
                            value = r.Value;
                            got = true;
                        }
                    }

                    if (!got) continue;
                    var msg = (LatencyMessage)value!;
                    latencies[received] = Stopwatch.GetElapsedTime(msg.Timestamp).TotalMilliseconds;
                    received++;
                }
            }) { IsBackground = true };
            consumer.Start();

            for (var i = 0; i < total; i++)
            {
                var msg = new LatencyMessage { Id = i, Timestamp = Stopwatch.GetTimestamp() };
                if (native is not null) native.Writer.TryWrite(msg);
                else ResourceManager.SendChannel(id, msg);
            }

            consumer.Join();
            if (native is null) ResourceManager.DisposeChannel(id);

            var ordered = latencies.OrderBy(x => x).ToArray();
            rows.Add(new
            {
                sample,
                total,
                p50 = ordered[ordered.Length / 2],
                p90 = ordered[(int)(ordered.Length * 0.90)],
                p99 = ordered[(int)(ordered.Length * 0.99)],
                max = ordered[^1],
                mean = ordered.Average()
            });
        }

        return new { layer, total, samples = rows };
    }

    #endregion

    #region sustained load (external sampling)

    internal static int RunLoad(string[] args)
    {
        var layer = args.Length > 1 ? args[1] : "rm";
        var workers = args.Length > 2 ? int.Parse(args[2]) : 4;
        var seconds = args.Length > 3 ? int.Parse(args[3]) : 10;
        var wait = args.Length > 4 ? int.Parse(args[4]) : 0;

        Console.WriteLine($"load layer={layer} workers={workers} seconds={seconds} timeout={wait} pid={Environment.ProcessId}");
        var rounds = RunSustained(layer, workers, seconds, wait);
        Console.WriteLine($"load done rounds={rounds}");
        return 0;
    }

    internal static int RunSustained(string layer, int workers, int seconds, int wait)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency);
        var rounds = 0;

        if (layer == "vm")
        {
            var code = BuildVmLoadScript(workers, seconds, wait);
            var (host, interpreter) = CreateHost();
            var ast = interpreter.Build(code);
            var bytecode = host.CreateBytecodeCompiler().Compile(ast);
            var vm = host.CreateVirtualMachine(bytecode);
            vm.Execute();
            rounds = Convert.ToInt32(vm.GetGlobalVariable("result"));
        }
        else
        {
            rounds = (int)RunSustainedNativeOrRm(layer, workers, seconds, wait);
        }

        return rounds;
    }

    private static string BuildVmLoadScript(int workers, int seconds, int timeoutMs)
    {
        var perWorker = Math.Max(4000, seconds * 400_000);
        var sb = new StringBuilder();
        sb.AppendLine("consumed <- AtomicIntCreate(0)");
        sb.AppendLine("done <- AtomicIntCreate(0)");
        sb.AppendLine("""
            func loadProducer(ch:int, count:int, required:int) -> void {
                i <- 0
                while i < count {
                    ChannelSend(ch, i % 1000)
                    i <- i + 1
                }
                n <- AtomicIntIncrement(done)
                if n == required { ChannelClose(ch) }
            }
            """);
        sb.AppendLine($$"""
            func loadConsumer(ch:int, required:int) -> void {
                count <- 0
                while true {
                    v <- null
                    v <- ChannelTryReceive(ch, {{timeoutMs}})
                    if v != null {
                        count <- count + 1
                    } elif AtomicIntGet(done) == required {
                        break
                    }
                }
                AtomicIntAdd(consumed, count)
            }
            """);
        sb.AppendLine($"ch <- ChannelCreateBounded({DefaultCapacity})");
        for (var p = 0; p < workers; p++)
            sb.AppendLine($"p{p} <- spawn(loadProducer, ch, {perWorker}, {workers})");
        for (var c = 0; c < workers; c++)
            sb.AppendLine($"c{c} <- spawn(loadConsumer, ch, {workers})");
        for (var p = 0; p < workers; p++)
            sb.AppendLine($"p{p}.Start()");
        for (var c = 0; c < workers; c++)
            sb.AppendLine($"c{c}.Start()");
        for (var p = 0; p < workers; p++)
            sb.AppendLine($"p{p}.Join()");
        for (var c = 0; c < workers; c++)
            sb.AppendLine($"c{c}.Join()");
        sb.AppendLine("result <- AtomicIntGet(consumed)");
        sb.AppendLine("PrintLine(result.ToStr())");
        return sb.ToString();
    }

    private static long RunSustainedNativeOrRm(string layer, int workers, int seconds, int wait)
    {
        Channel<object>? native = null;
        var id = 0;
        if (layer == "native")
        {
            native = Channel.CreateBounded<object>(new BoundedChannelOptions(DefaultCapacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                AllowSynchronousContinuations = true,
                SingleReader = false,
                SingleWriter = false
            });
        }
        else
        {
            id = ResourceManager.CreateBoundedChannel(DefaultCapacity);
        }

        var deadline = Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency);
        long sent = 0;
        long received = 0;
        var producersLeft = workers;
        var threads = new List<Thread>();

        for (var p = 0; p < workers; p++)
        {
            var t = new Thread(() =>
            {
                long local = 0;
                long okCount = 0;
                try
                {
                    while (Stopwatch.GetTimestamp() < deadline)
                    {
                        bool ok;
                        if (native is not null)
                        {
                            ok = NativeTryWriteWithPolicy(native, local, wait);
                        }
                        else
                        {
                            ok = ResourceManager.TrySendChannel(id, local, wait);
                        }

                        if (!ok)
                        {
                            if (wait != 0) break;
                            Thread.SpinWait(40);
                            continue;
                        }

                        okCount++;
                        local++;
                    }
                }
                catch (ChannelClosedException)
                {
                }
                finally
                {
                    Interlocked.Add(ref sent, okCount);
                    if (Interlocked.Decrement(ref producersLeft) == 0)
                    {
                        if (native is not null) native.Writer.TryComplete();
                        else ResourceManager.CloseChannel(id);
                    }
                }
            }) { IsBackground = true };
            threads.Add(t);
        }

        for (var c = 0; c < workers; c++)
        {
            var t = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        if (native is not null)
                        {
                            native.Reader.ReadAsync().AsTask().GetAwaiter().GetResult();
                            Interlocked.Increment(ref received);
                        }
                        else
                        {
                            var r = ResourceManager.TryReceiveChannel(id, -1);
                            if (r.Success)
                            {
                                Interlocked.Increment(ref received);
                            }
                            else if (r.IsChannelClosed)
                            {
                                break;
                            }
                        }
                    }
                    catch (ChannelClosedException)
                    {
                        break;
                    }
                    catch (AggregateException ex) when (ex.InnerException is ChannelClosedException)
                    {
                        break;
                    }
                }
            }) { IsBackground = true };
            threads.Add(t);
        }

        foreach (var t in threads) t.Start();
        foreach (var t in threads) t.Join(TimeSpan.FromSeconds(seconds + 60));

        if (native is null) ResourceManager.DisposeChannel(id);
        Console.WriteLine($"sustained layer={layer} workers={workers} sent={sent} received={received} dropped={sent - received}");
        return sent;
    }

    #endregion
}
