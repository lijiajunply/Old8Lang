namespace Old8Lang.Tests.Conformance.Language.Concurrency;

/// <summary>受控挂起点，验证提前返回请求取消并等待兄弟清理；不依赖休眠。</summary>
[Trait("Category", "Conformance")]
[Trait("Category", "Performance")]
public class AsyncResultPropagationScopeContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-ERR-007-S2-SCOPE-CANCELLATION", "SYN-ERR-007:cleanup", """
            events <- ""
            async func sibling():int {
                try {
                    await TaskCompletionSource().Task
                    return 1
                } finally { events <- events + "c" }
            }
            async func read():Result<int, string> { return Result<int, string>.Err("bad") }
            async func propagate():Result<int, string> {
                async scope {
                    child <- sibling()
                    value <- (await read())?
                    return Result<int, string>.Ok(value)
                }
                return Result<int, string>.Ok(0)
            }
            async func manual():Result<int, string> {
                async scope {
                    child <- sibling()
                    result <- await read()
                    if result.IsFailure() { return Result<int, string>.Err("bad") }
                    value <- result.GetOrNull()
                    return Result<int, string>.Ok(value)
                }
                return Result<int, string>.Ok(0)
            }
            PrintLine((await propagate()).IsFailure())
            PrintLine(events)
            events <- ""
            PrintLine((await manual()).IsFailure())
            PrintLine(events)
            """, "true\nc\ntrue\nc").Staged(),
        Contract.Ok("SYN-ERR-007-S2-SCOPE-CHILD-FAULT", "SYN-ERR-007:cleanup", """
            async func sibling():int { throw ValueError("child") }
            async func propagate():Result<int, string> {
                async scope {
                    child <- sibling()
                    value <- Result<int, string>.Err("bad")?
                    return Result<int, string>.Ok(value)
                }
                return Result<int, string>.Ok(0)
            }
            async func manual():Result<int, string> {
                async scope {
                    child <- sibling()
                    result <- Result<int, string>.Err("bad")
                    if result.IsFailure() { return Result<int, string>.Err("bad") }
                    return Result<int, string>.Ok(result.GetOrNull())
                }
                return Result<int, string>.Ok(0)
            }
            async func observe(manualPath:bool):string {
                outcome <- "result"
                try {
                    if manualPath { await manual() } else { await propagate() }
                } catch e:AggregateError {
                    outcome <- "aggregate"
                    for inner in e.Errors { outcome <- outcome + ":" + inner.ErrorCode + ":" + inner.Message }
                } catch e { outcome <- e.ErrorCode + ":" + e.Message }
                return outcome
            }
            first <- await observe(false)
            second <- await observe(true)
            PrintLine(first == second)
            PrintLine(first.Contains("child"))
            PrintLine(first == "result")
            """, "true\ntrue\nfalse").Staged()
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void AsyncResultScope_PassesStages(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
