using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 全局函数（API-GLB）公共行为契约：转换/JSON/惰性序列/并发原语/反射/数据流。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiGlobalFunctionsConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-GLB-001-N1",
            ApiIds = ["API-GLB-062", "API-GLB-106", "API-GLB-107", "API-GLB-108", "API-GLB-109",
                "API-GLB-110", "API-GLB-111", "API-GLB-112", "API-GLB-113"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                a <- int("42")
                b <- double("2.5")
                c <- bool("true")
                d <- char(65)
                e <- Len("hello")
                f <- Type(42)
                g <- Type({1, 2})
                h <- Type({"a": 1})
                i <- Range(1, 4, 1)
                j <- Len(i)
                k <- Type(true)
                l <- Type(null)
                d1 <- Dict()
                d1.Add("k", 1)
                t1 <- Tuple()
                PrintLine($"{a}|{b}|{c}|{d}|{e}|{f}|{g}|{h}|{i}|{j}|{k}|{l}|{d1.Count()}")
                """,
            ObservedGlobals = ["a", "d", "e"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "42|2.5|true|A|5|Int|List|Dictionary|[1, 2, 3]|3|Bool|Null|1\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.Int(42),
                    ["d"] = ObservedValue.Char('A'),
                    ["e"] = ObservedValue.Int(5)
                })
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-002-N1",
            ApiIds = ["API-GLB-070", "API-GLB-071", "API-GLB-074", "API-GLB-075",
                "API-GLB-076", "API-GLB-077", "API-GLB-078", "API-GLB-079"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                j1 <- JsonSerialize({"a": 1, "b": {2, 3}})
                PrintLine(j1)
                PrintLine(JsonIsValid(j1).ToStr())
                o <- JsonDeserialize(j1)
                PrintLine(o["a"].ToStr())
                PrintLine(JsonGetValue(j1, "b[0]").ToStr())
                PrintLine(JsonMinify("{ \"x\" : 1 }"))
                PrintLine(JsonPrettify("{\"x\":1}").Length())
                PrintLine(JsonCompare("{\"a\":1,\"b\":2}", "{\"b\":2,\"a\":1}").ToStr())
                PrintLine(JsonMerge("{\"a\":1}", "{\"b\":2}"))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "{\n  \"a\": 1,\n  \"b\": [\n    2,\n    3\n  ]\n}\ntrue\n1\n2\n{\"x\":1}\n12\ntrue\n{\n  \"a\": 1,\n  \"b\": 2\n}\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-003-N1",
            ApiIds = ["API-GLB-072", "API-GLB-073"],
            ScenarioKind = ScenarioKind.Environment,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                path <- "{{TEMP_DIR}}/api_global.json"
                JsonSerializeToFile({"k": 1, "s": "v"}, path)
                o <- JsonDeserializeFromFile(path)
                PrintLine(o["k"].ToStr() + "," + o["s"])
                """,
            ObservedFiles = ["api_global.json"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "1,v\n",
                files: new Dictionary<string, string>
                {
                    ["api_global.json"] = "{\n  \"k\": 1,\n  \"s\": \"v\"\n}"
                })
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-004-N1",
            ApiIds = ["API-GLB-080", "API-GLB-081", "API-GLB-082", "API-GLB-083",
                "API-GLB-084", "API-GLB-085", "API-GLB-086", "API-GLB-087", "API-GLB-088"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                src <- {1, 2, 3, 4, 5}
                w2 <- ToList(Where(src, (x) -> x % 2 == 0))
                s2 <- ToList(Select(src, (x) -> x * 10))
                sm2 <- ToList(SelectMany(src, (x) -> [x, x + 100]))
                t2 <- ToList(Take(src, 2))
                sk2 <- ToList(Skip(src, 3))
                any1 <- Any(src)
                any2 <- Any(src, (x) -> x > 4)
                any3 <- Any(src, (x) -> x > 9)
                fold <- Fold(src, (acc, x) -> acc + x)
                res <- {}
                ForEach(src, (x) -> res.Add(x * 2))
                ws <- w2.Join(",")
                ss <- s2.Join(",")
                sms <- sm2.Join(",")
                ts <- t2.Join(",")
                sks <- sk2.Join(",")
                rs <- res.Join(",")
                PrintLine($"{ws}|{ss}|{sms}|{ts}|{sks}|{any1},{any2},{any3}|{fold}|{rs}")
                """,
            ObservedGlobals = ["fold"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "2,4|10,20,30,40,50|1,101,2,102,3,103,4,104,5,105|1,2|4,5|true,true,false|15|2,4,6,8,10\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["fold"] = ObservedValue.Int(15)
                })
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-005-N1",
            ApiIds = ["API-GLB-006", "API-GLB-007"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                c1 <- ListWithCapacity(10)
                c1.Add(1)
                c2 <- ListWithCapacityHint(100, 4)
                c2.Add(7)
                PrintLine($"{c1.Count()},{c1[0]},{c2.Count()},{c2[0]}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,1,1,7\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-006-N1",
            ApiIds = ["API-GLB-009", "API-GLB-010", "API-GLB-011", "API-GLB-012",
                "API-GLB-013", "API-GLB-014", "API-GLB-015", "API-GLB-016",
                "API-GLB-021", "API-GLB-022", "API-GLB-023", "API-GLB-024",
                "API-GLB-025", "API-GLB-026", "API-GLB-027", "API-GLB-028",
                "API-GLB-044", "API-GLB-045", "API-GLB-046", "API-GLB-047", "API-GLB-048",
                "API-GLB-057", "API-GLB-058", "API-GLB-059", "API-GLB-060", "API-GLB-061"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                m <- MutexCreate()
                l1 <- MutexTryLock(m, 100)
                MutexUnlock(m)
                MutexDispose(m)
                s <- SemaphoreCreate(1, 2)
                a1 <- SemaphoreTryAcquire(s, 100)
                SemaphoreRelease(s)
                SemaphoreDispose(s)
                ai <- AtomicIntCreate(10)
                g1 <- AtomicIntGet(ai)
                AtomicIntSet(ai, 20)
                g2 <- AtomicIntIncrement(ai)
                g3 <- AtomicIntDecrement(ai)
                g4 <- AtomicIntAdd(ai, 5)
                g5 <- AtomicIntCompareAndSet(ai, 25, 30)
                g6 <- AtomicIntCompareAndSet(ai, 1, 99)
                g7 <- AtomicIntGet(ai)
                AtomicIntDispose(ai)
                ch <- ChannelCreate()
                sent <- ChannelTrySend(ch, 5, 100)
                r1 <- ChannelReceive(ch)
                sent2 <- ChannelTrySend(ch, 6, 100)
                r2 <- ChannelTryReceive(ch, 100)
                ChannelClose(ch)
                ChannelDispose(ch)
                bch <- ChannelCreateBounded(1)
                ChannelSend(bch, 9)
                r3 <- ChannelReceive(bch)
                ChannelDispose(bch)
                PrintLine($"{l1}|{a1}|{g1},{g2},{g3},{g4},{g5},{g6},{g7}|{sent},{r1},{sent2},{r2}|{r3}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "true|true|10,21,20,25,true,false,30|true,5,true,6|9\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-007-N1",
            ApiIds = ["API-GLB-017", "API-GLB-018", "API-GLB-019", "API-GLB-020",
                "API-GLB-032", "API-GLB-033", "API-GLB-034", "API-GLB-035",
                "API-GLB-036", "API-GLB-037", "API-GLB-038", "API-GLB-039",
                "API-GLB-040", "API-GLB-041", "API-GLB-042", "API-GLB-043",
                "API-GLB-049", "API-GLB-050", "API-GLB-051", "API-GLB-052",
                "API-GLB-053", "API-GLB-054", "API-GLB-055", "API-GLB-056"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                rw <- ReadWriteLockCreate()
                ra <- ReadLockTryAcquire(rw, 100)
                ReadLockRelease(rw)
                wa <- WriteLockTryAcquire(rw, 100)
                WriteLockRelease(rw)
                ReadWriteLockDispose(rw)
                latch <- CountDownLatchCreate(2)
                CountDownLatchCountDown(latch)
                c1 <- CountDownLatchGetCount(latch)
                tw <- CountDownLatchWaitTimeout(latch, 10)
                CountDownLatchCountDown(latch)
                CountDownLatchWait(latch)
                c2 <- CountDownLatchGetCount(latch)
                CountDownLatchDispose(latch)
                bar <- CyclicBarrierCreate(3)
                p <- CyclicBarrierGetParticipantCount(bar)
                wc <- CyclicBarrierGetWaitingCount(bar)
                tmo <- CyclicBarrierAwaitTimeout(bar, 10)
                CyclicBarrierDispose(bar)
                cts <- CreateCancellationTokenSource()
                CancelAfter(cts, 50)
                Cancel(cts)
                DisposeCancellationTokenSource(cts)
                PrintLine($"{ra},{wa}|{c1},{tw},{c2}|{p},{wc},{tmo}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "true,true|1,false,0|3,0,false\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-008-N1",
            ApiIds = ["API-GLB-065", "API-GLB-089", "API-GLB-090", "API-GLB-104"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                lv <- Lock(10)
                lv.Increment()
                lv.Add(5)
                before <- lv.Value
                lv.Set(20)
                after <- lv.Get()
                upd <- lv.Update((x) -> x * 2)
                Print("p")
                PrintLine("q")
                th <- Spawn((x) -> x * 2, 21)
                th.Start()
                r <- th.Join()
                PrintLine($"{before}|{after}|{upd}|{r}")
                """,
            ObservedGlobals = ["r"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "pq\n16|20|40|42\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r"] = ObservedValue.Int(42)
                })
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-009-N1",
            ApiIds = ["API-GLB-001", "API-GLB-002", "API-GLB-003", "API-GLB-004", "API-GLB-005"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func twice(x:int) -> int {
                    await Task.Delay(1)
                    return x * 2
                }
                async func noop(x:int) -> int {
                    await Task.Delay(1)
                    return x
                }
                async func flow() -> int {
                    seq <- ParallelMap({1, 2, 3}, twice, 2, 2, true)
                    lst <- await ToListAsync(seq)
                    buf <- Buffer({1, 2, 3}, 2)
                    blst <- await ToListAsync(buf)
                    token <- CreateCancellationTokenSource()
                    wseq <- WithCancellation({4, 5}, token)
                    wlst <- await ToListAsync(wseq)
                    DisposeCancellationTokenSource(token)
                    await ForEachAsync({7, 8}, noop)
                    return lst[0] * 100 + lst[1] * 10 + lst[2] + blst.Count() + wlst[1]
                }
                t <- flow()
                r <- await t
                PrintLine(r)
                """,
            ObservedGlobals = ["r"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "254\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r"] = ObservedValue.Int(254)
                })
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-010-N1",
            ApiIds = ["API-GLB-091", "API-GLB-092", "API-GLB-093", "API-GLB-095",
                "API-GLB-096", "API-GLB-097", "API-GLB-098", "API-GLB-099",
                "API-GLB-100", "API-GLB-101", "API-GLB-102", "API-GLB-103"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Foo {
                    public x:int <- 1
                    public func bar() -> int { return this.x + 1 }
                }
                f <- Foo()
                t1 <- TypeOf(f).ToStr()
                t2 <- TypeOf(42).ToStr()
                t3 <- GetType("Foo").ToStr()
                b1 <- IsInstanceOf(f, "Foo")
                b2 <- HasMember(f, "x")
                v1 <- GetField(f, "x")
                SetField(f, "x", 10)
                v2 <- GetField(f, "x")
                v3 <- InvokeMethod(f, "bar", {})
                f2 <- CreateInstance("Foo", {})
                ti <- GetTypeInfo("Foo")
                ci <- GetClassInfo(f)
                fi <- GetFunctionInfo("PrintLine")
                cnt <- GetAllTypes().Count() > 0
                n1 <- ti["name"]
                n2 <- ci["className"]
                n4 <- fi["type"]
                PrintLine($"{t1}|{t2}|{t3}|{b1},{b2}|{v1},{v2},{v3}|{f2.x}|{n1}|{n2}|{n4}|{cnt}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "Foo|Int|Foo|true,true|1,10,11|1|Foo|Foo|global_function|true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-011-N1",
            ApiIds = ["API-GLB-094"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Foo {
                    public x:int <- 1
                    public func bar() -> int { return this.x + 1 }
                }
                f <- Foo()
                mi <- GetMemberInfo(f, "bar")
                n <- mi["name"]
                t <- mi["type"]
                p <- mi["isPublic"]
                PrintLine($"{n}|{t}|{p}")
                """,
            KnownDefectLink = "changes/2026-12-08-测试体系重构方案/test.md",
            CommonExpectation = ModeExpectation.Success(stdout: "bar|method|true\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "RUNTIME_ERROR",
                    messageContains: ["对象不是类实例"],
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md")
            }
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-012-N1",
            ApiIds = ["API-GLB-066", "API-GLB-067"],
            ScenarioKind = ScenarioKind.Environment,
            EnvironmentDependencies = ["interactive_console"],
            StandardInput = "line1\nline2\n",
            SourceCode = """
                a <- ReadLine()
                b <- Input("P?")
                PrintLine($"[{a}][{b}]")
                """,
            KnownDefectLink = "changes/2026-12-08-测试体系重构方案/test.md",
            CommonExpectation = ModeExpectation.Success(stdout: "P?[line1][line2]\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.Success(
                    stdout: "[][]\n",
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md")
            }
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-013-N1",
            ApiIds = ["API-GLB-068"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                Print("a")
                PrintLine("b")
                Error("err-line")
                PrintLine("ok")
                """,
            KnownDefectLink = "changes/2026-12-08-测试体系重构方案/test.md",
            CommonExpectation = ModeExpectation.Success(
                stdout: "ab\nok\n",
                stderr: "err-line\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "CompilerException",
                    messageContains: ["IL代码验证失败"],
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md")
            }
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-014-N1",
            ApiIds = ["API-GLB-064", "API-GLB-069"],
            ScenarioKind = ScenarioKind.Environment,
            EnvironmentDependencies = ["env_var"],
            SourceCode = """
                r <- GetEnv("O8_CONFORMANCE_NOT_SET_98765")
                PrintLine($"{r == null}")
                Clear()
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-015-N1",
            ApiIds = ["API-GLB-029", "API-GLB-030", "API-GLB-031"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                Sleep(1)
                tid <- GetCurrentThreadId()
                pc <- GetProcessorCount()
                PrintLine($"{tid > 0}|{pc >= 1}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "true|true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-016-N1",
            ApiIds = ["API-GLB-105"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                o <- ToObj("{\"a\":1,\"s\":\"hi\"}")
                PrintLine("json=" + JsonSerialize(o))
                PrintLine("a=" + o["a"].ToStr())
                PrintLine("s=" + o["s"].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "json={\n  \"a\": 1,\n  \"s\": \"hi\"\n}\na=1\ns=hi\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-017-N1",
            ApiIds = ["API-GLB-114"],
            ScenarioKind = ScenarioKind.Error,
            KnownDefectLink = "changes/2026-12-08-测试体系重构方案/test.md",
            SourceCode = """
                PrintLine("ok=" + Assert(1, 1).ToStr())
                Assert(1, 2)
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ASSERTION_ERROR",
                exceptionTypeName: "AssertionError",
                messageContains: ["断言失败"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.Success(
                    stdout: "ok=true\nunreachable\n",
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md"),
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "ok=true\nunreachable\n",
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md")
            }
        }
    ];

    /// <summary>
    /// 环境门控用例不进入默认 Theory；缺失环境时列入 test.md 的未执行清单。
    /// </summary>
    public static IReadOnlyList<ConformanceCase> ExecutableCases { get; } =
        Cases.Where(c => c.EnvironmentDependencies.All(d => DefaultEnvironmentProbe.Instance.IsAvailable(d)))
            .ToList();

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(ExecutableCases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void GlobalFunctionContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// Compiler / Exec / ShowValues 属于调试转储或子解释器入口，输出非稳定契约；
    /// 记录为专项映射，不进入三模式行为 Theory。
    /// </summary>
    [Fact]
    public void GlobalSpecialApis_AreDeclaredAsSpecialized()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-GLB-008"] = "Compiler：返回宿主对象，IL 无返回值，属调试入口。",
            ["API-GLB-063"] = "Exec：解释器执行子源码并透传输出，VM 不执行，属实现相关入口。",
            ["API-GLB-115"] = "ShowValues：调试变量转储，输出为宿主表示。"
        };
        Assert.Equal(3, declared.Count);
    }

    [Fact]
    public void GlobalSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
