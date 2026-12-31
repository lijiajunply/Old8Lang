namespace Old8Lang.Tests.Conformance.Language.AsyncGenerators;

/// <summary>
/// T09 回归：async 调用 eager 启动——同步段在调用返回前执行，
/// 首个未完成 await 才放行调用方；已完成任务的 await 不切换线程。
/// </summary>
[Trait("Category", "Conformance")]
public class AsyncEagerStartTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-ERR-004-CN3", "SYN-ERR-004:eager_start_without_await", """
            counter <- 0
            tcs <- TaskCompletionSource()

            async func waitThenBump():int {
                counter <- counter + 1
                await tcs.Task
                counter <- counter + 1
                return counter
            }

            t <- waitThenBump()
            // 同步段已执行完，调用方在首个未完成 await 处被放行
            Assert.Equal(1, counter)

            tcs.TrySetResult(0)
            r <- await t
            Assert.Equal(2, counter)
            Assert.Equal(2, r)
            PrintLine("ok")
            """, "ok"),

        Contract.Ok("SYN-ERR-004-CN4", "SYN-ERR-004:eager_start_without_await", """
            counter <- 0

            async func inner():int {
                counter <- counter + 1
                return 1
            }

            async func outer():int {
                await inner()
                counter <- counter + 1
                return counter
            }

            t <- outer()
            // 被 await 的任务已完成时继续同步执行，整个同步段都在调用返回前完成
            Assert.Equal(2, counter)

            r <- await t
            Assert.Equal(2, r)
            PrintLine("ok")
            """, "ok")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void AsyncEagerStart_AcrossAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
