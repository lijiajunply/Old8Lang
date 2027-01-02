namespace Old8Lang.Tests.Conformance.Api;

/// <summary>W3/W4 新增并发资源、原生 Set/Bytes 入口及实例方法的跨模式 API 契约。</summary>
[Trait("Category", "Conformance")]
public class ApiW3W4GeneratedContractTests
{
    private static string[] GlobalDims(string dimension) =>
        [.. Enumerable.Range(903, 8).Select(id => $"API-GLB-{id}:{dimension}")];

    private static string[] InstanceDims(string dimension) =>
    [
        .. Enumerable.Range(946, 33).Select(id => $"API-INS-{id}:{dimension}"),
        .. Enumerable.Range(979, 3).Select(id => $"API-INS-{id}:{dimension}"),
        .. Enumerable.Range(982, 4).Select(id => $"API-INS-{id}:{dimension}")
    ];

    private const string NormalSource = """
        m <- Mutex()
        m.Acquire()
        m.Release()
        PrintLine(m.TryLock(10))
        m.Unlock()

        s <- Semaphore(1, 2)
        s.Acquire()
        s.Release()
        PrintLine(s.TryAcquire(10))
        s.Release()

        a <- AtomicInt(5)
        a.SetValue(7)
        PrintLine(a.Get())
        PrintLine(a.CompareAndSet(7, 8))
        PrintLine(a.Get())

        rw <- ReadWriteLock()
        rw.AcquireRead()
        rw.ReleaseRead()
        rw.AcquireWrite()
        rw.ReleaseWrite()
        rw.ReadLock()
        rw.ReadUnlock()
        rw.WriteLock()
        rw.WriteUnlock()
        PrintLine(rw.TryAcquireRead(5))
        rw.ReleaseRead()
        PrintLine(rw.TryAcquireWrite(5))
        rw.ReleaseWrite()
        PrintLine(rw.TryReadLock(5))
        rw.ReleaseRead()
        PrintLine(rw.TryWriteLock(5))
        rw.ReleaseWrite()

        ch <- Channel(1)
        ch.Send(42)
        PrintLine(ch.Receive())
        PrintLine(ch.TrySend("x", 10))
        PrintLine(ch.TryReceive(10))
        ch.Close()
        PrintLine("closed")

        latch <- CountDownLatch(1)
        PrintLine(latch.GetCount())
        latch.CountDown()
        PrintLine(latch.GetCount())
        PrintLine(latch.WaitTimeout(10))

        barrier <- CyclicBarrier(1)
        PrintLine(barrier.GetParticipantCount())
        PrintLine(barrier.AwaitTimeout(10))
        PrintLine(barrier.GetWaitingCount())

        b <- Bytes([72, 105])
        PrintLine(Bytes().Length)
        PrintLine(b.Length)
        PrintLine(b.ToHex())
        PrintLine(b.ToUtf8())
        PrintLine(b.ToUtf8String())
        PrintLine(b.tobase64())
        PrintLine(b.tohex())
        PrintLine(b.toutf8())
        PrintLine(b.toutf8string())

        setA <- Set({1, 2})
        setB <- Set({2, 3})
        PrintLine(setA.issubsetof(Set({1, 2, 3})))
        PrintLine(setB.issupersetof(Set({3})))
        PrintLine(setA.symmetricexcept(setB).Count)
        """;

    private const string BoundarySource = """
        a <- AtomicInt(0)
        a.SetValue(-1)
        PrintLine(a.Get())
        a.SetValue(0)
        PrintLine(a.Add(0))
        PrintLine(a.CompareAndSet(0, 0))
        m <- Mutex()
        m.Acquire()
        PrintLine(m.TryLock(0))
        m.Unlock()
        PrintLine(m.TryLock(0))
        m.Unlock()
        s <- Semaphore(0, 1)
        PrintLine(s.TryAcquire(0))
        s.Release()
        PrintLine(s.TryAcquire(0))
        s.Release()
        rw <- ReadWriteLock()
        PrintLine(rw.TryAcquireRead(0))
        rw.ReleaseRead()
        PrintLine(rw.TryAcquireWrite(0))
        rw.ReleaseWrite()
        PrintLine(rw.TryReadLock(0))
        rw.ReleaseRead()
        PrintLine(rw.TryWriteLock(0))
        rw.ReleaseWrite()
        rw.ReadLock()
        rw.ReadUnlock()
        rw.AcquireRead()
        rw.ReleaseRead()
        rw.WriteLock()
        rw.WriteUnlock()
        rw.AcquireWrite()
        rw.ReleaseWrite()
        ch <- Channel(1)
        ch.Send(1)
        PrintLine(ch.TrySend(2, 0))
        PrintLine(ch.TryReceive(0))
        PrintLine(ch.TryReceive(0) == null)
        ch.Close()
        PrintLine(ch.TryReceive(0) == null)
        ch2 <- Channel()
        ch2.Send("u")
        PrintLine(ch2.Receive())
        latch0 <- CountDownLatch(0)
        PrintLine(latch0.GetCount())
        PrintLine(latch0.WaitTimeout(0))
        latch1 <- CountDownLatch(1)
        PrintLine(latch1.WaitTimeout(0))
        latch1.CountDown()
        PrintLine(latch1.GetCount())
        barrier1 <- CyclicBarrier(1)
        PrintLine(barrier1.GetParticipantCount())
        PrintLine(barrier1.AwaitTimeout(0))
        PrintLine(barrier1.GetWaitingCount())
        barrier2 <- CyclicBarrier(2)
        PrintLine(barrier2.GetParticipantCount())
        PrintLine(barrier2.GetWaitingCount())
        b0 <- Bytes()
        PrintLine("[" + b0.ToHex() + "]")
        PrintLine("[" + b0.ToUtf8() + "]")
        PrintLine("[" + b0.ToUtf8String() + "]")
        PrintLine("[" + b0.tobase64() + "]")
        PrintLine("[" + b0.tohex() + "]")
        PrintLine("[" + b0.toutf8() + "]")
        PrintLine("[" + b0.toutf8string() + "]")
        PrintLine(Bytes(0).Length)
        PrintLine(Bytes("").Length)
        PrintLine(Bytes().Concat(Bytes()).Length)
        empty <- Set()
        one <- Set({1})
        PrintLine(empty.issubsetof(empty))
        PrintLine(one.issubsetof(empty))
        PrintLine(empty.issubsetof(one))
        PrintLine(empty.issupersetof(empty))
        PrintLine(one.issupersetof(empty))
        PrintLine(empty.issupersetof(one))
        PrintLine(one.symmetricexcept(one).Count)
        PrintLine(empty.symmetricexcept(one).Count)
        PrintLine(Set({1}).symmetricexcept(Set({2})).Count)
        """;

