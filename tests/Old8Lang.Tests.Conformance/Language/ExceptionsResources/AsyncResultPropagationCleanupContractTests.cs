namespace Old8Lang.Tests.Conformance.Language.ExceptionsResources;

/// <summary>传播与显式 return 使用相同的资源、故障和事件断言。</summary>
[Trait("Category", "Conformance")]
public class AsyncResultPropagationCleanupContractTests
{
    private const string Prefix = """
        events <- ""
        calls <- 0
        async func completed():int { return 0 }
        class Resource {
            public fail:bool <- false
            public func DisposeAsync():any {
                events <- events + "u"
                if this.fail { throw ValueError("dispose") }
                return completed()
            }
        }
        func resource(fail:bool):Resource {
            value <- Resource()
            value.fail <- fail
            return value
        }
        async func read(mode:int):Result<int, string> {
            calls <- calls + 1
            if mode == 2 { throw ValueError("body") }
            if mode == 3 {
                gate <- TaskCompletionSource()
                gate.SetCanceled()
                await gate.Task
            }
            if mode == 1 { return Result<int, string>.Err("bad") }
            return Result<int, string>.Ok(2)
        }
        """;

    private static string Source(int mode, bool releaseFails) => Prefix + "\n" + Function("propagate", true) +
        "\n" + Function("manual", false) + $$"""

        async func observe(manualPath:bool):int {
            try {
                if manualPath {
                    result <- await manual({{mode}}, {{releaseFails.ToString().ToLowerInvariant()}})
                    PrintLine(result.IsFailure())
                } else {
                    result <- await propagate({{mode}}, {{releaseFails.ToString().ToLowerInvariant()}})
                    PrintLine(result.IsFailure())
                }
            } catch e:AggregateError {
                if {{mode}} == 3 {
                    PrintLine("aggregate:" + e.Errors[0].ErrorCode + ":" + e.Errors[1].Message)
                } else {
                    PrintLine("aggregate:" + e.Errors[0].Message + ":" + e.Errors[1].Message)
                }
            } catch e:ValueError { PrintLine("value-error:" + e.Message) }
              catch e:OperationCancelledError { PrintLine("cancelled") }
            PrintLine(events)
            PrintLine(calls)
            return 0
        }
        await observe(false)
        events <- ""
        calls <- 0
        await observe(true)
        """;

    private static string Function(string name, bool propagate) => $$"""
        async func {{name}}(mode:int, fail:bool):Result<int, string> {
            value <- 7
            defer { events <- events + "d" }
            await using item <- resource(fail) {
                try {
                    {{(propagate ? "value <- (await read(mode))?" : "result <- await read(mode)\n                    if result.IsFailure() { return Result<int, string>.Err(\"bad\") }\n                    value <- result.GetOrNull()")}}
                    return Result<int, string>.Ok(value)
                } finally { events <- events + "f" + value.ToStr() }
            }
            return Result<int, string>.Ok(0)
        }
        """;

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-ERR-007-S2-USING-OK", "SYN-ERR-007:cleanup", Source(0, false),
            "false\nf2ud\n1\nfalse\nf2ud\n1").Staged(),
        Contract.Ok("SYN-ERR-007-S2-USING-ERR", "SYN-ERR-007:cleanup", Source(1, false),
            "true\nf7ud\n1\ntrue\nf7ud\n1").Staged(),
        Contract.Ok("SYN-ERR-007-S2-ERR-RELEASE-FAILURE", "SYN-ERR-007:cleanup", Source(1, true),
            "value-error:dispose\nf7ud\n1\nvalue-error:dispose\nf7ud\n1").Staged(),
        Contract.Ok("SYN-ERR-007-S2-BODY-RELEASE-FAILURE", "SYN-ERR-007:cleanup", Source(2, true),
            "aggregate:body:dispose\nf7ud\n1\naggregate:body:dispose\nf7ud\n1").Staged(),
        Contract.Ok("SYN-ERR-007-S2-BODY-FAULT", "SYN-ERR-007:cleanup", Source(2, false),
            "value-error:body\nf7ud\n1\nvalue-error:body\nf7ud\n1").Staged(),
        Contract.Ok("SYN-ERR-007-S2-CANCELLED", "SYN-ERR-007:cleanup", Source(3, false),
            "cancelled\nf7ud\n1\ncancelled\nf7ud\n1").Staged(),
        Contract.Ok("SYN-ERR-007-S2-CANCELLED-RELEASE-FAILURE", "SYN-ERR-007:cleanup", Source(3, true),
            "aggregate:OPERATION_CANCELLED_ERROR:dispose\nf7ud\n1\naggregate:OPERATION_CANCELLED_ERROR:dispose\nf7ud\n1").Staged()
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void AsyncResultCleanup_PassesStages(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
