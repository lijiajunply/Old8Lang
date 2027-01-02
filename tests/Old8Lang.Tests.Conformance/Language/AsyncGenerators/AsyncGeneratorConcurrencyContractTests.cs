namespace Old8Lang.Tests.Conformance.Language.AsyncGenerators;

/// <summary>W6 异步底座回归：并发生成器交错 await、每个生成器 finally 清理一次。</summary>
[Trait("Category", "Conformance")]
public class AsyncGeneratorConcurrencyContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-ERR-005-W6-CONCURRENCY", "SYN-ERR-005:concurrent_generation", """
            counter <- AtomicIntCreate(0)
            async func gen(base:int) {
                try {
                    for i <- 0, i < 3, i++ {
                        await Task.Delay(5)
                        yield base + i
                    }
                } finally {
                    AtomicIntIncrement(counter)
                }
            }
            async func worker(base:int):int {
                total <- 0
                async for v in gen(base) {
                    total <- total + v
                }
                return total
            }
            async func main() {
                t1 <- worker(10)
                t2 <- worker(20)
                t3 <- worker(30)
                a <- await t1
                b <- await t2
                c <- await t3
                PrintLine(a.ToStr() + ":" + b.ToStr() + ":" + c.ToStr() + ":" + AtomicIntGet(counter).ToStr())
            }
            await main()
            """, "33:63:93:3"),

        Contract.Ok("SYN-ERR-005-W6-EXPR-AWAIT", "SYN-ERR-005:concurrent_generation", """
            async func slow(n:int):int {
                await Task.Delay(5)
                return n * 2
            }
            func add3(a:int, b:int, c:int):int {
                return a + b + c
            }
            async func gen() {
                yield 10 + await slow(5)
                yield 1 + (await slow(2)) * 3
                yield add3(1, await slow(3), await slow(4))
                d <- await slow(1)
                yield d + await slow(2)
                yield await slow(1) + await slow(2)
            }
            async func main() {
                async for v in gen() {
                    PrintLine(v)
                }
            }
            await main()
            """, "20\n13\n15\n6\n6"),

        Contract.Ok("SYN-ERR-005-W6-MULTI", "SYN-ERR-005:concurrent_generation", """
            async func gen(base:int, count:int) {
                for i <- 0, i < count, i++ {
                    await Task.Delay(1)
                    yield base + i
                }
            }
            async func worker(base:int):int {
                total <- 0
                async for v in gen(base, 40) {
                    total <- total + v
                }
                return total
            }
            async func main() {
                t1 <- worker(0)
                t2 <- worker(100)
                t3 <- worker(200)
                a <- await t1
                b <- await t2
                c <- await t3
                PrintLine(a.ToStr() + ":" + b.ToStr() + ":" + c.ToStr())
            }
            await main()
            """, "780:4780:8780"),

        Contract.Ok("SYN-ERR-005-W6-BODY-OUTPUT", "SYN-ERR-005:normal", """
            async func gen() {
                yield 1
                PrintLine("done-body")
            }
            async func main() {
                async for v in gen() {
                    PrintLine(v.ToStr())
                }
            }
            await main()
            """, "1\ndone-body")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ConcurrentAsyncGenerators_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
