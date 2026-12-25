namespace Old8Lang.Tests.Conformance.Api;

/// <summary>并发原语的生命周期边界与任务的失败行为。预期取自 Docs/API_REFERENCE.md。</summary>
[Trait("Category", "Conformance")]
public class ApiConcurrencyContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-GLB-016-C1", "API-GLB-016:boundary", """
            h <- AtomicIntCreate(1)
            AtomicIntDispose(h)
            try {
                AtomicIntGet(h)
                PrintLine("usable")
            } catch e {
                PrintLine("disposed")
            }
            """, "disposed"),

        Contract.Ok("API-GLB-020-C1", "API-GLB-020:boundary", """
            h <- CreateCancellationTokenSource()
            DisposeCancellationTokenSource(h)
            try {
                Cancel(h)
                PrintLine("usable")
            } catch e {
                PrintLine("disposed")
            }
            """, "disposed"),

        Contract.Ok("API-GLB-028-C1", "API-GLB-028:boundary", """
            h <- ChannelCreate()
            ChannelDispose(h)
            try {
                ChannelSend(h, 1)
                PrintLine("usable")
            } catch e {
                PrintLine("disposed")
            }
            """, "disposed"),

        Contract.Ok("API-GLB-037-C1", "API-GLB-037:boundary", """
            h <- CountDownLatchCreate(1)
            CountDownLatchDispose(h)
            try {
                CountDownLatchGetCount(h)
                PrintLine("usable")
            } catch e {
                PrintLine("disposed")
            }
            """, "disposed"),

        Contract.Ok("API-GLB-043-C1", "API-GLB-043:boundary", """
            h <- CyclicBarrierCreate(2)
            CyclicBarrierDispose(h)
            try {
                CyclicBarrierGetParticipantCount(h)
                PrintLine("usable")
            } catch e {
                PrintLine("disposed")
            }
            """, "disposed"),

        Contract.Ok("API-GLB-048-C1", "API-GLB-048:boundary", """
            h <- MutexCreate()
            MutexDispose(h)
            try {
                MutexLock(h)
                PrintLine("usable")
            } catch e {
                PrintLine("disposed")
            }
            """, "disposed"),

        Contract.Ok("API-GLB-056-C1", "API-GLB-056:boundary", """
            h <- ReadWriteLockCreate()
            ReadWriteLockDispose(h)
            try {
                ReadLockAcquire(h)
                PrintLine("usable")
            } catch e {
                PrintLine("disposed")
            }
            """, "disposed"),

        Contract.Ok("API-GLB-061-C1", "API-GLB-061:boundary", """
            h <- SemaphoreCreate(1, 1)
            SemaphoreDispose(h)
            try {
                SemaphoreAcquire(h)
                PrintLine("usable")
            } catch e {
                PrintLine("disposed")
            }
            """, "disposed"),

        Contract.Ok("API-GLB-033-C1", "API-GLB-033:boundary", """
            h <- CountDownLatchCreate(1)
            CountDownLatchCountDown(h)
            PrintLine(CountDownLatchGetCount(h))
            CountDownLatchWait(h)
            PrintLine("open")
            """, """
            0
            open
            """),

        Contract.Ok("API-GLB-047-C1", "API-GLB-047:boundary", """
            h <- MutexCreate()
            MutexLock(h)
            MutexUnlock(h)
            PrintLine(MutexTryLock(h, 0))
            try {
                MutexUnlock(h)
                MutexUnlock(h)
                PrintLine("accepted")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            true
            rejected
            """),

        Contract.Ok("API-GLB-051-C1", "API-GLB-051:boundary", """
            h <- ReadWriteLockCreate()
            ReadLockAcquire(h)
            ReadLockRelease(h)
            PrintLine(WriteLockTryAcquire(h, 0))
            try {
                ReadLockRelease(h)
                ReadLockRelease(h)
                PrintLine("accepted")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            true
            rejected
            """),

        Contract.Ok("API-GLB-053-C1", "API-GLB-053:boundary", """
            h <- ReadWriteLockCreate()
            WriteLockAcquire(h)
            WriteLockRelease(h)
            PrintLine(ReadLockTryAcquire(h, 0))
            try {
                WriteLockRelease(h)
                WriteLockRelease(h)
                PrintLine("accepted")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            true
            rejected
            """),

        Contract.Ok("API-GLB-060-C1", "API-GLB-060:boundary", """
            h <- SemaphoreCreate(1, 1)
            SemaphoreAcquire(h)
            SemaphoreRelease(h)
            PrintLine(SemaphoreTryAcquire(h, 0))
            try {
                SemaphoreRelease(h)
                SemaphoreRelease(h)
                PrintLine("accepted")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            true
            rejected
            """),

        Contract.Ok("API-GLB-001-C1", "API-GLB-001:boundary", """
            async func f(x) { return x }
            PrintLine(await ToListAsync(ParallelMap([], f, 1, 1, true)))
            """, "[]"),

        Contract.Ok("API-GLB-002-C1", "API-GLB-002:boundary", """
            PrintLine(await ToListAsync(Buffer([1, 2], 1)))
            try {
                Buffer([1], 0)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            [1, 2]
            ARGUMENT_ERROR
            """),

        Contract.Ok("API-GLB-003-C1", "API-GLB-003:boundary", """
            t <- CreateCancellationTokenSource()
            Cancel(t)
            try {
                await ToListAsync(WithCancellation([1], t))
                PrintLine("accepted")
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "OPERATION_CANCELLED_ERROR")
            .KnownDefect("CMD-086", ExecutionMode.Interpreter)
            .KnownDefect("CMD-090", ExecutionMode.Il),

        Contract.Ok("API-GLB-004-C1", "API-GLB-004:boundary", """
            PrintLine(await ToListAsync([]))
            try {
                await ToListAsync(5)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            []
            TYPE_ERROR
            """)
            .Also("API-GLB-004:invalid_args_negative"),

        Contract.Ok("API-GLB-005-C1", "API-GLB-005:boundary", """
            n <- 0
            async func f(x) { n <- n + 1 }
            await ForEachAsync([], f)
            PrintLine(n)
            try {
                await ForEachAsync([1], 5)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            0
            TYPE_ERROR
            """)
            .Also("API-GLB-005:invalid_args_negative"),

        Contract.Ok("API-STC-001-C1", "API-STC-001:error_behavior", """
            try {
                await Task.Delay(-5)
            } catch e {
                PrintLine("rejected")
            }
            """, "rejected")
            .KnownDefect("CMD-086", ExecutionMode.Interpreter),

        Contract.Ok("API-STC-002-C1", "API-STC-002:error_behavior", """
            async func bad() {
                await Task.Delay(1)
                throw ValueError("bad")
            }
            async func good() { return 1 }
            try {
                await Task.WhenAll([good(), bad()])
            } catch e:ValueError {
                PrintLine(e.Message)
            }
            """, "bad"),

        Contract.Ok("API-STC-003-C1", "API-STC-003:error_behavior", """
            try {
                await Task.WhenAny([])
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "INVALID_OPERATION_ERROR"),

        Contract.Ok("API-STC-004-C1", "API-STC-004:error_behavior", """
            async func bad() {
                await Task.Delay(1)
                throw ValueError("bad")
            }
            async func good() { return 1 }
            try {
                Task.WaitAll([good(), bad()])
            } catch e {
                PrintLine("failed")
            }
            """, "failed"),

        Contract.Ok("API-STC-009-C1", "API-STC-009:error_behavior", """
            t <- Task.Run(() -> { throw ValueError("bad") })
            try {
                await t
            } catch e:ValueError {
                PrintLine(e.Message)
            }
            """, "bad"),

        Contract.Ok("API-STC-010-C1", "API-STC-010:error_behavior", """
            t <- Task.StartNew(() -> { throw ValueError("bad") })
            try {
                await t
            } catch e:ValueError {
                PrintLine(e.Message)
            }
            """, "bad"),

        Contract.Ok("API-STC-007-C1", "API-STC-007:error_behavior", """
            PrintLine(await Task.FromResult(null))
            """, "null"),

        Contract.Ok("API-STC-064-C1", "API-STC-064:return_value_and_type", """
            n <- 0
            async func work() {
                n <- n + 1
                if n < 3 { throw ValueError("again") }
                return n
            }
            func always(e) { return true }
            PrintLine(await Task.Retry(work, attempts: 5, delay: 0, shouldRetry: always))
            try {
                await Task.Retry(work, attempts: 0, delay: 0, shouldRetry: always)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            3
            ARGUMENT_ERROR
            """)
            .Also("API-STC-064:invalid_args_negative"),

        Contract.Ok("API-INS-427-C1", "API-INS-427:return_value_and_type", """
            PrintLine(await Task.FromResult(5).WithTimeout(1000))
            try {
                await Task.Delay(500).WithTimeout(5)
            } catch e {
                PrintLine(typeof(e).Name)
            }
            try {
                await Task.FromResult(5).WithTimeout("x")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            5
            TimeoutError
            rejected
            """)
            .Also("API-INS-427:invalid_args_negative")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Api_MatchesReference(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
