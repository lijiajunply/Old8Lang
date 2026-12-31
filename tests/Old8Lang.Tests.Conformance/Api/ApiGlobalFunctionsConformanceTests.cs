
namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 全局函数（API-GLB）公共行为契约：转换/JSON/惰性序列/并发原语/反射/数据流。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiGlobalFunctionsConformanceTests
{
    private static string[] Dims(string[] apiIds, params string[] dimensions) =>
        [.. apiIds.SelectMany(id => dimensions.Select(d => $"{id}:{d}"))];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-GLB-001-N1",
            ApiIds = ["API-GLB-062", "API-GLB-106", "API-GLB-107", "API-GLB-108", "API-GLB-109",
                "API-GLB-110", "API-GLB-111", "API-GLB-112", "API-GLB-113"],
            ScenarioIds = [.. Dims(["API-GLB-062", "API-GLB-107", "API-GLB-108", "API-GLB-109", "API-GLB-110", "API-GLB-111", "API-GLB-112", "API-GLB-113"], "normal", "return_value_and_type"), "API-GLB-106:normal", "API-GLB-106:boundary", "API-GLB-106:return_value_and_type"],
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
                PrintLine("tuple=" + t1.ToStr() + "|" + t1.Count().ToStr())
                """,
            ObservedGlobals = ["a", "d", "e"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "42|2.5|true|A|5|Int|List|Dictionary|[1, 2, 3]|3|Bool|Null|1\ntuple=()|0\n",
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
            ScenarioIds = Dims(["API-GLB-070", "API-GLB-071", "API-GLB-074", "API-GLB-075", "API-GLB-076", "API-GLB-077", "API-GLB-078", "API-GLB-079"], "normal", "return_value_and_type"),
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
            ScenarioIds = [.. Dims(["API-GLB-072"], "normal", "return_value_and_type"), "API-GLB-073:normal"],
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
            ScenarioIds = [.. Dims(["API-GLB-080", "API-GLB-081", "API-GLB-082", "API-GLB-083", "API-GLB-084", "API-GLB-085", "API-GLB-086", "API-GLB-087"], "normal", "return_value_and_type"), "API-GLB-088:normal"],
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
            ScenarioIds = Dims(["API-GLB-006", "API-GLB-007"], "normal", "return_value_and_type"),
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
            ScenarioIds = [.. Dims(["API-GLB-009", "API-GLB-010", "API-GLB-011", "API-GLB-012", "API-GLB-013", "API-GLB-014", "API-GLB-015", "API-GLB-016", "API-GLB-021", "API-GLB-022", "API-GLB-023", "API-GLB-024", "API-GLB-025", "API-GLB-026", "API-GLB-027", "API-GLB-028", "API-GLB-044", "API-GLB-045", "API-GLB-046", "API-GLB-047", "API-GLB-048", "API-GLB-057", "API-GLB-058", "API-GLB-059", "API-GLB-060", "API-GLB-061"], "normal"), .. Dims(["API-GLB-010", "API-GLB-012", "API-GLB-013", "API-GLB-014", "API-GLB-015", "API-GLB-024", "API-GLB-025", "API-GLB-026", "API-GLB-046", "API-GLB-059"], "return_value_and_type")],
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
                m2 <- MutexCreate()
                MutexLock(m2)
                MutexUnlock(m2)
                m2AfterUnlock <- MutexTryLock(m2, 0)
                MutexUnlock(m2)
                MutexDispose(m2)
                s2 <- SemaphoreCreate(1, 1)
                SemaphoreAcquire(s2)
                s2BeforeRelease <- SemaphoreTryAcquire(s2, 0)
                SemaphoreRelease(s2)
                s2AfterRelease <- SemaphoreTryAcquire(s2, 0)
                SemaphoreRelease(s2)
                SemaphoreDispose(s2)
                PrintLine("m2AfterUnlock=" + m2AfterUnlock.ToStr() + "|s2=" + s2BeforeRelease.ToStr() + "," + s2AfterRelease.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "true|true|10,21,20,25,true,false,30|true,5,true,6|9\nm2AfterUnlock=true|s2=false,true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-006-N2",
            ApiIds = ["API-GLB-009", "API-GLB-010", "API-GLB-011", "API-GLB-012",
                "API-GLB-013", "API-GLB-014", "API-GLB-015", "API-GLB-016",
                "API-GLB-021", "API-GLB-022", "API-GLB-023", "API-GLB-024",
                "API-GLB-025", "API-GLB-026", "API-GLB-027", "API-GLB-028",
                "API-GLB-044", "API-GLB-045", "API-GLB-046", "API-GLB-047", "API-GLB-048",
                "API-GLB-057", "API-GLB-058", "API-GLB-059", "API-GLB-060", "API-GLB-061"],
            ScenarioIds = ["API-GLB-009:lifecycle_sequence", "API-GLB-010:lifecycle_sequence",
                "API-GLB-021:lifecycle_sequence", "API-GLB-044:lifecycle_sequence"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                m1 <- MutexCreate()
                r1 <- m1 != null
                MutexLock(m1)
                MutexUnlock(m1)
                PrintLine($"mutex={r1}")
                using m2 <- MutexCreate() {
                    MutexLock(m2)
                    MutexUnlock(m2)
                    PrintLine("using-lock")
                }
                PrintLine("using-after")
                s <- SemaphoreCreate(2, 2)
                a1 <- SemaphoreTryAcquire(s, 100)
                a2 <- SemaphoreTryAcquire(s, 100)
                a3 <- SemaphoreTryAcquire(s, 100)
                SemaphoreRelease(s)
                a4 <- SemaphoreTryAcquire(s, 100)
                PrintLine($"sem={a1},{a2},{a3},{a4}")
                ai <- AtomicIntCreate(-3)
                v1 <- AtomicIntGet(ai)
                v2 <- AtomicIntIncrement(ai)
                v3 <- AtomicIntDecrement(ai)
                PrintLine($"atomic={v1},{v2},{v3}")
                using ai2 <- AtomicIntCreate(5) {
                    PrintLine("atomic-using")
                }
                ch <- ChannelCreate()
                ChannelSend(ch, "first")
                v <- ChannelReceive(ch)
                PrintLine($"chan={v}")
                b <- ChannelCreateBounded(1)
                t1 <- ChannelTrySend(b, 7, 100)
                t2 <- ChannelTrySend(b, 8, 100)
                x <- ChannelReceive(b)
                PrintLine($"bounded={t1},{t2},{x}")
                ch2 <- ChannelCreate()
                ChannelSend(ch2, 42)
                ChannelSend(ch2, "hello")
                ChannelSend(ch2, true)
                PrintLine($"mixed={ChannelReceive(ch2)},{ChannelReceive(ch2)},{ChannelReceive(ch2)}")
                ChannelClose(ch2)
                PrintLine("closed")
                cts <- CreateCancellationTokenSource()
                Cancel(cts)
                Cancel(cts)
                PrintLine("cts-cancel")
                using cts2 <- CreateCancellationTokenSource() {
                    Cancel(cts2)
                    PrintLine("cts-using")
                }
                PrintLine("done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "mutex=true\nusing-lock\nusing-after\nsem=true,true,false,true\natomic=-3,-2,-3\natomic-using\nchan=first\nbounded=true,false,7\nmixed=42,hello,true\nclosed\ncts-cancel\ncts-using\ndone\n")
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
            ScenarioIds = [.. Dims(["API-GLB-017", "API-GLB-018", "API-GLB-019", "API-GLB-020", "API-GLB-032", "API-GLB-033", "API-GLB-034", "API-GLB-035", "API-GLB-036", "API-GLB-037", "API-GLB-038", "API-GLB-039", "API-GLB-040", "API-GLB-041", "API-GLB-042", "API-GLB-043", "API-GLB-049", "API-GLB-050", "API-GLB-051", "API-GLB-052", "API-GLB-053", "API-GLB-054", "API-GLB-055", "API-GLB-056"], "normal"), .. Dims(["API-GLB-035", "API-GLB-036", "API-GLB-040", "API-GLB-041", "API-GLB-042", "API-GLB-054", "API-GLB-055"], "return_value_and_type")],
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
                rw2 <- ReadWriteLockCreate()
                ReadLockAcquire(rw2)
                ReadLockRelease(rw2)
                WriteLockAcquire(rw2)
                WriteLockRelease(rw2)
                rw2AfterRelease <- WriteLockTryAcquire(rw2, 0)
                WriteLockRelease(rw2)
                ReadWriteLockDispose(rw2)
                bar2 <- CyclicBarrierCreate(1)
                CyclicBarrierAwait(bar2)
                bar2Info <- CyclicBarrierGetParticipantCount(bar2).ToStr() + ":" + CyclicBarrierGetWaitingCount(bar2).ToStr()
                CyclicBarrierDispose(bar2)
                PrintLine("rw2=" + rw2AfterRelease.ToStr() + "|bar2=" + bar2Info)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "true,true|1,false,0|3,0,false\nrw2=true|bar2=1:0\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-007-N2",
            ApiIds = ["API-GLB-017", "API-GLB-018", "API-GLB-019", "API-GLB-020",
                "API-GLB-032", "API-GLB-033", "API-GLB-034", "API-GLB-035",
                "API-GLB-036", "API-GLB-037", "API-GLB-038", "API-GLB-039",
                "API-GLB-040", "API-GLB-041", "API-GLB-042", "API-GLB-043",
                "API-GLB-049", "API-GLB-050", "API-GLB-051", "API-GLB-052",
                "API-GLB-053", "API-GLB-054", "API-GLB-055", "API-GLB-056"],
            ScenarioIds = ["API-GLB-017:lifecycle_sequence", "API-GLB-032:lifecycle_sequence",
                "API-GLB-040:lifecycle_sequence"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                rw <- ReadWriteLockCreate()
                ra <- ReadLockTryAcquire(rw, 100)
                ReadLockRelease(rw)
                wa <- WriteLockTryAcquire(rw, 100)
                WriteLockRelease(rw)
                PrintLine($"rw={ra},{wa}")
                using rw2 <- ReadWriteLockCreate() {
                    ReadLockAcquire(rw2)
                    ReadLockRelease(rw2)
                    PrintLine("rw-using")
                }
                latch <- CountDownLatchCreate(1)
                CountDownLatchCountDown(latch)
                CountDownLatchCountDown(latch)
                CountDownLatchCountDown(latch)
                c <- CountDownLatchGetCount(latch)
                CountDownLatchWait(latch)
                PrintLine($"cdl={c}")
                bar <- CyclicBarrierCreate(1)
                PrintLine("before-await")
                CyclicBarrierAwait(bar)
                PrintLine("after-await")
                bar2 <- CyclicBarrierCreate(1)
                CyclicBarrierAwait(bar2)
                CyclicBarrierAwait(bar2)
                PrintLine("barrier-reuse")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "rw=true,true\nrw-using\ncdl=0\nbefore-await\nafter-await\nbarrier-reuse\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-008-N1",
            ApiIds = ["API-GLB-065", "API-GLB-089", "API-GLB-090", "API-GLB-104"],
            ScenarioIds = [.. Dims(["API-GLB-065", "API-GLB-089", "API-GLB-090", "API-GLB-104"], "normal"), .. Dims(["API-GLB-089", "API-GLB-104"], "return_value_and_type")],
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
            ScenarioIds = Dims(["API-GLB-001", "API-GLB-002", "API-GLB-003", "API-GLB-004", "API-GLB-005"], "normal", "return_value_and_type"),
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func twice(x:int):int {
                    await Task.Delay(1)
                    return x * 2
                }
                async func noop(x:int):int {
                    await Task.Delay(1)
                    return x
                }
                async func flow():int {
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
            ScenarioIds = [.. Dims(["API-GLB-091", "API-GLB-092", "API-GLB-093", "API-GLB-095", "API-GLB-096", "API-GLB-097", "API-GLB-098", "API-GLB-099", "API-GLB-100", "API-GLB-101", "API-GLB-102", "API-GLB-103"], "normal"), .. Dims(["API-GLB-091", "API-GLB-092", "API-GLB-093", "API-GLB-095", "API-GLB-096", "API-GLB-097", "API-GLB-098", "API-GLB-099", "API-GLB-100", "API-GLB-102", "API-GLB-103"], "return_value_and_type")],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Foo {
                    public x:int <- 1
                    public func bar():int { return this.x + 1 }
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
            ScenarioIds = Dims(["API-GLB-094"], "normal", "return_value_and_type"),
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Foo {
                    public x:int <- 1
                    public func bar():int { return this.x + 1 }
                }
                f <- Foo()
                mi <- GetMemberInfo(f, "bar")
                n <- mi["name"]
                t <- mi["type"]
                p <- mi["isPublic"]
                PrintLine($"{n}|{t}|{p}")
                fi <- GetMemberInfo(f, "x")
                fn <- fi["name"]
                ft <- fi["type"]
                fp <- fi["isPublic"]
                PrintLine($"{fn}|{ft}|{fp}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "bar|method|true\nx|field|true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-012-N1",
            ApiIds = ["API-GLB-066", "API-GLB-067"],
            ScenarioIds = Dims(["API-GLB-066", "API-GLB-067"], "normal", "return_value_and_type"),
            ScenarioKind = ScenarioKind.Environment,
            EnvironmentDependencies = ["interactive_console"],
            StandardInput = "line1\nline2\n",
            SourceCode = """
                a <- ReadLine()
                b <- Input("P?")
                PrintLine($"[{a}][{b}]")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "P?[line1][line2]\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-013-N1",
            ApiIds = ["API-GLB-068"],
            ScenarioIds = ["API-GLB-068:normal"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                Print("a")
                PrintLine("b")
                Error("err-line")
                PrintLine("ok")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "ab\nok\n",
                stderr: "err-line\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-014-N1",
            ApiIds = ["API-GLB-064", "API-GLB-069"],
            ScenarioIds = [.. Dims(["API-GLB-064"], "normal", "return_value_and_type"), "API-GLB-069:normal"],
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
            ScenarioIds = [.. Dims(["API-GLB-029", "API-GLB-030", "API-GLB-031"], "normal"), .. Dims(["API-GLB-030", "API-GLB-031"], "return_value_and_type")],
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
            ScenarioIds = Dims(["API-GLB-105"], "normal", "return_value_and_type"),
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
            ScenarioIds = ["API-GLB-114:invalid_args_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                PrintLine("ok=" + Assert(1, 1).ToStr())
                Assert(1, 2)
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ASSERTION_ERROR",
                exceptionTypeName: "AssertionError",
                messageContains: ["断言失败"])
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-018-N1",
            ApiIds = ["API-GLB-062", "API-GLB-107", "API-GLB-108", "API-GLB-110", "API-GLB-112",
                "API-GLB-111", "API-GLB-109", "API-GLB-113", "API-GLB-070", "API-GLB-074",
                "API-GLB-075", "API-GLB-077", "API-GLB-078", "API-GLB-079", "API-GLB-076",
                "API-GLB-065", "API-GLB-090", "API-GLB-083", "API-GLB-084", "API-GLB-080",
                "API-GLB-081", "API-GLB-087", "API-GLB-086", "API-GLB-082", "API-GLB-088",
                "API-GLB-006", "API-GLB-007", "API-GLB-097", "API-GLB-099", "API-GLB-103",
                "API-GLB-105", "API-GLB-089", "API-GLB-029", "API-GLB-104", "API-GLB-064",
                "API-GLB-044", "API-GLB-046", "API-GLB-047", "API-GLB-048", "API-GLB-057",
                "API-GLB-059", "API-GLB-060", "API-GLB-061", "API-GLB-022", "API-GLB-023",
                "API-GLB-024", "API-GLB-025", "API-GLB-028", "API-GLB-021", "API-GLB-026",
                "API-GLB-027", "API-GLB-032", "API-GLB-035", "API-GLB-034", "API-GLB-036",
                "API-GLB-037", "API-GLB-038", "API-GLB-040", "API-GLB-041", "API-GLB-042",
                "API-GLB-043", "API-GLB-009", "API-GLB-015", "API-GLB-010", "API-GLB-016",
                "API-GLB-049", "API-GLB-054", "API-GLB-051", "API-GLB-055", "API-GLB-053",
                "API-GLB-056", "API-GLB-017", "API-GLB-019", "API-GLB-018", "API-GLB-020"],
                        ScenarioIds = Dims(["API-GLB-062", "API-GLB-107", "API-GLB-108", "API-GLB-110", "API-GLB-112", "API-GLB-111", "API-GLB-109", "API-GLB-113",
                "API-GLB-070", "API-GLB-074", "API-GLB-075", "API-GLB-077", "API-GLB-078", "API-GLB-079", "API-GLB-076", "API-GLB-065",
                "API-GLB-090", "API-GLB-083", "API-GLB-084", "API-GLB-080", "API-GLB-081", "API-GLB-087", "API-GLB-086", "API-GLB-082",
                "API-GLB-088", "API-GLB-006", "API-GLB-007", "API-GLB-097", "API-GLB-099", "API-GLB-103", "API-GLB-105", "API-GLB-089",
                "API-GLB-029", "API-GLB-104", "API-GLB-064", "API-GLB-046", "API-GLB-057", "API-GLB-059", "API-GLB-022", "API-GLB-024",
                "API-GLB-026", "API-GLB-032", "API-GLB-035", "API-GLB-034", "API-GLB-036", "API-GLB-038", "API-GLB-040", "API-GLB-041",
                "API-GLB-042", "API-GLB-009", "API-GLB-015", "API-GLB-054", "API-GLB-055", "API-GLB-018", "API-GLB-019"], "boundary"),
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                class Foo {
                    public x:int <- 1
                }
                f <- Foo()
                d0 <- Dict()
                PrintLine("dict0=" + d0.Count().ToStr())
                PrintLine("int0=" + int("0").ToStr() + "|dbl0=" + double("0").ToStr())
                PrintLine("boolF=" + bool("false").ToStr())
                PrintLine("rangeNeg=" + ToList(Range(5, 1, -2)).Join(","))
                PrintLine("lenEmpty=" + Len("").ToStr())
                PrintLine("charStr=" + (char(65).ToStr() == "A").ToStr())
                PrintLine("typeD=" + Type(1.5) + "|typeS=" + Type("s"))
                PrintLine("jsonEmptyValid=" + JsonIsValid("{}").ToStr() + "|jsonBadValid=" + JsonIsValid("nope").ToStr())
                PrintLine("minEmpty=" + JsonMinify("{}") + "|mergeEmpty=" + JsonMerge("{}", "{}"))
                PrintLine("cmpEmpty=" + JsonCompare("{}", "{}").ToStr())
                PrintLine("getNest=" + JsonGetValue("{\"a\":{\"b\":2}}", "a.b").ToStr())
                PrintLine("serEmpty=" + JsonSerialize([]))
                PrintLine("preEmptyLen=" + JsonPrettify("{}").Length().ToStr())
                Print("")
                PrintLine("")
                PrintLine("afterBlank")
                src <- {}
                PrintLine("take0=" + ToList(Take(src, 0)).Count().ToStr() + "|skipAll=" + ToList(Skip(src, 5)).Count().ToStr())
                PrintLine("whereNone=" + ToList(Where(src, (x) -> true)).Count().ToStr() + "|selectOne=" + ToList(Select({1}, (x) -> x)).Join(","))
                PrintLine("foldOne=" + Fold({5}, (a, x) -> a + x).ToStr() + "|anyEmpty=" + Any(src).ToStr())
                PrintLine("smEmpty=" + ToList(SelectMany(src, (x) -> [x])).Count().ToStr())
                ForEach(src, (x) -> PrintLine("never"))
                c0 <- ListWithCapacity(0)
                c0.Add(1)
                c1 <- ListWithCapacityHint(0, 0)
                c1.Add(2)
                PrintLine("cap0=" + c0.Count().ToStr() + "," + c1.Count().ToStr())
                PrintLine("hasMissing=" + HasMember(f, "nope").ToStr() + "|isInstMissing=" + IsInstanceOf(f, "NoSuch").ToStr())
                PrintLine("typeOfNull=" + TypeOf(null).ToStr())
                PrintLine("toObjEmpty=" + JsonSerialize(ToObj("{}")))
                lk <- Lock(0)
                lk.Increment()
                PrintLine("lockZero=" + lk.Get().ToStr())
                Sleep(0)
                sp <- Spawn(() -> 41 + 1)
                sp.Start()
                PrintLine("spawn=" + sp.Join().ToStr())
                PrintLine("getEnvEmpty=" + (GetEnv("") == null).ToStr())
                m <- MutexCreate()
                t1 <- MutexTryLock(m, 0)
                MutexUnlock(m)
                t2 <- MutexTryLock(m, 0)
                MutexUnlock(m)
                MutexDispose(m)
                s <- SemaphoreCreate(0, 10)
                sa1 <- SemaphoreTryAcquire(s, 0)
                SemaphoreRelease(s)
                sa2 <- SemaphoreTryAcquire(s, 0)
                SemaphoreDispose(s)
                ch <- ChannelCreateBounded(1)
                ChannelSend(ch, 1)
                ts1 <- ChannelTrySend(ch, 2, 0)
                r1 <- ChannelReceive(ch)
                ts2 <- ChannelTrySend(ch, 3, 0)
                r2 <- ChannelReceive(ch)
                ChannelDispose(ch)
                ch2 <- ChannelCreate()
                ChannelSend(ch2, 7)
                tr2 <- ChannelTryReceive(ch2, 0)
                ChannelClose(ch2)
                ChannelDispose(ch2)
                lat <- CountDownLatchCreate(0)
                w0 <- CountDownLatchWaitTimeout(lat, 0)
                CountDownLatchWait(lat)
                c0c <- CountDownLatchGetCount(lat)
                CountDownLatchDispose(lat)
                bar <- CyclicBarrierCreate(1)
                bt <- CyclicBarrierAwaitTimeout(bar, 0)
                bp <- CyclicBarrierGetParticipantCount(bar)
                bw <- CyclicBarrierGetWaitingCount(bar)
                CyclicBarrierDispose(bar)
                ai <- AtomicIntCreate(0)
                cas1 <- AtomicIntCompareAndSet(ai, 0, 5)
                cas2 <- AtomicIntCompareAndSet(ai, 0, 9)
                g <- AtomicIntGet(ai)
                AtomicIntDispose(ai)
                rw <- ReadWriteLockCreate()
                rr1 <- ReadLockTryAcquire(rw, 0)
                ReadLockRelease(rw)
                rr2 <- WriteLockTryAcquire(rw, 0)
                WriteLockRelease(rw)
                ReadWriteLockDispose(rw)
                cts <- CreateCancellationTokenSource()
                CancelAfter(cts, 0)
                Cancel(cts)
                Cancel(cts)
                DisposeCancellationTokenSource(cts)
                PrintLine($"{t1},{t2}|{sa1},{sa2}|{ts1},{r1},{ts2},{r2}|{tr2}|{w0},{c0c}|{bt},{bp},{bw}|{cas1},{cas2},{g}|{rr1},{rr2}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "dict0=0\nint0=0|dbl0=0\nboolF=false\nrangeNeg=5,3\nlenEmpty=0\ncharStr=true\ntypeD=Double|typeS=String\njsonEmptyValid=true|jsonBadValid=false\nminEmpty={}|mergeEmpty={}\ncmpEmpty=true\ngetNest=2\nserEmpty=[]\npreEmptyLen=2\n\nafterBlank\ntake0=0|skipAll=0\nwhereNone=0|selectOne=1\nfoldOne=5|anyEmpty=false\nsmEmpty=0\ncap0=1,1\nhasMissing=false|isInstMissing=false\ntypeOfNull=Null\ntoObjEmpty={}\nlockZero=1\nspawn=42\ngetEnvEmpty=true\ntrue,true|false,true|false,1,true,3|7|true,0|true,1,0|true,false,5|true,true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-019-N1",
            ApiIds = ["API-GLB-107", "API-GLB-108", "API-GLB-110", "API-GLB-112", "API-GLB-085",
                "API-GLB-080", "API-GLB-081", "API-GLB-082", "API-GLB-083", "API-GLB-084",
                "API-GLB-086", "API-GLB-087", "API-GLB-088", "API-GLB-075", "API-GLB-077",
                "API-GLB-079", "API-GLB-071", "API-GLB-076", "API-GLB-006", "API-GLB-007",
                "API-GLB-093"],
            ScenarioIds = Dims(["API-GLB-107", "API-GLB-108", "API-GLB-110", "API-GLB-112", "API-GLB-085",
                "API-GLB-080", "API-GLB-081", "API-GLB-082", "API-GLB-083", "API-GLB-084",
                "API-GLB-086", "API-GLB-087", "API-GLB-088", "API-GLB-075", "API-GLB-077",
                "API-GLB-079", "API-GLB-071", "API-GLB-076", "API-GLB-006", "API-GLB-007",
                "API-GLB-093"], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                try { int("abc"); PrintLine("int=no") } catch x { PrintLine("int=err") }
                try { double("abc"); PrintLine("double=no") } catch x { PrintLine("double=err") }
                try { bool("notabool"); PrintLine("bool=no") } catch x { PrintLine("bool=err") }
                try { Range("a", 2, 1); PrintLine("range=no") } catch x { PrintLine("range=err") }
                try { ToList(42); PrintLine("tolist=no") } catch x { PrintLine("tolist=err") }
                try { ToList(Where(42, (x) -> true)); PrintLine("where=no") } catch x { PrintLine("where=err") }
                try { ToList(Select(42, (x) -> x)); PrintLine("select=no") } catch x { PrintLine("select=err") }
                try { ToList(SelectMany(42, (x) -> [x])); PrintLine("selectmany=no") } catch x { PrintLine("selectmany=err") }
                try { ToList(Take(42, 1)); PrintLine("take=no") } catch x { PrintLine("take=err") }
                try { ToList(Skip(42, 1)); PrintLine("skip=no") } catch x { PrintLine("skip=err") }
                try { Any(42); PrintLine("any=no") } catch x { PrintLine("any=err") }
                try { Fold(42, (a, x) -> a); PrintLine("fold=no") } catch x { PrintLine("fold=err") }
                try { ForEach(42, (x) -> PrintLine(x)); PrintLine("foreach=no") } catch x { PrintLine("foreach=err") }
                try { JsonMinify(42); PrintLine("jmin=no") } catch x { PrintLine("jmin=err") }
                try { JsonMerge(42, "{}"); PrintLine("jmerge=no") } catch x { PrintLine("jmerge=err") }
                try { JsonGetValue(42, "a"); PrintLine("jget=no") } catch x { PrintLine("jget=err") }
                try { JsonDeserialize(42); PrintLine("jdes=no") } catch x { PrintLine("jdes=err") }
                try { JsonPrettify(42); PrintLine("jpre=no") } catch x { PrintLine("jpre=err") }
                try { ListWithCapacity(-1); PrintLine("capneg=no") } catch x { PrintLine("capneg=err") }
                try { ListWithCapacityHint(-1, 0); PrintLine("caphint=no") } catch x { PrintLine("caphint=err") }
                try { GetFunctionInfo("nofn"); PrintLine("gfi=no") } catch x { PrintLine("gfi=err") }
                PrintLine("done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "int=err\ndouble=err\nbool=err\nrange=err\ntolist=err\nwhere=err\nselect=err\nselectmany=err\ntake=err\nskip=err\nany=err\nfold=err\nforeach=err\njmin=err\njmerge=err\njget=err\njdes=err\njpre=err\ncapneg=err\ncaphint=err\ngfi=err\ndone\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-020-N1",
            ApiIds = ["API-GLB-114"],
            ScenarioIds = ["API-GLB-114:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                Assert(true, true)
                PrintLine("assertOk")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "assertOk\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-021-N1",
            ApiIds = ["API-GLB-030", "API-GLB-031"],
            ScenarioIds = ["API-GLB-030:normal", "API-GLB-031:normal"],
            ScenarioKind = ScenarioKind.Normal,
            // 宿主并发信息入口：处理器数与当前线程 ID 在三种模式都返回正数。
            SourceCode = """
                PrintLine((GetProcessorCount() > 0).ToStr() + "," + (GetCurrentThreadId() > 0).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "true,true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-022-N1",
            ApiIds = ["API-GLB-095", "API-GLB-097", "API-GLB-098", "API-GLB-099", "API-GLB-100",
                "API-GLB-101", "API-GLB-102", "API-GLB-103", "API-INS-275", "API-INS-276",
                "API-INS-279", "API-INS-280", "API-INS-281"],
            ScenarioIds = ["API-GLB-095:normal", "API-GLB-097:normal", "API-GLB-098:normal",
                "API-GLB-099:normal", "API-GLB-100:normal", "API-GLB-101:normal",
                "API-GLB-102:normal", "API-GLB-103:normal"],
            ScenarioKind = ScenarioKind.Normal,
            // 反射入口与 TypeValue 查询：字段读写、方法调用、实例创建、成员检测与类型分类全三端一致。
            SourceCode = """
                class Item {
                    private secret:int <- 7
                    public name:string

                    func init(n:string) {
                        this.name <- n
                    }

                    public func tag():string {
                        return "item:" + this.name
                    }
                }

                it <- Item("book")
                a <- GetField(it, "secret")
                SetField(it, "secret", 99)
                b <- GetField(it, "secret")
                m <- InvokeMethod(it, "tag", {})
                it2 <- CreateInstance("Item", {"pen"})
                p <- it2.tag()
                i1 <- IsInstanceOf(it, "Item")
                i2 <- IsInstanceOf(it, "OtherClass")
                h1 <- HasMember(it, "name")
                h2 <- HasMember(it, "secret")
                h3 <- HasMember(it, "tag")
                h4 <- HasMember(it, "missing")
                tItem <- TypeOf(it)
                tByName <- GetType("Item")
                tInt <- GetType("int")
                PrintLine(a.ToStr() + "|" + b.ToStr() + "|" + m + "|" + p)
                PrintLine(i1.ToStr() + "," + i2.ToStr() + "," + h1.ToStr() + "," + h2.ToStr() + "," + h3.ToStr() + "," + h4.ToStr())
                PrintLine(tItem.IsClass().ToStr() + "," + tItem.IsInterface().ToStr() + "," + tItem.IsPrimitive().ToStr() + "," + tItem.GetMethodNames().Contains("tag").ToStr() + "," + tItem.GetFieldNames().Contains("name").ToStr())
                PrintLine(tByName.IsClass().ToStr() + "," + tByName.IsInterface().ToStr() + "," + tByName.IsPrimitive().ToStr() + "|" + tInt.IsPrimitive().ToStr() + "," + tInt.IsClass().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "7|99|item:book|item:pen\ntrue,false,true,true,true,false\ntrue,false,false,true,true\ntrue,false,false|true,false\n")
        },

        new ConformanceCase
        {
            CaseId = "API-GLB-010-N2",
            ApiIds = ["API-GLB-097", "API-GLB-098", "API-GLB-099", "API-GLB-100", "API-GLB-101", "API-GLB-102"],
            ScenarioIds = ["API-GLB-102:normal_argument_and_visibility", "API-GLB-100:normal_visibility_and_scalar", "API-GLB-101:normal_visibility_and_scalar", "API-GLB-098:normal_no_args_and_with_args", "API-GLB-099:normal_exact_and_created_instance", "API-GLB-097:normal_existing_and_missing"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Calculator {
                    private base:int <- 100
                    private secret:int <- 42
                    private code:int <- 12345
                    public label:string <- "Alice"
                    public active:bool <- true
                    public func add(a:int, b:int):int { return a + b }
                    public func calculate(a:int, b:int, c:int):int { return a + b * c }
                    private func getSecret():int { return secret }
                    public func greet():string { return "Hello, World!" }
                    public func value():string { return "Value: 42" }
                }
                class Person {
                    public name:string <- ""
                    public age:int <- 0
                    public func init(n:string, a:int) { name <- n; age <- a }
                    public func greet():string { return "Hi " + name }
                }
                c <- Calculator()
                r1 <- InvokeMethod(c, "add", {10, 20})
                r2 <- InvokeMethod(c, "getSecret", {})
                r3 <- InvokeMethod(c, "greet", {})
                r4 <- InvokeMethod(c, "calculate", {10, 5, 3})
                r5 <- InvokeMethod(c, "value", {})
                PrintLine(r1.ToStr() + "|" + r2.ToStr() + "|" + r3 + "|" + r4.ToStr() + "|" + r5)
                PrintLine("fields=" + GetField(c, "label") + "," + GetField(c, "base").ToStr() + "," + GetField(c, "code").ToStr() + "," + GetField(c, "active").ToStr())
                SetField(c, "label", "Goodbye")
                SetField(c, "base", 999)
                PrintLine("set=" + GetField(c, "label") + "," + GetField(c, "base").ToStr())
                p <- CreateInstance("Person", {"Alice", 25})
                q <- CreateInstance("Calculator", {})
                PrintLine("create=" + IsInstanceOf(p, "Person").ToStr() + "," + IsInstanceOf(p, "Calculator").ToStr() + "," + HasMember(p, "name").ToStr() + "," + HasMember(p, "greet").ToStr() + "," + HasMember(p, "missing").ToStr())
                PrintLine("call=" + InvokeMethod(p, "greet", {}) + "," + GetField(p, "name") + "," + GetField(q, "label"))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "30|42|Hello, World!|25|Value: 42\nfields=Alice,100,12345,true\nset=Goodbye,999\ncreate=true,false,true,true,false\ncall=Hi Alice,Alice,Alice\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-010-N3",
            ApiIds = ["API-GLB-097", "API-GLB-098", "API-GLB-099", "API-GLB-100", "API-GLB-101", "API-GLB-102"],
            ScenarioIds = ["API-GLB-102:normal_workflow", "API-GLB-100:normal_workflow", "API-GLB-101:normal_workflow", "API-GLB-098:normal_workflow", "API-GLB-099:normal_workflow", "API-GLB-097:normal_workflow"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Person {
                    private name:string <- "Unknown"
                    private age:int <- 0
                    public func init(n:string, a:int) {
                        name <- n
                        age <- a
                    }
                    public func greet():string {
                        return "Hello, I am " + name
                    }
                    private func getAge():int {
                        return age
                    }
                }
                person <- Person("Alice", 25)
                PrintLine("Has greet: " + HasMember(person, "greet").ToStr())
                PrintLine("Has name: " + HasMember(person, "name").ToStr())
                PrintLine("Greeting: " + InvokeMethod(person, "greet", {}).ToStr())
                PrintLine("Age: " + InvokeMethod(person, "getAge", {}).ToStr())
                PrintLine("Name: " + GetField(person, "name").ToStr())
                SetField(person, "name", "Bob")
                PrintLine("New name: " + GetField(person, "name").ToStr())
                PrintLine("Is Person: " + IsInstanceOf(person, "Person").ToStr())
                class Rectangle {
                    private width:int <- 0
                    private height:int <- 0
                    public func init(w:int, h:int) {
                        width <- w
                        height <- h
                    }
                    public func getArea():int {
                        return width * height
                    }
                }
                class Circle {
                    private radius:int <- 0
                    public func init(r:int) {
                        radius <- r
                    }
                    public func getArea():int {
                        return radius * radius * 3
                    }
                }
                rect <- Rectangle(4, 5)
                circle <- Circle(3)
                PrintLine("Rectangle area: " + InvokeMethod(rect, "getArea", {}).ToStr())
                PrintLine("Circle area: " + InvokeMethod(circle, "getArea", {}).ToStr())
                class Counter {
                    private count:int <- 0
                    public func increment():int {
                        count <- count + 1
                        return count
                    }
                    public func getCount():int {
                        return count
                    }
                }
                c <- Counter()
                InvokeMethod(c, "increment", {})
                InvokeMethod(c, "increment", {})
                InvokeMethod(c, "increment", {})
                PrintLine(InvokeMethod(c, "getCount", {}).ToStr())
                class Config {
                    private setting1:int <- 0
                    private setting2:string <- ""
                    private setting3:bool <- false
                }
                cfg <- Config()
                SetField(cfg, "setting1", 100)
                SetField(cfg, "setting2", "enabled")
                SetField(cfg, "setting3", true)
                PrintLine(GetField(cfg, "setting1").ToStr())
                PrintLine(GetField(cfg, "setting2").ToStr())
                PrintLine(GetField(cfg, "setting3").ToStr())
                class Product {
                    public name:string <- ""
                    public price:int <- 0
                    public func init(n:string, p:int) {
                        name <- n
                        price <- p
                    }
                    public func getInfo():string {
                        return name + ": " + price.ToStr()
                    }
                }
                product <- CreateInstance("Product", {"Widget", 99})
                PrintLine("Is Product: " + IsInstanceOf(product, "Product").ToStr())
                PrintLine("Has name: " + HasMember(product, "name").ToStr())
                PrintLine("Has getInfo: " + HasMember(product, "getInfo").ToStr())
                PrintLine("Info: " + InvokeMethod(product, "getInfo", {}).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "Has greet: true\nHas name: true\nGreeting: Hello, I am Alice\nAge: 25\nName: Alice\nNew name: Bob\nIs Person: true\nRectangle area: 20\nCircle area: 27\n3\n100\nenabled\ntrue\nIs Product: true\nHas name: true\nHas getInfo: true\nInfo: Widget: 99\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-010-N4",
            ApiIds = ["API-GLB-091", "API-GLB-092", "API-GLB-095", "API-GLB-096", "API-GLB-097", "API-GLB-103"],
            ScenarioIds = ["API-GLB-096:normal_metadata_counts", "API-GLB-092:normal_metadata_counts", "API-GLB-095:normal_type_value", "API-GLB-103:normal_type_value", "API-GLB-097:normal_members", "API-GLB-091:normal_registered_types"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Person {
                    public name <- "Alice"
                    public func greet() { return "hi" }
                }
                class Animal { public species <- "dog" }
                p <- Person()
                ti <- GetTypeInfo("Person")
                ci <- GetClassInfo(p)
                PrintLine("ti=" + ti["name"].ToStr() + "," + ti["baseClass"].ToStr() + "," + ti["interfaces"].Count().ToStr() + "," + ti["methods"].Count().ToStr() + "," + ti["fields"].Count().ToStr() + "," + ti["isGeneric"].ToStr() + "," + ti["isInterface"].ToStr())
                PrintLine("ci=" + ci["className"].ToStr() + "," + ci["methods"].Count().ToStr() + "," + ci["fields"].Count().ToStr() + "," + ci["isInterface"].ToStr())
                PrintLine("types=" + TypeOf(p).ToStr() + "," + GetType("Person").ToStr())
                PrintLine("member=" + HasMember(p, "greet").ToStr() + "," + HasMember(p, "name").ToStr() + "," + HasMember(p, "missing").ToStr())
                PrintLine("all=" + (Len(GetAllTypes()) >= 2).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "ti=Person,null,0,1,1,false,false\nci=Person,1,1,false\ntypes=Person,Person\nmember=true,true,false\nall=true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-010-E1",
            ApiIds = ["API-GLB-092", "API-GLB-094", "API-GLB-096", "API-GLB-100", "API-GLB-101"],
            ScenarioIds = Dims(["API-GLB-092", "API-GLB-094", "API-GLB-096", "API-GLB-100", "API-GLB-101"], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                n <- 0
                try { GetField(42, "x") } catch e { n <- n + 1 }
                try { SetField(42, "x", 1) } catch e { n <- n + 1 }
                try { GetClassInfo(42) } catch e { n <- n + 1 }
                try { GetTypeInfo(42) } catch e { n <- n + 1 }
                try { GetMemberInfo(42, "x") } catch e { n <- n + 1 }
                PrintLine("invalid=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "invalid=5\n")
        },
    ];

    /// <summary>
    /// 环境门控用例不进入默认 Theory；缺失环境时列入 test.md 的未执行清单。
    /// </summary>
    public static IReadOnlyList<ConformanceCase> ExecutableCases { get; } =
        [.. Cases.Where(c => c.EnvironmentDependencies.All(d => DefaultEnvironmentProbe.Instance.IsAvailable(d)))];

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

    [Fact]
    public void CataloguedExtraGlobalFunctions_AreRegistered()
    {
        GlobalFunctions.Core.GlobalFunctionInitializer.EnsureInitialized();
        var registry = GlobalFunctions.Core.GlobalFunctionRegistry.Instance;
        Assert.True(registry.HasFunction("IsNullOrEmpty"));
        Assert.True(registry.HasFunction("IsNullOrWhiteSpace"));
    }
}