    private const string InvalidSource = """
        func mustFail(call) {
            try { call() } catch e { PrintLine("caught") }
        }
        mustFail(() -> Mutex(1))
        mustFail(() -> ReadWriteLock(1))
        mustFail(() -> Semaphore("a", 1))
        mustFail(() -> AtomicInt("x"))
        mustFail(() -> Bytes(1, 2))
        mustFail(() -> Channel(0))
        mustFail(() -> CountDownLatch(-1))
        mustFail(() -> CyclicBarrier(0))
        m <- Mutex()
        mustFail(() -> m.Acquire(1))
        mustFail(() -> m.Unlock(1))
        mustFail(() -> m.TryLock("x"))
        mustFail(() -> m.Release(1))
        rw <- ReadWriteLock()
        mustFail(() -> rw.AcquireRead(1))
        mustFail(() -> rw.ReadLock(1))
        mustFail(() -> rw.AcquireWrite(1))
        mustFail(() -> rw.WriteLock(1))
        mustFail(() -> rw.ReleaseRead(1))
        mustFail(() -> rw.ReadUnlock(1))
        mustFail(() -> rw.ReleaseWrite(1))
        mustFail(() -> rw.WriteUnlock(1))
        mustFail(() -> rw.TryAcquireRead("x"))
        mustFail(() -> rw.TryAcquireWrite("x"))
        mustFail(() -> rw.TryReadLock("x"))
        mustFail(() -> rw.TryWriteLock("x"))
        a <- AtomicInt(1)
        mustFail(() -> a.CompareAndSet("x", 2))
        mustFail(() -> a.SetValue("x"))
        s <- Semaphore(1, 1)
        mustFail(() -> s.TryAcquire("x"))
        ch <- Channel(1)
        mustFail(() -> ch.Send())
        mustFail(() -> ch.Receive(1))
        mustFail(() -> ch.Close(1))
        mustFail(() -> ch.TrySend(1, "x"))
        mustFail(() -> ch.TryReceive("x"))
        l <- CountDownLatch(1)
        mustFail(() -> l.CountDown(1))
        mustFail(() -> l.GetCount(1))
        mustFail(() -> l.WaitTimeout("x"))
        b <- CyclicBarrier(1)
        mustFail(() -> b.AwaitTimeout("x"))
        mustFail(() -> b.GetParticipantCount(1))
        mustFail(() -> b.GetWaitingCount(1))
        sn <- Set({1})
        mustFail(() -> sn.issubsetof())
        mustFail(() -> sn.issupersetof(1))
        mustFail(() -> sn.symmetricexcept(1))
        bs <- Bytes([1])
        mustFail(() -> bs.ToHex(1))
        mustFail(() -> bs.ToUtf8(1))
        mustFail(() -> bs.ToUtf8String(1))
        mustFail(() -> bs.tobase64(1))
        mustFail(() -> bs.tohex(1))
        mustFail(() -> bs.toutf8(1))
        mustFail(() -> bs.toutf8string(1))
        """;

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-W3W4-N1", "API-GLB-903:normal", NormalSource, """
            true
            true
            7
            true
            8
            true
            true
            true
            true
            42
            true
            x
            closed
            1
            0
            true
            1
            true
            0
            0
            2
            4869
            Hi
            Hi
            SGk=
            4869
            Hi
            Hi
            true
            true
            2
            """)
            .Also([.. GlobalDims("normal").Skip(1), .. InstanceDims("normal")]),

        Contract.Ok("API-W3W4-B1", "API-GLB-903:boundary", BoundarySource, """
            -1
            0
            true
            false
            true
            false
            true
            true
            true
            true
            true
            false
            1
            true
            true
            u
            0
            true
            false
            0
            1
            true
            0
            2
            0
            []
            []
            []
            []
            []
            []
            []
            0
            0
            0
            true
            false
            true
            true
            true
            false
            0
            1
            2
            """)
            .Also([.. GlobalDims("boundary").Skip(1), .. InstanceDims("boundary")]),

        Contract.Ok("API-W3W4-E1", "API-GLB-903:invalid_args_negative", InvalidSource,
                string.Join('\n', Enumerable.Repeat("caught", 48)))
            .Also([.. GlobalDims("invalid_args_negative").Skip(1), .. InstanceDims("invalid_args_negative")])
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void GeneratedConcurrencyAndNativeApis_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
