using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Old8Lang.AST.Expression;
using Old8Lang.Bytecode;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Concurrency;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;
using Old8Lang.Modules.Official;

namespace Old8Lang.Benchmarks.Benchmarks.CrossMode;

/// <summary>
/// 阶段 5 专项测试执行器：
/// 1. 真实负载（JSON、对象密集聚合、字符串构建解析、集合变换）三端 + C# 对照；
/// 2. 并发扩展性（1/2/4/8 工作者 Strong/Weak Scaling，记录吞吐、逐次延迟分布、全进程分配与消息完整性）；
/// 3. 冷启动与预构建产物（CLI -f/-il/-vm、预编译 .o8b、持久化 IL .dll 编译摊销）；
/// 4. 长时稳定负载内存曲线（含预热窗口、托管存活量、工作集、GC 次数与积压检查）。
/// </summary>
public static class Phase5WorkloadRunner
{
    public static int Run(string[] args)
    {
        string mode = "all";
        string outputDir = Path.Combine(Directory.GetCurrentDirectory(), "Reports", "Phase5");
        int soakMinutes = 30;
        int sampleIntervalSec = 60;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--realworld": mode = "realworld"; break;
                case "--concurrency": mode = "concurrency"; break;
                case "--startup": mode = "startup"; break;
                case "--soak": mode = "soak"; break;
                case "--out" when i + 1 < args.Length: outputDir = args[++i]; break;
                case "--minutes" when i + 1 < args.Length && int.TryParse(args[i + 1], out var m):
                    soakMinutes = m;
                    i++;
                    break;
                case "--interval-sec" when i + 1 < args.Length && int.TryParse(args[i + 1], out var s):
                    sampleIntervalSec = s;
                    i++;
                    break;
            }
        }

        Directory.CreateDirectory(outputDir);
        var hostBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(hostBuilder);
        var host = hostBuilder.Build();
        host.InstallAsDefault();
        Compiler.Compiler.CurrentLogLevel = Compiler.Compiler.LogLevel.Error;
        Compiler.Compiler.IlVerificationEnabled = false;

        bool success = true;
        switch (mode)
        {
            case "realworld":
                success = RunRealWorld(host, outputDir);
                break;
            case "concurrency":
                success = RunConcurrencyScaling(host, outputDir);
                break;
            case "startup":
                success = RunColdStartAndAmortization(host, outputDir);
                break;
            case "soak":
                success = RunLongMemorySoak(host, outputDir, soakMinutes, sampleIntervalSec);
                break;
            default:
                success &= RunRealWorld(host, outputDir);
                success &= RunConcurrencyScaling(host, outputDir);
                success &= RunColdStartAndAmortization(host, outputDir);
                break;
        }

        return success ? 0 : 1;
    }

    internal static CrossModeScenario[] GetRealWorldScenarios() =>
        [
            new(
                Name: "RealWorld_JsonSerialize_1k",
                Category: "RealWorld",
                OperationsCount: 1_000,
                OperationUnit: "records",
                SourceCode: """
                    class OrderItem {
                        public id:int <- 0
                        public qty:int <- 0
                        public price:int <- 0
                        func init(oid:int, q:int, p:int) -> void {
                            this.id <- oid
                            this.qty <- q
                            this.price <- p
                        }
                    }

                    jsonResult:string <- ""
                    func runJson(n:int) -> int {
                        totalLen:int <- 0
                        i:int <- 0
                        while i < n {
                            item:OrderItem <- OrderItem(i, 3, 100)
                            s:string <- JsonSerialize(item)
                            jsonResult <- s
                            totalLen <- totalLen + s.Length()
                            i <- i + 1
                        }
                        return totalLen
                    }

                    result:int <- runJson(1000)
                    """,
                ResultVariable: "result",
                ExpectedResult: -1, // JSON 长度因后端格式不同；单独验证序列化内容。
                CSharpBaseline: static () =>
                {
                    int total = 0;
                    for (int i = 0; i < 1_000; i++)
                    {
                        var json = JsonSerializer.Serialize(new { id = i, qty = 3, price = 100 });
                        total += json.Length;
                    }
                    return total;
                }),

            new(
                Name: "RealWorld_ObjectAggregate_5k",
                Category: "RealWorld",
                OperationsCount: 5_000,
                OperationUnit: "orders",
                SourceCode: """
                    class Order {
                        public amount:int <- 0
                        public discount:int <- 0
                        func init(a:int, d:int) -> void {
                            this.amount <- a
                            this.discount <- d
                        }
                        public func net() -> int {
                            if this.amount > 50 {
                                return this.amount - this.discount
                            }
                            return this.amount
                        }
                    }

                    func runOrders(n:int) -> int {
                        orders:list <- {}
                        i:int <- 0
                        while i < n {
                            o:Order <- Order((i % 100) + 1, 5)
                            orders.Add(o)
                            i <- i + 1
                        }
                        total:int <- 0
                        j:int <- 0
                        while j < n {
                            cur:Order <- orders[j]
                            total <- total + cur.net()
                            j <- j + 1
                        }
                        return total
                    }

                    result:int <- runOrders(5000)
                    """,
                ResultVariable: "result",
                ExpectedResult: 240_000L,
                CSharpBaseline: static () =>
                {
                    var list = new List<CSharpOrder>(5_000);
                    for (int i = 0; i < 5_000; i++)
                    {
                        list.Add(new CSharpOrder((i % 100) + 1, 5));
                    }
                    int total = 0;
                    for (int j = 0; j < 5_000; j++)
                    {
                        total += list[j].Net();
                    }
                    return total;
                },
                CSharpDynamicBaseline: static () =>
                {
                    var list = new List<object?>();
                    for (int i = 0; i < 5_000; i++)
                    {
                        list.Add(new CSharpOrder((i % 100) + 1, 5));
                    }
                    int total = 0;
                    for (int j = 0; j < 5_000; j++)
                    {
                        total += ((CSharpOrder)list[j]!).Net();
                    }
                    return total;
                }),

            new(
                Name: "RealWorld_CollectionFilterSum_5k",
                Category: "RealWorld",
                OperationsCount: 5_000,
                OperationUnit: "elements",
                SourceCode: """
                    func runFilterSum(n:int) -> int {
                        src:list <- {}
                        i:int <- 0
                        while i < n {
                            src.Add(i)
                            i <- i + 1
                        }
                        filtered:list <- {}
                        j:int <- 0
                        while j < n {
                            v:int <- src[j]
                            if v % 3 == 0 {
                                filtered.Add(v * 2)
                            }
                            j <- j + 1
                        }
                        total:int <- 0
                        k:int <- 0
                        cnt:int <- filtered.Count()
                        while k < cnt {
                            total <- total + filtered[k]
                            k <- k + 1
                        }
                        return total
                    }

                    result:int <- runFilterSum(5000)
                    """,
                ResultVariable: "result",
                ExpectedResult: 8_331_666L,
                CSharpBaseline: static () =>
                {
                    var src = new List<int>(5_000);
                    for (int i = 0; i < 5_000; i++) src.Add(i);
                    var filtered = new List<int>();
                    for (int j = 0; j < 5_000; j++)
                    {
                        if (src[j] % 3 == 0) filtered.Add(src[j] * 2);
                    }
                    int total = 0;
                    for (int k = 0; k < filtered.Count; k++) total += filtered[k];
                    return total;
                },
                CSharpDynamicBaseline: static () =>
                {
                    var src = new List<object?>();
                    for (int i = 0; i < 5_000; i++) src.Add(i);
                    var filtered = new List<object?>();
                    for (int j = 0; j < 5_000; j++)
                    {
                        int v = (int)src[j]!;
                        if (v % 3 == 0) filtered.Add(v * 2);
                    }
                    int total = 0;
                    for (int k = 0; k < filtered.Count; k++) total += (int)filtered[k]!;
                    return total;
                }),

            new(
                Name: "RealWorld_StringFormatParse_2k",
                Category: "RealWorld",
                OperationsCount: 2_000,
                OperationUnit: "lines",
                SourceCode: """
                    func runStringWork(n:int) -> int {
                        totalLen:int <- 0
                        i:int <- 0
                        while i < n {
                            line:string <- "user_" + i.ToStr() + ":score=" + (i * 3).ToStr()
                            totalLen <- totalLen + line.Length()
                            i <- i + 1
                        }
                        return totalLen
                    }

                    result:int <- runStringWork(2000)
                    """,
                ResultVariable: "result",
                ExpectedResult: 38_518L,
                CSharpBaseline: static () =>
                {
                    int total = 0;
                    for (int i = 0; i < 2_000; i++)
                    {
                        string line = "user_" + i.ToString(CultureInfo.InvariantCulture) + ":score=" + (i * 3).ToString(CultureInfo.InvariantCulture);
                        total += line.Length;
                    }
                    return total;
                })
        ];

    private static bool RunRealWorld(Old8Host host, string outputDir)
    {
        Console.WriteLine("=== [阶段 5.1] 真实负载三端 + C# 对照 ===");

        var scenarios = GetRealWorldScenarios();

        var sb = new StringBuilder();
        sb.AppendLine("# 阶段 5.1：真实负载三端与 C# 对照报告");
        sb.AppendLine();
        sb.AppendLine($"- 生成时间 (UTC): `{DateTime.UtcNow:O}`");
        sb.AppendLine("- 采样配置: Warmup=3, Iterations=5（真正交替轮次：每轮依次执行 CSharp / CSharpDynamic / IL / VM / Interpreter）");
        sb.AppendLine("- 校验口径: `RealWorld_JsonSerialize_1k` 的 1,000 条全量 JSON 语义校验独立在非计时校验轮次完成，热执行仅测等价序列化与长度累加。");
        sb.AppendLine();
        sb.AppendLine("| Scenario | Backend | Median (ms) | Mean (ms) | StdDev (ms) | Median Alloc (B) | Result | Status |");
        sb.AppendLine("|---|---|---:|---:|---:|---:|---:|---|");

        bool success = true;
        foreach (var sc in scenarios)
        {
            Console.WriteLine($"  测量真实负载: {sc.Name}...");
            var ast = host.CreateInterpreter().Build(sc.SourceCode);
            var bc = host.CreateBytecodeCompiler().Compile(ast);

            LangInterpreter? ilInterp = null;
            Action? ilAction;
            string? ilErr = null;
            try
            {
                ilInterp = host.CreateInterpreter();
                var ilAst = ilInterp.Build(sc.SourceCode);
                ilAction = Compiler.Compiler.Compile(ilAst, $"{sc.Name}.old8", ilInterp);
                ilAction();
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                ilErr = $"{ex.GetType().Name}: {ex.Message}";
                ilAction = null;
            }

            // 独立全量 JSON 语义校验轮次（非计时）
            var jsonValidationErrors = new Dictionary<string, string>(StringComparer.Ordinal);
            if (sc.Name == "RealWorld_JsonSerialize_1k")
            {
                ValidateAllJsonForBackend("CSharp", jsonValidationErrors, () =>
                {
                    var list = new List<string>(1_000);
                    for (int i = 0; i < 1_000; i++)
                    {
                        list.Add(JsonSerializer.Serialize(new { id = i, qty = 3, price = 100 }));
                    }
                    return list;
                });

                const string jsonVerifyScript = """
                    class OrderItem {
                        public id:int <- 0
                        public qty:int <- 0
                        public price:int <- 0
                        func init(oid:int, q:int, p:int) -> void {
                            this.id <- oid
                            this.qty <- q
                            this.price <- p
                        }
                    }

                    records:list <- {}
                    func runJsonCollect(n:int) -> int {
                        i:int <- 0
                        while i < n {
                            item:OrderItem <- OrderItem(i, 3, 100)
                            records.Add(JsonSerialize(item))
                            i <- i + 1
                        }
                        return records.Count()
                    }

                    result:int <- runJsonCollect(1000)
                    """;

                var verifyAst = host.CreateInterpreter().Build(jsonVerifyScript);
                var verifyBc = host.CreateBytecodeCompiler().Compile(verifyAst);

                if (ilErr is null)
                {
                    ValidateAllJsonForBackend("IL", jsonValidationErrors, () =>
                    {
                        var vInterp = host.CreateInterpreter();
                        var vAst = vInterp.Build(jsonVerifyScript);
                        var vAction = Compiler.Compiler.Compile(vAst, "RealWorld_JsonSerialize_1k_verify.old8", vInterp);
                        vAction();
                        return ExtractStringList(vInterp.Manager.GetValue(new LangId("records")));
                    });
                }

                ValidateAllJsonForBackend("VM", jsonValidationErrors, () =>
                {
                    var vm = host.CreateVirtualMachine(verifyBc);
                    vm.Execute();
                    return ExtractStringList(vm.GetGlobalVariable("records"));
                });

                ValidateAllJsonForBackend("Interpreter", jsonValidationErrors, () =>
                {
                    var interp = host.CreateInterpreter();
                    verifyAst.Run(interp.Manager);
                    return ExtractStringList(interp.Manager.GetValue(new LangId("records")));
                });
            }

            // 构造各后端执行委托，真正交替轮次测量
            var backends = new List<(string Name, Func<long>? Run, string? PreError)>
            {
                ("CSharp", () => sc.CSharpBaseline(), jsonValidationErrors.GetValueOrDefault("CSharp"))
            };
            if (sc.CSharpDynamicBaseline is not null)
            {
                backends.Add(("CSharpDynamic", () => sc.CSharpDynamicBaseline(), null));
            }
            backends.Add(ilErr is null && ilAction is not null && ilInterp is not null
                ? ("IL", () =>
                {
                    ilAction();
                    return CrossModeScenarioCatalog.ConvertToInt64(ilInterp.Manager.GetValue(new LangId(sc.ResultVariable)));
                }, jsonValidationErrors.GetValueOrDefault("IL"))
                : ("IL", null, ilErr));
            backends.Add(("VM", () =>
            {
                var vm = host.CreateVirtualMachine(bc);
                vm.Execute();
                return CrossModeScenarioCatalog.ConvertToInt64(vm.GetGlobalVariable(sc.ResultVariable));
            }, jsonValidationErrors.GetValueOrDefault("VM")));
            backends.Add(("Interpreter", () =>
            {
                var interp = host.CreateInterpreter();
                ast.Run(interp.Manager);
                return CrossModeScenarioCatalog.ConvertToInt64(interp.Manager.GetValue(new LangId(sc.ResultVariable)));
            }, jsonValidationErrors.GetValueOrDefault("Interpreter")));

            success &= MeasureRealWorldInterleaved(sb, sc, backends);
        }

        var path = Path.Combine(outputDir, $"phase5_realworld_{DateTime.Now:yyyyMMdd_HHmmss}.md");
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        Console.WriteLine($"真实负载报告: {path}");
        return success;
    }

    private static void ValidateAllJsonForBackend(
        string backend,
        Dictionary<string, string> errors,
        Func<IReadOnlyList<string>> collectRecords)
    {
        try
        {
            var records = collectRecords();
            if (!ValidateJsonRecords(records, expectedCount: 1_000, out var error))
            {
                errors[backend] = error ?? "全量 JSON 语义校验失败";
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException or JsonException)
        {
            errors[backend] = $"全量 JSON 语义校验异常: {ex.Message}";
        }
    }

    private static List<string> ExtractStringList(object? value)
    {
        var result = new List<string>();
        if (value is AST.Expression.Value.ListLangValue listVal)
        {
            foreach (var item in listVal.Values)
            {
                result.Add(JsonText(item));
            }
            return result;
        }

        if (value is System.Collections.IEnumerable enumerable and not string)
        {
            foreach (var item in enumerable)
            {
                result.Add(JsonText(item));
            }
            return result;
        }

        throw new InvalidOperationException($"无法从类型 {value?.GetType().Name ?? "null"} 提取 JSON 记录列表");
    }

    /// <summary>
    /// 校验全量 JSON 序列化记录（每条均须为合法 JSON 且 id == index, qty == 3, price == 100）。
    /// 任一记录损坏或数量不符即返回 false。
    /// </summary>
    public static bool ValidateJsonRecords(IReadOnlyList<string> records, int expectedCount, out string? error)
    {
        if (records.Count != expectedCount)
        {
            error = $"JSON 记录数量不匹配: 期望 {expectedCount}, 实际 {records.Count}";
            return false;
        }

        for (int i = 0; i < records.Count; i++)
        {
            try
            {
                ValidateJson(records[i], i);
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException or JsonException)
            {
                error = $"第 {i} 条 JSON 校验失败: {ex.Message}";
                return false;
            }
        }

        error = null;
        return true;
    }

    private static string JsonText(object? value) => value is LangValueType langValue
        ? (string?)langValue.GetValue() ?? string.Empty
        : (string?)value ?? string.Empty;

    private static void ValidateJson(string json, int expectedId)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.GetProperty("id").GetInt32() != expectedId ||
            root.GetProperty("qty").GetInt32() != 3 ||
            root.GetProperty("price").GetInt32() != 100)
            throw new InvalidOperationException("JSON 字段校验失败");
    }

    private static bool MeasureRealWorldInterleaved(
        StringBuilder sb,
        CrossModeScenario sc,
        IReadOnlyList<(string Name, Func<long>? Run, string? PreError)> backends)
    {
        const int warmupRounds = 3;
        const int measureRounds = 5;

        var errors = new string?[backends.Count];
        var lastResults = new long[backends.Count];
        var times = new double[backends.Count][];
        var allocs = new long[backends.Count][];

        for (int b = 0; b < backends.Count; b++)
        {
            errors[b] = backends[b].PreError;
            times[b] = new double[measureRounds];
            allocs[b] = new long[measureRounds];
        }

        // 交替预热
        for (int w = 0; w < warmupRounds; w++)
        {
            for (int b = 0; b < backends.Count; b++)
            {
                if (errors[b] is not null || backends[b].Run is null) continue;
                try
                {
                    long r = backends[b].Run!();
                    if (sc.ExpectedResult >= 0 && r != sc.ExpectedResult)
                    {
                        throw new InvalidOperationException($"期望 {sc.ExpectedResult}，实际 {r}");
                    }
                    if (sc.ExpectedResult < 0 && r <= 0)
                    {
                        throw new InvalidOperationException($"期望正数聚合结果，实际 {r}");
                    }
                    lastResults[b] = r;
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    errors[b] = ex.Message;
                }
            }
        }

        // 交替正式采样
        for (int i = 0; i < measureRounds; i++)
        {
            for (int b = 0; b < backends.Count; b++)
            {
                if (errors[b] is not null || backends[b].Run is null) continue;
                try
                {
                    var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                    var sw = Stopwatch.StartNew();
                    long r = backends[b].Run!();
                    sw.Stop();
                    allocs[b][i] = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - allocBefore);
                    times[b][i] = sw.Elapsed.TotalMilliseconds;
                    if (sc.ExpectedResult >= 0 && r != sc.ExpectedResult)
                    {
                        throw new InvalidOperationException($"期望 {sc.ExpectedResult}，实际 {r}");
                    }
                    lastResults[b] = r;
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    errors[b] = ex.Message;
                }
            }
        }

        bool allPassed = true;
        for (int b = 0; b < backends.Count; b++)
        {
            var backendName = backends[b].Name;
            if (errors[b] is not null || backends[b].Run is null)
            {
                allPassed = false;
                sb.AppendLine($"| {sc.Name} | {backendName} | - | - | - | - | - | FAIL: {(errors[b] ?? "UNSUPPORTED").Replace("|", "/")} |");
                continue;
            }

            Array.Sort(times[b]);
            Array.Sort(allocs[b]);
            double mean = times[b].Average();
            double median = times[b][measureRounds / 2];
            double stdDev = Math.Sqrt(times[b].Select(t => (t - mean) * (t - mean)).Sum() / (measureRounds - 1));
            sb.AppendLine(CultureInfo.InvariantCulture, $"| {sc.Name} | {backendName} | {median:F3} | {mean:F3} | {stdDev:F3} | {allocs[b][measureRounds / 2]:N0} | {lastResults[b]:N0} | OK |");
        }

        return allPassed;
    }

    private static bool RunConcurrencyScaling(Old8Host host, string outputDir)
    {
        Console.WriteLine("=== [阶段 5.2] 并发扩展性测试（1/2/4/8 Workers, Strong & Weak Scaling）===");

        var configs = new (string Mode, int Workers, int ItemsPerWorker)[]
        {
            // Strong Scaling: 固定总量 40,000 消息
            ("Strong_40k", 1, 40_000),
            ("Strong_40k", 2, 20_000),
            ("Strong_40k", 4, 10_000),
            ("Strong_40k", 8, 5_000),
            // Weak Scaling: 固定每工作者 10,000 消息
            ("Weak_10kPerWorker", 1, 10_000),
            ("Weak_10kPerWorker", 2, 10_000),
            ("Weak_10kPerWorker", 4, 10_000),
            ("Weak_10kPerWorker", 8, 10_000),
        };

        var sb = new StringBuilder();
        sb.AppendLine("# 阶段 5.2：VM 并发扩展性报告（Channel MPMC）");
        sb.AppendLine();
        sb.AppendLine($"- 生成时间 (UTC): `{DateTime.UtcNow:O}`");
        sb.AppendLine("- 分配统计口径：`GC.GetTotalAllocatedBytes(precise: true)`（覆盖全部生产者与消费者工作线程的全进程分配，非单线程计数）");
        sb.AppendLine("- 批次采样配置：每组预热 1 次 + 独立运行 7 轮，表格中 `Batch P50/P95/P99 (ms)` 为 **7 轮整批执行时长分位数**（线性插值），不是单消息尾延迟。");
        sb.AppendLine();
        sb.AppendLine("## 1. 整批吞吐与批次时长分布（无探针）");
        sb.AppendLine();
        sb.AppendLine("| ScalingMode | Workers (P+C) | TotalMsgs | Batch P50 (ms) | Batch P95 (ms) | Batch P99 (ms) | Throughput (msg/s) | Median Process Alloc (B) | B/msg | Integrity |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---|");

        bool success = true;
        foreach (var (mode, workers, itemsPerWorker) in configs)
        {
            long totalMsgs = (long)workers * itemsPerWorker;
            Console.WriteLine($"  测试并发: {mode} | {workers}P+{workers}C | {totalMsgs:N0} msgs...");
            try
            {
                var code = BuildChannelMpmcCode(workers, itemsPerWorker);
                var ast = host.CreateInterpreter().Build(code);
                var bc = host.CreateBytecodeCompiler().Compile(ast);

                // Warmup
                var warmVm = host.CreateVirtualMachine(bc);
                warmVm.Execute();
                long warmRes = CrossModeScenarioCatalog.ConvertToInt64(warmVm.GetGlobalVariable("result"));
                if (warmRes != totalMsgs)
                {
                    throw new InvalidOperationException($"并发消息丢失: 期望 {totalMsgs}, 实际 {warmRes}");
                }

                const int rounds = 7;
                var latencies = new double[rounds];
                var totalAllocs = new long[rounds];

                for (int r = 0; r < rounds; r++)
                {
                    var vm = host.CreateVirtualMachine(bc);
                    long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
                    var sw = Stopwatch.StartNew();
                    vm.Execute();
                    sw.Stop();
                    long allocAfter = GC.GetTotalAllocatedBytes(precise: true);

                    long res = CrossModeScenarioCatalog.ConvertToInt64(vm.GetGlobalVariable("result"));
                    if (res != totalMsgs)
                    {
                        throw new InvalidOperationException($"并发消息丢失: 期望 {totalMsgs}, 实际 {res}");
                    }

                    latencies[r] = sw.Elapsed.TotalMilliseconds;
                    totalAllocs[r] = Math.Max(0, allocAfter - allocBefore);
                }

                Array.Sort(latencies);
                Array.Sort(totalAllocs);
                double p50 = Percentile(latencies, 0.50);
                double p95 = Percentile(latencies, 0.95);
                double p99 = Percentile(latencies, 0.99);
                long medAlloc = totalAllocs[rounds / 2];
                double throughput = totalMsgs / (p50 / 1000.0);

                sb.AppendLine(CultureInfo.InvariantCulture, $"| {mode} | {workers}P+{workers}C | {totalMsgs:N0} | {p50:F2} | {p95:F2} | {p99:F2} | {throughput:N0} | {medAlloc:N0} | {(double)medAlloc / totalMsgs:F1} | PASS ({totalMsgs}/{totalMsgs}) |");
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                success = false;
                sb.AppendLine($"| {mode} | {workers}P+{workers}C | {totalMsgs:N0} | - | - | - | - | - | - | FAIL: {ex.Message.Replace("|", "/")} |");
            }
        }

        // 独立章节：单消息延迟诊断（带时间戳探针）
        sb.AppendLine();
        sb.AppendLine("## 2. 单消息延迟诊断（带 Stopwatch 时间戳探针）");
        sb.AppendLine();
        sb.AppendLine("- 说明：每条消息发送前打入 `Stopwatch.GetTimestamp()`，接收侧计算端到端耗时；分位算法为线性插值。带探针的吞吐含时间戳记录开销，不与第 1 节无探针吞吐直接对比。");
        sb.AppendLine();
        sb.AppendLine("| Implementation | Workers (P+C) | Samples | Msg P50 (µs) | Msg P95 (µs) | Msg P99 (µs) | Probe Throughput (msg/s) | Integrity |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---|");

        foreach (int workers in new[] { 1, 2, 4 })
        {
            const int perWorker = 2_000;
            success &= RunSingleMessageLatencyProbe(sb, "ResourceManager.Channel", workers, perWorker);
        }

        var path = Path.Combine(outputDir, $"phase5_concurrency_{DateTime.Now:yyyyMMdd_HHmmss}.md");
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        Console.WriteLine($"并发扩展性报告: {path}");
        return success;
    }

    private static bool RunSingleMessageLatencyProbe(StringBuilder sb, string label, int workers, int itemsPerWorker)
    {
        int totalMsgs = workers * itemsPerWorker;
        int channelId = ResourceManager.CreateBoundedChannel(2048);
        try
        {
            var latencyUs = new double[totalMsgs];
            int writeIndex = -1;
            int producerDone = 0;
            double ticksToUs = 1_000_000.0 / Stopwatch.Frequency;

            var swAll = Stopwatch.StartNew();
            var producers = new Task[workers];
            var consumers = new Task[workers];

            for (int p = 0; p < workers; p++)
            {
                producers[p] = Task.Run(() =>
                {
                    for (int i = 0; i < itemsPerWorker; i++)
                    {
                        ResourceManager.SendChannel(channelId, Stopwatch.GetTimestamp());
                    }

                    if (Interlocked.Increment(ref producerDone) == workers)
                    {
                        ResourceManager.CloseChannel(channelId);
                    }
                });
            }

            for (int c = 0; c < workers; c++)
            {
                consumers[c] = Task.Run(() =>
                {
                    while (true)
                    {
                        var res = ResourceManager.TryReceiveChannel(channelId, 10);
                        if (res.Success && res.Value is long sentTs)
                        {
                            long recvTs = Stopwatch.GetTimestamp();
                            int idx = Interlocked.Increment(ref writeIndex);
                            if (idx < totalMsgs)
                            {
                                latencyUs[idx] = Math.Max(0, (recvTs - sentTs) * ticksToUs);
                            }
                        }
                        else if (res.IsChannelClosed || Volatile.Read(ref producerDone) == workers)
                        {
                            if (res.IsChannelClosed) break;
                        }
                    }
                });
            }

            Task.WaitAll(producers);
            Task.WaitAll(consumers);
            swAll.Stop();

            int actualCount = writeIndex + 1;
            if (actualCount != totalMsgs)
            {
                sb.AppendLine($"| {label} | {workers}P+{workers}C | {actualCount:N0} | - | - | - | - | FAIL ({actualCount}/{totalMsgs}) |");
                return false;
            }

            Array.Sort(latencyUs);
            double p50 = Percentile(latencyUs, 0.50);
            double p95 = Percentile(latencyUs, 0.95);
            double p99 = Percentile(latencyUs, 0.99);
            double probeThroughput = totalMsgs / swAll.Elapsed.TotalSeconds;
            sb.AppendLine(CultureInfo.InvariantCulture, $"| {label} | {workers}P+{workers}C | {totalMsgs:N0} | {p50:F2} | {p95:F2} | {p99:F2} | {probeThroughput:N0} | PASS ({totalMsgs}/{totalMsgs}) |");
            return true;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            sb.AppendLine($"| {label} | {workers}P+{workers}C | 0 | - | - | - | - | FAIL: {ex.Message.Replace("|", "/")} |");
            return false;
        }
        finally
        {
            ResourceManager.DisposeChannel(channelId);
        }
    }

    private static bool RunColdStartAndAmortization(Old8Host host, string outputDir)
    {
        Console.WriteLine("=== [阶段 5.3] 进程冷启动、预编译字节码(.o8b)与持久化 IL DLL 摊销测试 ===");

        var appDll = Path.Combine(Directory.GetCurrentDirectory(), "apps", "Old8Lang.App", "bin", "Release", "net10.0", "Old8Lang.App.dll");
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8_phase5_startup_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var scales = new (string Name, int N, long Expected)[]
            {
                ("Short_100", 100, 4_950L),
                ("Medium_5k", 5_000, 12_497_500L),
                ("Long_50k", 50_000, 1_249_975_000L)
            };

            var sb = new StringBuilder();
            sb.AppendLine("# 阶段 5.3：进程冷启动与预编译产物（.o8b / IL .dll）摊销报告");
            sb.AppendLine();
            sb.AppendLine($"- 生成时间 (UTC): `{DateTime.UtcNow:O}`");
            sb.AppendLine($"- 预构建 CLI 路径: `{appDll}`（直接 `dotnet Old8Lang.App.dll`，不含 `dotnet run` 构建开销；OS 文件缓存可能为热，口径为进程冷启动）");
            sb.AppendLine("- 采样配置：每项独立测量 5 次取中位数");
            sb.AppendLine();
            sb.AppendLine("## 1. 独立子进程启动（CLI `-f` / `-il` / `-vm`）");
            sb.AppendLine();
            sb.AppendLine("| Scale | CLI `-f` (ms) | CLI `-il` (ms) | CLI `-vm` (ms) | Verified Output |");
            sb.AppendLine("|---|---:|---:|---:|---|");

            foreach (var (name, n, expected) in scales)
            {
                string scriptPath = Path.Combine(tempDir, $"{name}.old8");
                File.WriteAllText(scriptPath, BuildStartupScript(n, printResult: true));

                double fMs = MeasureCliProcessMedian(appDll, $"-f \"{scriptPath}\"", expected.ToString(CultureInfo.InvariantCulture));
                double ilMs = MeasureCliProcessMedian(appDll, $"-il \"{scriptPath}\"", expected.ToString(CultureInfo.InvariantCulture));
                double vmMs = MeasureCliProcessMedian(appDll, $"-vm \"{scriptPath}\"", expected.ToString(CultureInfo.InvariantCulture));

                sb.AppendLine(CultureInfo.InvariantCulture, $"| {name} | {fMs:F2} | {ilMs:F2} | {vmMs:F2} | OK ({expected}) |");
            }

            sb.AppendLine();
            sb.AppendLine("## 2. 进程内预编译产物加载与执行（`.o8b` 字节码 vs 持久化 IL `.dll`）");
            sb.AppendLine();
            sb.AppendLine("| Scale | `.o8b` Save (ms) | `.o8b` Load+Exec (ms) | `.o8b` Size (B) | IL `.dll` Compile (ms) | IL `.dll` Load+Exec (ms) | IL `.dll` HotExec (ms) | IL `.dll` Size (B) |");
            sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");

            foreach (var (name, n, expected) in scales)
            {
                string code = BuildStartupScript(n, printResult: false);
                var ast = host.CreateInterpreter().Build(code);

                // .o8b save + load + execute
                string o8bPath = Path.Combine(tempDir, $"{name}.o8b");
                var bc = host.CreateBytecodeCompiler().Compile(ast);
                var swSave = Stopwatch.StartNew();
                bc.SaveToFile(o8bPath);
                swSave.Stop();
                long o8bSize = new FileInfo(o8bPath).Length;

                var o8bLoadTimes = new double[5];
                for (int i = 0; i < 5; i++)
                {
                    var sw = Stopwatch.StartNew();
                    var loadedBc = BytecodeFile.LoadFromFile(o8bPath);
                    var vm = host.CreateVirtualMachine(loadedBc);
                    vm.Execute();
                    sw.Stop();
                    long actual = CrossModeScenarioCatalog.ConvertToInt64(vm.GetGlobalVariable("result"));
                    if (actual != expected) throw new InvalidOperationException($"o8b 校验失败: {actual} != {expected}");
                    o8bLoadTimes[i] = sw.Elapsed.TotalMilliseconds;
                }
                Array.Sort(o8bLoadTimes);

                // Persisted IL DLL compile + load + execute
                string dllPath = Path.Combine(tempDir, $"Old8Bench_{name}.dll");
                var swDllCompile = Stopwatch.StartNew();
                var dllInterp = host.CreateInterpreter();
                var dllAst = dllInterp.Build(code);
                var dllResult = PersistedIlCompiler.CompileToDll(
                    dllAst,
                    new DllCompilationOptions
                    {
                        OutputPath = dllPath,
                        AssemblyName = $"Old8Bench_{name}",
                        EntryClassName = "Old8Program",
                        CopyRuntimeDependencies = false
                    },
                    dllInterp,
                    $"{name}.old8");
                swDllCompile.Stop();
                if (!dllResult.Success)
                {
                    throw new InvalidOperationException($"持久化 DLL 编译失败: {dllResult.ErrorMessage}");
                }
                long dllSize = new FileInfo(dllPath).Length;

                var dllLoadExecTimes = new double[5];
                var dllHotExecTimes = new double[5];
                for (int i = 0; i < 5; i++)
                {
                    var sw = Stopwatch.StartNew();
                    var alc = new AssemblyLoadContext($"Old8BenchAlc_{name}_{i}", isCollectible: true);
                    try
                    {
                        var asm = alc.LoadFromAssemblyPath(dllPath);
                        var entryType = asm.GetType(dllResult.EntryTypeFullName)!;
                        var entryMethod = entryType.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)
                                          ?? entryType.GetMethod("Main", BindingFlags.Public | BindingFlags.Static)
                                          ?? asm.EntryPoint!;
                        Action invokeDelegate = entryMethod.GetParameters().Length == 0
                            ? (Action)entryMethod.CreateDelegate(typeof(Action))
                            : () => ((Action<string[]>)entryMethod.CreateDelegate(typeof(Action<string[]>)))([]);
                        invokeDelegate();
                        sw.Stop();
                        dllLoadExecTimes[i] = sw.Elapsed.TotalMilliseconds;

                        // Hot execute on already-loaded DLL delegate
                        invokeDelegate(); // warmup
                        var swHot = Stopwatch.StartNew();
                        invokeDelegate();
                        swHot.Stop();
                        dllHotExecTimes[i] = swHot.Elapsed.TotalMilliseconds;
                    }
                    finally
                    {
                        alc.Unload();
                    }
                }
                Array.Sort(dllLoadExecTimes);
                Array.Sort(dllHotExecTimes);

                sb.AppendLine(CultureInfo.InvariantCulture, $"| {name} | {swSave.Elapsed.TotalMilliseconds:F3} | {o8bLoadTimes[2]:F3} | {o8bSize:N0} | {swDllCompile.Elapsed.TotalMilliseconds:F2} | {dllLoadExecTimes[2]:F3} | {dllHotExecTimes[2]:F4} | {dllSize:N0} |");
            }

            var path = Path.Combine(outputDir, $"phase5_startup_{DateTime.Now:yyyyMMdd_HHmmss}.md");
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            Console.WriteLine($"冷启动与摊销报告: {path}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            Console.WriteLine($"冷启动与摊销测试失败: {ex.Message}");
            return false;
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }
            }
        }
    }

    public sealed record SoakSample(
        int ElapsedSec,
        string Phase,
        long VmIterations,
        long IlIterations,
        long MpmcBatches,
        double ManagedHeapMb,
        double? ForcedLiveMb,
        double WorkingSetMb,
        int Gen0,
        int Gen1,
        int Gen2,
        double TotalAllocMb,
        int ActiveThreads,
        int ThreadPayloads,
        int ActiveChannels,
        int ActiveResources);

    public sealed record SoakEvaluationResult(
        bool Passed,
        double FirstHalfMedianLiveMb,
        double SecondHalfMedianLiveMb,
        double LiveGrowthMb,
        double AllowedGrowthMb,
        int SteadyForcedSampleCount,
        int InitialSteadyResources,
        int FinalResources,
        IReadOnlyList<string> FailureReasons);

    /// <summary>
    /// 按预先固定的阶段 1 验收标准评估长时稳定性采样曲线：
    /// 1. 预热后强制 GC 存活量后段中位数相对前段增长不超过 max(5 MB, 10%)；
    /// 2. 静态并发资源数（Thread/Payload/Channel/总跟踪资源）无随已完成批次数持续增长；
    /// 3. 工作量持续推进且无停滞。
    /// </summary>
    public static SoakEvaluationResult EvaluateSoakSamples(IReadOnlyList<SoakSample> samples)
    {
        var failures = new List<string>();
        if (samples.Count < 2)
        {
            failures.Add($"采样点数不足: {samples.Count}");
            return new SoakEvaluationResult(false, 0, 0, 0, 5.0, 0, 0, 0, failures);
        }

        var last = samples[^1];
        if (last.VmIterations <= 0 || last.IlIterations <= 0 || last.MpmcBatches <= 0)
        {
            failures.Add($"工作量未推进: VM={last.VmIterations}, IL={last.IlIterations}, MPMC={last.MpmcBatches}");
        }

        // 取稳态（Steady + Final）的强制 GC 存活量样本；若短时运行未产生足够 Steady 样本，则回退到全部强制 GC 样本（不含 t=0）
        var steadyForced = samples
            .Where(static s => (s.Phase is "Steady" or "Final") && s.ForcedLiveMb.HasValue)
            .Select(static s => s.ForcedLiveMb!.Value)
            .ToArray();

        if (steadyForced.Length < 2)
        {
            steadyForced = [.. samples
                .Where(static s => s.ElapsedSec > 0 && s.ForcedLiveMb.HasValue)
                .Select(static s => s.ForcedLiveMb!.Value)];
        }

        double firstMedian = 0;
        double secondMedian = 0;
        double growthMb = 0;
        double allowedGrowthMb = 5.0;

        if (steadyForced.Length < 2)
        {
            failures.Add($"稳态强制 GC 存活量样本不足（仅 {steadyForced.Length} 个，至少需要 2 个）");
        }
        else
        {
            int mid = steadyForced.Length / 2;
            var firstHalf = steadyForced[..mid];
            var secondHalf = steadyForced[mid..];
            Array.Sort(firstHalf);
            Array.Sort(secondHalf);
            firstMedian = Percentile(firstHalf, 0.50);
            secondMedian = Percentile(secondHalf, 0.50);
            growthMb = secondMedian - firstMedian;
            allowedGrowthMb = Math.Max(5.0, firstMedian * 0.10);

            if (growthMb > allowedGrowthMb)
            {
                failures.Add($"强制 GC 存活量后段中位数增长超限: +{growthMb:F2} MB (前段 {firstMedian:F2} MB -> 后段 {secondMedian:F2} MB，允许上限 {allowedGrowthMb:F2} MB)");
            }
        }

        var steadySamples = samples.Where(static s => s.Phase is "Steady" or "Final").ToArray();
        int initialSteadyRes = steadySamples.Length > 0 ? steadySamples[0].ActiveResources : samples[0].ActiveResources;
        int finalRes = last.ActiveResources;
        int resGrowth = finalRes - initialSteadyRes;
        // 静态资源数不能随已完成线程数线性增长（允许少量瞬时残留上限 16）
        if (resGrowth > 16 || last.ActiveThreads > 16 || last.ThreadPayloads > 16 || last.ActiveChannels > 16)
        {
            failures.Add(
                $"静态并发资源存在滞留增长: ActiveResources {initialSteadyRes} -> {finalRes} (Threads={last.ActiveThreads}, Payloads={last.ThreadPayloads}, Channels={last.ActiveChannels})");
        }

        return new SoakEvaluationResult(
            Passed: failures.Count == 0,
            FirstHalfMedianLiveMb: firstMedian,
            SecondHalfMedianLiveMb: secondMedian,
            LiveGrowthMb: growthMb,
            AllowedGrowthMb: allowedGrowthMb,
            SteadyForcedSampleCount: steadyForced.Length,
            InitialSteadyResources: initialSteadyRes,
            FinalResources: finalRes,
            FailureReasons: failures);
    }

    private static bool RunLongMemorySoak(Old8Host host, string outputDir, int durationMinutes, int sampleIntervalSec)
    {
        Console.WriteLine($"=== [阶段 5.4] 长期稳定负载内存曲线测试（持续 {durationMinutes} 分钟，每 {sampleIntervalSec} 秒采样）===");

        const string soakScript = """
            class Item {
                public x:int <- 0
                public y:int <- 0
                func init(a:int, b:int) -> void {
                    this.x <- a
                    this.y <- b
                }
                public func calc(k:int) -> int {
                    this.x <- this.x + k
                    return this.x + this.y
                }
            }

            func runSoakUnit(n:int) -> int {
                sum:int <- 0
                i:int <- 0
                while i < n {
                    it:Item <- Item(i, 1)
                    sum <- sum + it.calc(2)
                    i <- i + 1
                }
                return sum
            }

            result:int <- runSoakUnit(200)
            """;

        var ast = host.CreateInterpreter().Build(soakScript);
        var bc = host.CreateBytecodeCompiler().Compile(ast);
        var mpmcCode = BuildChannelMpmcCode(2, 500);
        var mpmcBc = host.CreateBytecodeCompiler().Compile(host.CreateInterpreter().Build(mpmcCode));

        var ilInterp = host.CreateInterpreter();
        var ilAst = ilInterp.Build(soakScript);
        var ilAction = Compiler.Compiler.Compile(ilAst, "soak.old8", ilInterp);

        // 预热
        host.CreateVirtualMachine(bc).Execute();
        host.CreateVirtualMachine(mpmcBc).Execute();
        ilAction();

        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var csvPath = Path.Combine(outputDir, $"phase5_soak_{durationMinutes}min_{timestamp}.csv");
        var mdPath = Path.Combine(outputDir, $"phase5_soak_{durationMinutes}min_{timestamp}.md");

        var csv = new StringBuilder();
        csv.AppendLine("ElapsedSec,Phase,VmIterations,IlIterations,MpmcBatches,ManagedHeapMB,ForcedLiveMB,WorkingSetMB,Gen0,Gen1,Gen2,TotalAllocMB,ActiveThreads,ThreadPayloads,ActiveChannels,ActiveResources");

        int warmupSeconds = durationMinutes >= 5 ? 120 : Math.Min(20, durationMinutes * 20);
        var md = new StringBuilder();
        md.AppendLine($"# 阶段 5.4：长期稳定负载内存曲线报告（{durationMinutes} 分钟）");
        md.AppendLine();
        md.AppendLine($"- 启动时间 (UTC): `{DateTime.UtcNow:O}`");
        md.AppendLine($"- 预热窗口：前 `{warmupSeconds}` 秒标记为 `Warmup`，之后为 `Steady`");
        md.AppendLine("- 负载组合：每批次执行 20 次 VM 对象/方法脚本 + 20 次 IL 脚本 + 1 次 VM 2P2C 1,000 消息 Channel MPMC（全部校验结果）");
        md.AppendLine("- 预设验收标准：预热后强制 GC 存活量后段中位数相对前段增长 ≤ max(5 MB, 10%)，且静态并发资源数无持续增长。");
        md.AppendLine();
        md.AppendLine("| Elapsed (s) | Phase | VM Iters | IL Iters | MPMC Batches | Managed Heap (MB) | Forced Live (MB) | WorkingSet (MB) | Gen0/1/2 | TotalAlloc (MB) | Threads/Payloads/Ch/Res |");
        md.AppendLine("|---:|---|---:|---:|---:|---:|---:|---:|---|---:|---|");

        var recordedSamples = new List<SoakSample>();
        var totalSw = Stopwatch.StartNew();
        var sampleSw = Stopwatch.StartNew();
        long vmIters = 0, ilIters = 0, mpmcBatches = 0;
        long totalDurationSec = durationMinutes * 60L;
        int sampleCount = 0;

        // 初始采样（t=0）
        recordedSamples.Add(RecordSoakSample(0, "Warmup", vmIters, ilIters, mpmcBatches, forceFullGc: true, csv, md));

        while (totalSw.Elapsed.TotalSeconds < totalDurationSec)
        {
            for (int k = 0; k < 20; k++)
            {
                var vm = host.CreateVirtualMachine(bc);
                vm.Execute();
                long r = CrossModeScenarioCatalog.ConvertToInt64(vm.GetGlobalVariable("result"));
                if (r != 20_500L) throw new InvalidOperationException($"Soak VM 校验失败: {r}");
                vmIters++;

                ilAction();
                long ilR = CrossModeScenarioCatalog.ConvertToInt64(ilInterp.Manager.GetValue(new LangId("result")));
                if (ilR != 20_500L) throw new InvalidOperationException($"Soak IL 校验失败: {ilR}");
                ilIters++;
            }

            var mpmcVm = host.CreateVirtualMachine(mpmcBc);
            mpmcVm.Execute();
            long msgCount = CrossModeScenarioCatalog.ConvertToInt64(mpmcVm.GetGlobalVariable("result"));
            if (msgCount != 1_000L) throw new InvalidOperationException($"Soak MPMC 校验失败: {msgCount}");
            mpmcBatches++;

            if (sampleSw.Elapsed.TotalSeconds >= sampleIntervalSec)
            {
                sampleCount++;
                int elapsedSec = (int)Math.Round(totalSw.Elapsed.TotalSeconds);
                string phase = elapsedSec <= warmupSeconds ? "Warmup" : "Steady";
                bool doForcedGc = sampleCount % 5 == 0 || elapsedSec >= totalDurationSec - sampleIntervalSec;
                recordedSamples.Add(RecordSoakSample(elapsedSec, phase, vmIters, ilIters, mpmcBatches, doForcedGc, csv, md));
                File.WriteAllText(csvPath, csv.ToString(), Encoding.UTF8);
                File.WriteAllText(mdPath, md.ToString(), Encoding.UTF8);
                sampleSw.Restart();
            }
        }

        // 终态精确存活量采样
        recordedSamples.Add(RecordSoakSample((int)Math.Round(totalSw.Elapsed.TotalSeconds), "Final", vmIters, ilIters, mpmcBatches, forceFullGc: true, csv, md));

        var eval = EvaluateSoakSamples(recordedSamples);
        md.AppendLine();
        md.AppendLine("## 验收判定");
        md.AppendLine();
        md.AppendLine($"- 结论: **{(eval.Passed ? "PASS" : "FAIL")}**");
        md.AppendLine($"- 稳态强制 GC 样本数: `{eval.SteadyForcedSampleCount}`");
        md.AppendLine(CultureInfo.InvariantCulture, $"- 存活量前后段中位数: `{eval.FirstHalfMedianLiveMb:F2} MB` -> `{eval.SecondHalfMedianLiveMb:F2} MB`（增量 `{eval.LiveGrowthMb:+0.00;-0.00;0.00} MB`，允许上限 `{eval.AllowedGrowthMb:F2} MB`）");
        md.AppendLine($"- 静态并发资源数: `{eval.InitialSteadyResources}` -> `{eval.FinalResources}`");
        if (eval.FailureReasons.Count > 0)
        {
            md.AppendLine("- 失败原因:");
            foreach (var reason in eval.FailureReasons)
            {
                md.AppendLine($"  - {reason}");
            }
        }

        File.WriteAllText(csvPath, csv.ToString(), Encoding.UTF8);
        File.WriteAllText(mdPath, md.ToString(), Encoding.UTF8);
        Console.WriteLine($"长时内存曲线报告: {mdPath}");
        Console.WriteLine($"长时内存 CSV 数据: {csvPath}");
        Console.WriteLine($"长时内存验收结论: {(eval.Passed ? "PASS" : "FAIL")}");
        return eval.Passed;
    }

    private static SoakSample RecordSoakSample(
        int elapsedSec,
        string phase,
        long vmIters,
        long ilIters,
        long mpmcBatches,
        bool forceFullGc,
        StringBuilder csv,
        StringBuilder md)
    {
        double heapMb = GC.GetTotalMemory(forceFullCollection: false) / (1024.0 * 1024.0);
        double? forcedLiveMb = forceFullGc
            ? GC.GetTotalMemory(forceFullCollection: true) / (1024.0 * 1024.0)
            : null;
        using var proc = Process.GetCurrentProcess();
        proc.Refresh();
        double wsMb = proc.WorkingSet64 / (1024.0 * 1024.0);
        int g0 = GC.CollectionCount(0);
        int g1 = GC.CollectionCount(1);
        int g2 = GC.CollectionCount(2);
        double totalAllocMb = GC.GetTotalAllocatedBytes(precise: false) / (1024.0 * 1024.0);
        var resSnap = ResourceManager.GetActiveResourceSnapshot();

        csv.AppendLine(FormattableString.Invariant(
            $"{elapsedSec},{phase},{vmIters},{ilIters},{mpmcBatches},{heapMb:F2},{(forcedLiveMb.HasValue ? forcedLiveMb.Value.ToString("F2", CultureInfo.InvariantCulture) : "")},{wsMb:F2},{g0},{g1},{g2},{totalAllocMb:F1},{resSnap.Threads},{resSnap.ThreadPayloads},{resSnap.Channels},{resSnap.TotalTrackedResources}"));
        md.AppendLine(CultureInfo.InvariantCulture, 
            $"| {elapsedSec} | {phase} | {vmIters:N0} | {ilIters:N0} | {mpmcBatches:N0} | {heapMb:F2} | {(forcedLiveMb.HasValue ? forcedLiveMb.Value.ToString("F2", CultureInfo.InvariantCulture) : "-")} | {wsMb:F2} | {g0}/{g1}/{g2} | {totalAllocMb:F1} | {resSnap.Threads}/{resSnap.ThreadPayloads}/{resSnap.Channels}/{resSnap.TotalTrackedResources} |");
        Console.WriteLine($"  [Soak t={elapsedSec}s {phase}] VM={vmIters:N0}, IL={ilIters:N0}, MPMC={mpmcBatches:N0}, Heap={heapMb:F2}MB, Live={(forcedLiveMb.HasValue ? $"{forcedLiveMb.Value:F2}MB" : "-")}, WS={wsMb:F2}MB, GC={g0}/{g1}/{g2}, Res={resSnap.Threads}/{resSnap.ThreadPayloads}/{resSnap.Channels}/{resSnap.TotalTrackedResources}");

        return new SoakSample(
            ElapsedSec: elapsedSec,
            Phase: phase,
            VmIterations: vmIters,
            IlIterations: ilIters,
            MpmcBatches: mpmcBatches,
            ManagedHeapMb: heapMb,
            ForcedLiveMb: forcedLiveMb,
            WorkingSetMb: wsMb,
            Gen0: g0,
            Gen1: g1,
            Gen2: g2,
            TotalAllocMb: totalAllocMb,
            ActiveThreads: resSnap.Threads,
            ThreadPayloads: resSnap.ThreadPayloads,
            ActiveChannels: resSnap.Channels,
            ActiveResources: resSnap.TotalTrackedResources);
    }

    private static double MeasureCliProcessMedian(string appDll, string args, string expectedStdout)
    {
        var samples = new double[5];
        for (int i = 0; i < 5; i++)
        {
            var sw = Stopwatch.StartNew();
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = $"\"{appDll}\" {args}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            })!;
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            sw.Stop();

            if (proc.ExitCode != 0 || !stdout.Contains(expectedStdout, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"CLI 执行失败 ({args}): exit={proc.ExitCode}, out='{stdout.Trim()}', err='{stderr.Trim()}'");
            }

            samples[i] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(samples);
        return samples[samples.Length / 2];
    }

    private static string BuildStartupScript(int n, bool printResult) => $$"""
        func sumLoop(n:int) -> int {
            sum:int <- 0
            i:int <- 0
            while i < n {
                sum <- sum + i
                i <- i + 1
            }
            return sum
        }

        result:int <- sumLoop({{n}})
        {{(printResult ? "PrintLine(result.ToStr())" : "")}}
        """;

    private static string BuildChannelMpmcCode(int workers, int itemsPerWorker)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ch <- ChannelCreateBounded(2048)");
        sb.AppendLine("producerDone <- AtomicIntCreate(0)");
        sb.AppendLine("consumed <- AtomicIntCreate(0)");
        sb.AppendLine("func producer(start:int, end:int) -> void {");
        sb.AppendLine("    for i <- start, i < end, i <- i + 1 {");
        sb.AppendLine("        ChannelSend(ch, i)");
        sb.AppendLine("    }");
        sb.AppendLine("    done <- AtomicIntIncrement(producerDone)");
        sb.AppendLine($"    if done == {workers} {{ ChannelClose(ch) }}");
        sb.AppendLine("}");
        sb.AppendLine("func consumer() -> void {");
        sb.AppendLine("    while true {");
        sb.AppendLine("        v <- null");
        sb.AppendLine("        try { v <- ChannelTryReceive(ch, 10) } catch { break }");
        sb.AppendLine("        if v != null { AtomicIntIncrement(consumed) }");
        sb.AppendLine($"        elif AtomicIntGet(producerDone) == {workers} {{ break }}");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        for (int i = 0; i < workers; i++)
            sb.AppendLine($"p{i} <- spawn(producer, {i * itemsPerWorker}, {(i + 1) * itemsPerWorker})");
        for (int i = 0; i < workers; i++)
            sb.AppendLine($"c{i} <- spawn(consumer)");
        for (int i = 0; i < workers; i++)
            sb.AppendLine($"p{i}.Start()");
        for (int i = 0; i < workers; i++)
            sb.AppendLine($"c{i}.Start()");
        for (int i = 0; i < workers; i++)
            sb.AppendLine($"p{i}.Join()");
        for (int i = 0; i < workers; i++)
            sb.AppendLine($"c{i}.Join()");
        sb.AppendLine("result <- AtomicIntGet(consumed)");
        sb.AppendLine("AtomicIntDispose(producerDone)");
        sb.AppendLine("AtomicIntDispose(consumed)");
        sb.AppendLine("ChannelDispose(ch)");
        return sb.ToString();
    }

    private static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0) return 0;
        double idx = p * (sorted.Length - 1);
        int lo = (int)Math.Floor(idx);
        int hi = (int)Math.Ceiling(idx);
        return lo == hi ? sorted[lo] : sorted[lo] + (sorted[hi] - sorted[lo]) * (idx - lo);
    }

    private sealed class CSharpOrder(int amount, int discount)
    {
        public int Net() => amount > 50 ? amount - discount : amount;
    }
}
