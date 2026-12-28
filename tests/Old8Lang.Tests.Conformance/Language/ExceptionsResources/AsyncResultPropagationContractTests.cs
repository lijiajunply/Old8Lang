namespace Old8Lang.Tests.Conformance.Language.ExceptionsResources;

[Trait("Category", "Conformance")]
public class AsyncResultPropagationContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-ERR-007-S2-OK-ERR", "SYN-ERR-007:normal", """
            calls <- 0
            async func read(fail:bool):Result<int, string> {
                calls <- calls + 1
                if fail { return Result<int, string>.Err("bad") }
                return Result<int, string>.Ok(2)
            }
            async func next(fail:bool):Result<int, string> {
                value <- (await read(fail))?
                return Result<int, string>.Ok(value + 1)
            }
            PrintLine((await next(false)).GetOrNull())
            PrintLine((await next(true)).IsFailure())
            PrintLine(calls)
            """, "3\ntrue\n2").Staged(),
        Contract.Ok("SYN-ERR-007-S2-SYNC-NULL", "SYN-ERR-007:normal", """
            async func next():Result<string?, string> {
                value <- Result<string?, string>.Ok(null)?
                return Result<string?, string>.Ok(value)
            }
            PrintLine((await next()).IsSuccess())
            PrintLine((await next()).GetOrNull() == null)
            """, "true\ntrue").Staged(),
        Contract.Ok("SYN-ERR-007-S2-CLEANUP-OLD-VALUE", "SYN-ERR-007:cleanup", """
            events <- ""
            async func read():Result<int, string> { return Result<int, string>.Err("bad") }
            async func propagate():Result<int, string> {
                value <- 7
                defer { events <- events + "d" }
                try {
                    value <- (await read())?
                    events <- events + "unreachable"
                } finally { events <- events + value.ToStr() }
                return Result<int, string>.Ok(value)
            }
            async func explicitReturn():Result<int, string> {
                value <- 7
                defer { events <- events + "d" }
                try {
                    result <- await read()
                    if result.IsFailure() { return Result<int, string>.Err("bad") }
                    value <- result.GetOrNull()
                } finally { events <- events + value.ToStr() }
                return Result<int, string>.Ok(value)
            }
            PrintLine((await propagate()).IsFailure())
            PrintLine(events)
            events <- ""
            PrintLine((await explicitReturn()).IsFailure())
            PrintLine(events)
            """, "true\n7d\ntrue\n7d").Staged(),
        Contract.Error("SYN-ERR-007-S2-TASK-NOT-AWAITED", "SYN-ERR-007:normal", """
            async func read():Result<int, string> { return Result<int, string>.Ok(1) }
            async func sample():Result<int, string> {
                value <- read()?
                return Result<int, string>.Ok(value)
            }
            await sample()
            """, code: "TYPE_ERROR", line: 3).Staged(),
        Contract.Error("SYN-ERR-007-S2-ERROR-TYPE", "SYN-ERR-007:normal", """
            async func sample():Result<int, string> {
                value <- Result<int, int>.Err(2)?
                return Result<int, string>.Ok(value)
            }
            await sample()
            """, code: "TYPE_ERROR", line: 2).Staged(),
        Contract.Error("SYN-ERR-007-S2-NONRESULT", "SYN-ERR-007:normal", """
            async func sample():Result<int, string> {
                value <- 1?
                return Result<int, string>.Ok(value)
            }
            await sample()
            """, code: "TYPE_ERROR", line: 2).Staged(),
        Contract.Ok("SYN-ERR-007-S2-DIFFERENT-SUCCESS-TYPE", "SYN-ERR-007:normal", """
            async func sample():Result<string, string> {
                value <- Result<int, string>.Ok(2)?
                return Result<string, string>.Ok(value.ToStr())
            }
            PrintLine((await sample()).GetOrNull())
            """, "2").Staged(),
        Contract.Error("SYN-ERR-007-S2-TASK-RETURN-DECLARATION", "SYN-ERR-007:normal", """
            async func sample():Task<Result<int, string>> {
                value <- Result<int, string>.Ok(2)?
                return Result<int, string>.Ok(value)
            }
            await sample()
            """, code: "TYPE_ERROR", line: 2)
            .StageIn(ExecutionMode.Il, ExecutionStage.Compile, "Docs/Old8Lang_Grammar.md#94-result-后缀传播")
            .StageIn(ExecutionMode.Vm, ExecutionStage.Compile, "Docs/Old8Lang_Grammar.md#94-result-后缀传播")
            .StageIn(ExecutionMode.VmRoundTrip, ExecutionStage.Compile, "Docs/Old8Lang_Grammar.md#94-result-后缀传播").Staged(),
        Contract.Error("SYN-ERR-007-S2-USER-RESULT-IDENTITY", "SYN-ERR-007:normal", """
            union Result<T, E> {
                Ok(value:T)
                Err(error:E)
            }
            async func sample():Result<int, string> {
                value <- Result<int, string>.Ok(2)?
                return Result<int, string>.Ok(value)
            }
            await sample()
            """, code: "TYPE_ERROR", line: 6)
            .StageIn(ExecutionMode.Il, ExecutionStage.Compile, "Docs/Old8Lang_Grammar.md#94-result-后缀传播")
            .StageIn(ExecutionMode.Vm, ExecutionStage.Compile, "Docs/Old8Lang_Grammar.md#94-result-后缀传播")
            .StageIn(ExecutionMode.VmRoundTrip, ExecutionStage.Compile, "Docs/Old8Lang_Grammar.md#94-result-后缀传播").Staged(),
        Contract.Error("SYN-ERR-007-S2-CAPTURED-TARGET-BLOCKER", "SYN-ERR-007:normal", """
            async func outer():Result<int, string> {
                value <- 7
                async func inner():Result<int, string> {
                    value <- Result<int, string>.Ok(2)?
                    return Result<int, string>.Ok(value)
                }
                return await inner()
            }
            await outer()
            """, code: "TYPE_ERROR", line: 4)
            .StageIn(ExecutionMode.Il, ExecutionStage.Compile, "Docs/Old8Lang_Grammar.md#94-result-后缀传播")
            .StageIn(ExecutionMode.Vm, ExecutionStage.Compile, "Docs/Old8Lang_Grammar.md#94-result-后缀传播")
            .StageIn(ExecutionMode.VmRoundTrip, ExecutionStage.Compile, "Docs/Old8Lang_Grammar.md#94-result-后缀传播").Staged(),
        Contract.Error("SYN-ERR-007-S2-PARENS", "SYN-ERR-007:negative_syntax", """
            async func sample():Result<int, string> {
                value <- await read()?
            }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse).Staged(),
        Contract.Error("SYN-ERR-007-S2-NO-DECLARATION", "SYN-ERR-007:negative_syntax", """
            async func sample() {
                value <- read()?
            }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse).Staged()
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void AsyncResultPropagation_PassesStages(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
