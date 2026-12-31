namespace Old8Lang.Tests.Conformance.Language.AsyncGenerators;

/// <summary>
/// T13 回归：await 无返回值异步函数产生 void，与语言 null 区分；
/// `??` 对 void 结果不触发右侧，显式 `return null` 仍按语言 null 处理。
/// </summary>
[Trait("Category", "Conformance")]
public class AsyncVoidAwaitTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-ERR-004-CN5", "SYN-ERR-004:await_void_vs_null", """
            counter <- 0

            async func fallThrough() {
                counter <- counter + 1
            }

            async func bareReturn() {
                return
            }

            async func annotatedVoid():void {
                return
            }

            async func explicitNull() {
                return null
            }

            async func relayVoid() {
                return await bareReturn()
            }

            a <- await fallThrough()
            b <- await bareReturn()
            c <- await annotatedVoid()
            d <- await explicitNull()
            e <- await relayVoid()

            ra <- a ?? "rhsA"
            rb <- b ?? "rhsB"
            rc <- c ?? "rhsC"
            rd <- d ?? "rhsD"
            re <- e ?? "rhsE"

            // 无返回值路径均为 void，右侧不参与求值
            Assert.Equal("", ra.ToStr())
            Assert.Equal("", rb.ToStr())
            Assert.Equal("", rc.ToStr())
            Assert.Equal("", re.ToStr())

            // 显式 return null 仍是语言 null，右侧生效
            Assert.Equal("rhsD", rd)

            // 只有 fallThrough 的同步段执行过一次
            Assert.Equal(1, counter)
            PrintLine("ok")
            """, "ok"),

        Contract.Ok("SYN-ERR-004-CN6", "SYN-ERR-004:await_void_vs_null", """
            async func noValue(tag) {
                PrintLine(tag)
            }

            func reveal(value):string {
                return value.ToStr()
            }

            v <- await noValue("V")
            // void 以空值形态作为参数传递，不变成语言 null
            Assert.Equal("", reveal(v))
            PrintLine("ok")
            """, """
            V
            ok
            """)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void AwaitVoid_DistinctFromNull_AcrossAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
