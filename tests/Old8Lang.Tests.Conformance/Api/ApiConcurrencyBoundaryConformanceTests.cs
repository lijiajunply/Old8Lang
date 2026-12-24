namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 并发原语的边界契约：32 位整数两端、关闭后的通道、容量为 1 的通道、单方与多方栅栏。
/// 只断言确定的结果，不依赖线程调度的先后。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiConcurrencyBoundaryConformanceTests
{
    private const string Rejected = "rejected:INVALID_OPERATION_ERROR\n";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Boundary("API-GLB-ATOMIC001-N1", "API-GLB-011", """
            a <- AtomicIntCreate(0)
            for v in [2147483647, -2147483648, -1, 0] {
                AtomicIntSet(a, v)
                PrintLine(AtomicIntGet(a).ToStr())
            }
            """, "2147483647\n-2147483648\n-1\n0\n"),

        // 原子计数器沿用 Interlocked 语义，在 32 位整数两端回绕；返回值与存储值一致。
        Boundary("API-GLB-ATOMIC002-N1", "API-GLB-012", """
            a <- AtomicIntCreate(-1)
            PrintLine(AtomicIntIncrement(a).ToStr())
            AtomicIntSet(a, 2147483646)
            PrintLine(AtomicIntIncrement(a).ToStr())
            PrintLine(AtomicIntIncrement(a).ToStr())
            PrintLine(AtomicIntGet(a).ToStr())
            """, "0\n2147483647\n-2147483648\n-2147483648\n"),
        Boundary("API-GLB-ATOMIC003-N1", "API-GLB-013", """
            a <- AtomicIntCreate(1)
            PrintLine(AtomicIntDecrement(a).ToStr())
            AtomicIntSet(a, -2147483647)
            PrintLine(AtomicIntDecrement(a).ToStr())
            PrintLine(AtomicIntDecrement(a).ToStr())
            PrintLine(AtomicIntGet(a).ToStr())
            """, "0\n-2147483648\n2147483647\n2147483647\n"),
        Boundary("API-GLB-ATOMIC004-N1", "API-GLB-014", """
            a <- AtomicIntCreate(5)
            PrintLine(AtomicIntAdd(a, 0).ToStr())
            PrintLine(AtomicIntAdd(a, -10).ToStr())
            AtomicIntSet(a, 0)
            PrintLine(AtomicIntAdd(a, 2147483647).ToStr())
            PrintLine(AtomicIntAdd(a, 1).ToStr())
            AtomicIntSet(a, 0)
            PrintLine(AtomicIntAdd(a, -2147483648).ToStr())
            """, "5\n-5\n2147483647\n-2147483648\n-2147483648\n"),

        // 容量为 1 时发送方必须等接收方腾出位置；关闭后发送报错。
        Boundary("API-GLB-CHANNEL001-N1", "API-GLB-023", """
            c <- ChannelCreateBounded(1)
            func feed():int {
                for i in [1, 2, 3] { ChannelSend(c, i) }
                return 3
            }
            t <- spawn(feed)
            t.Start()
            PrintLine(ChannelReceive(c).ToStr() + ChannelReceive(c).ToStr() + ChannelReceive(c).ToStr())
            PrintLine(t.Join().ToStr())
            ChannelSend(c, null)
            PrintLine((ChannelReceive(c) == null).ToStr())
            ChannelClose(c)
            try { ChannelSend(c, 4) } catch e { PrintLine("rejected:" + e.ErrorCode) }
            """, "123\n3\ntrue\n" + Rejected),

        // 关闭不丢弃已缓冲的消息；取空后接收报错，而不是一直等待。
        Boundary("API-GLB-CHANNEL002-N1", "API-GLB-025", """
            c <- ChannelCreate()
            ChannelSend(c, 1)
            ChannelSend(c, 2)
            ChannelClose(c)
            PrintLine(ChannelReceive(c).ToStr() + ChannelReceive(c).ToStr())
            try { ChannelReceive(c) } catch e { PrintLine("rejected:" + e.ErrorCode) }
            """, "12\n" + Rejected),
        Boundary("API-GLB-CHANNEL003-N1", "API-GLB-027", """
            c <- ChannelCreate()
            ChannelClose(c)
            PrintLine("closed-empty")
            try { ChannelClose(c) } catch e { PrintLine("rejected:" + e.ErrorCode) }
            """, "closed-empty\n" + Rejected),

        // 单方栅栏立即通过；两方栅栏须都到达，并可连续使用两轮。
        Boundary("API-GLB-BARRIER001-N1", "API-GLB-039", """
            one <- CyclicBarrierCreate(1)
            CyclicBarrierAwait(one)
            CyclicBarrierAwait(one)
            PrintLine("single=" + CyclicBarrierGetWaitingCount(one).ToStr())
            two <- CyclicBarrierCreate(2)
            func partner():int {
                CyclicBarrierAwait(two)
                CyclicBarrierAwait(two)
                return 7
            }
            t <- spawn(partner)
            t.Start()
            CyclicBarrierAwait(two)
            CyclicBarrierAwait(two)
            PrintLine("pair=" + t.Join().ToStr() + "," + CyclicBarrierGetWaitingCount(two).ToStr())
            """, "single=0\npair=7,0\n")
    ];

    private static ConformanceCase Boundary(string caseId, string apiId, string source, string stdout) => new()
    {
        CaseId = caseId,
        ApiIds = [apiId],
        ScenarioIds = [$"{apiId}:boundary"],
        ScenarioKind = ScenarioKind.Boundary,
        IncludeVmRoundTrip = true,
        SourceCode = source,
        CommonExpectation = ModeExpectation.Success(stdout: stdout)
    };

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ConcurrencyBoundary_PassesAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ConcurrencyBoundarySuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
