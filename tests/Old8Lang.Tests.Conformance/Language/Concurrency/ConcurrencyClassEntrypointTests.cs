namespace Old8Lang.Tests.Conformance.Language.Concurrency;

/// <summary>W3：标准库现代别名与并发资源对象风格入口的三模式契约。</summary>
[Trait("Category", "Conformance")]
public class ConcurrencyClassEntrypointTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-ERR-010-N1", "SYN-ERR-010:normal", """
            m <- Mutex()
            m.Lock()
            m.Unlock()
            PrintLine(m.TryLock(10))
            m.Unlock()
            PrintLine(typeof(m).Name)

            s <- Semaphore(2, 2)
            s.Acquire()
            s.Release()
            PrintLine(s.TryAcquire(10))
            s.Release()

            a <- AtomicInt(5)
            PrintLine(a.Get())
            PrintLine(a.Value)
            a.Set(7)
            PrintLine(a.Increment())
            PrintLine(a.Decrement())
            PrintLine(a.Add(3))
            PrintLine(a.CompareAndSet(10, 20))
            PrintLine(a.Get())

            rw <- ReadWriteLock()
            rw.AcquireRead()
            rw.ReleaseRead()
            rw.AcquireWrite()
            rw.ReleaseWrite()
            PrintLine(rw.TryAcquireRead(5))
            rw.ReleaseRead()

            latch <- CountDownLatch(2)
            PrintLine(latch.GetCount())
            latch.CountDown()
            PrintLine(latch.GetCount())
            latch.CountDown()
            PrintLine(latch.WaitTimeout(10))

            barrier <- CyclicBarrier(1)
            PrintLine(barrier.GetParticipantCount())
            PrintLine(barrier.AwaitTimeout(50))
            PrintLine(barrier.GetWaitingCount())
            """,
            "true\nMutex\ntrue\n5\n5\n8\n7\n10\ntrue\n20\ntrue\n2\n1\ntrue\n1\ntrue\n0"),

        Contract.Ok("SYN-ERR-010-N2", "SYN-ERR-010:boundary", """
            ch <- Channel(2)
            ch.Send(41)
            PrintLine(ch.Receive())
            PrintLine(ch.TrySend("hi", 10))
            PrintLine(ch.TryReceive(10))
            PrintLine(ch.TryReceive(10) == null)

            unbounded <- Channel()
            select {
                case unbounded <- "x" -> PrintLine("sent")
                default -> PrintLine("default")
            }
            PrintLine(unbounded.Receive())

            ready <- Channel(1)
            ready.Send(99)
            select {
                case v from ready -> PrintLine(v)
                default -> PrintLine("empty")
            }

            legacy <- ChannelCreate()
            ChannelSend(legacy, 7)
            PrintLine(ChannelReceive(legacy))
            ChannelSend(ch, 8)
            PrintLine(ChannelReceive(ch))
            ChannelSend(ch, 9)
            PrintLine(ChannelReceive(ch.Id))
            """,
            "41\ntrue\nhi\ntrue\nsent\nx\n99\n7\n8\n9"),

        Contract.Ok("SYN-ERR-010-N3", "SYN-ERR-010:effect_and_side_effect", """
            using m <- Mutex() {
                m.Lock()
                PrintLine("locked")
                m.Unlock()
            }
            try { m.Lock() } catch e { PrintLine(e.GetType()) }

            using ch <- Channel() {
                ch.Send(1)
                PrintLine(ch.Receive())
            }
            try { ch.Send(2) } catch e { PrintLine(e.GetType()) }

            using a <- AtomicInt(3) {
                PrintLine(a.Increment())
            }
            try { a.Get() } catch e { PrintLine(e.GetType()) }

            m2 <- Mutex()
            MutexLock(m2)
            MutexUnlock(m2)
            MutexDispose(m2)
            PrintLine("legacy-ok")
            """,
            "locked\nInvalidOperationError\n1\nInvalidOperationError\n4\nInvalidOperationError\nlegacy-ok"),

        Contract.Ok("SYN-MOD-013-N1", "SYN-MOD-013:normal", """
            import File
            import Regex
            import Math
            path <- "o8-w3-alias.txt"
            if File.Exists(path) { File.Delete(path) }
            File.Write(path, "hello")
            File.Append(path, " world")
            PrintLine(File.Read(path))
            PrintLine(File.Exists(path))
            PrintLine(File.FileRead(path))
            PrintLine(File.FileExists(path))
            File.Delete(path)
            PrintLine(File.Exists(path))
            PrintLine(File.FileExists(path))
            PrintLine(Regex.IsMatch("abc123", "^[a-z]+[0-9]+$"))
            PrintLine(Regex.RegexIsMatch("abc123", "^[a-z]+[0-9]+$"))
            PrintLine(Regex.IsMatch("ABC", "^[a-z]+$", true))
            PrintLine(Regex.Match("abc123", "[0-9]+"))
            PrintLine(Regex.Matches("a1b2", "[0-9]").Length)
            PrintLine(Regex.Replace("a1b2", "[0-9]", "#"))
            PrintLine(Regex.RegexReplace("a1b2", "[0-9]", "#"))
            parts <- Regex.Split("a1b2c", "[0-9]")
            PrintLine(parts.Length)
            PrintLine(Regex.Match("abc", "z") == null)
            PrintLine(Math.PI == Math.GetPi())
            PrintLine(Math.E == Math.GetE())
            PrintLine(Math.PI > 3.14 and Math.PI < 3.15)
            """,
            "hello world\ntrue\nhello world\ntrue\nfalse\nfalse\ntrue\ntrue\ntrue\n123\n2\na#b#\na#b#\n3\ntrue\ntrue\ntrue\ntrue"),

        Contract.Error("SYN-ERR-010-E1", "SYN-ERR-010:negative_syntax", """
            m <- Mutex(
            """, code: "SYNTAX_ERROR", line: 1, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-MOD-013-N2", "SYN-MOD-013:boundary", """
            import File
            import Regex
            import Math
            p <- "o8-w3-alias-boundary.txt"
            if File.Exists(p) { File.Delete(p) }
            PrintLine(File.Exists(p))
            File.Write(p, "")
            PrintLine("[" + File.Read(p) + "]")
            File.Append(p, "x")
            PrintLine(File.Read(p))
            File.Delete(p)
            PrintLine(File.Exists(p))
            PrintLine(Regex.IsMatch("a", "^[a-z]$"))
            PrintLine(Regex.Matches("abc", "[0-9]").Length)
            PrintLine(Regex.Replace("abc", "[0-9]", "#"))
            PrintLine(Regex.Split("abc", "[0-9]").Length)
            PrintLine(Regex.IsMatch("aBc", "^abc$", true))
            PrintLine(Math.E == Math.GetE())
            PrintLine(Math.PI == Math.GetPi())
            """,
            "false\n[]\nx\nfalse\ntrue\n0\nabc\n1\ntrue\ntrue\ntrue"),

        Contract.Error("SYN-MOD-013-E1", "SYN-MOD-013:negative_syntax", """
            import File
            File.Read(
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ConcurrencyAndModernAliases_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
