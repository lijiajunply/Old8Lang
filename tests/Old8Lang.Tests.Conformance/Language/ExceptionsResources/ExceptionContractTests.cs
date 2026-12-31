namespace Old8Lang.Tests.Conformance.Language.ExceptionsResources;

/// <summary>成功分支、异常链、标准与业务异常，以及任务和取消的类形式。</summary>
[Trait("Category", "Conformance")]
public class ExceptionContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-ERR-001-CN1", "SYN-ERR-001:success_branch", """
            try {
                x <- 1
            } catch {
                PrintLine("no")
            } else {
                PrintLine("else")
            }
            try {
                throw ValueError("a")
            } catch {
                PrintLine("caught")
            } else {
                PrintLine("no")
            }
            """, """
            else
            caught
            """),

        Contract.Ok("SYN-ERR-001-CN2", "SYN-ERR-001:explicit_cause", """
            try {
                try {
                    throw ValueError("a")
                } catch e {
                    throw StateError("b") from e
                }
            } catch e {
                PrintLine(e.Message)
                PrintLine(e.Cause.Message)
            }
            """, """
            b
            a
            """),

        Contract.Ok("SYN-ERR-001-CN3", "SYN-ERR-001:argument_guard", """
            try {
                ArgumentError.ThrowIfNegative(-1, "n")
            } catch e:ArgumentError {
                PrintLine(e.ErrorCode)
            }
            """, "ARGUMENT_ERROR"),

        Contract.Ok("SYN-ERR-001-CN4", "SYN-ERR-001:business_error", """
            class MyErr : RuntimeError { }
            try {
                throw MyErr("m")
            } catch e:RuntimeError {
                PrintLine(e.Message)
            }
            """, "m"),

        Contract.Ok("SYN-ERR-001-CN5", "SYN-ERR-001:aggregate_error", """
            try {
                throw AggregateError("g", [ValueError("a"), ValueError("b")])
            } catch e:AggregateError {
                PrintLine(e.Count)
                PrintLine(e.Errors[1].Message)
            }
            """, """
            2
            b
            """),

        Contract.Ok("SYN-ERR-004-CN1", "SYN-ERR-004:completion_source", """
            t <- TaskCompletionSource()
            t.SetResult(5)
            PrintLine(await t.Task)
            PrintLine(t.TrySetResult(6))
            """, """
            5
            false
            """),

        Contract.Ok("SYN-ERR-004-CN2", "SYN-ERR-004:cancellation_source", """
            c <- CancellationTokenSource()
            PrintLine(c.Token.IsCancellationRequested)
            c.Cancel()
            PrintLine(c.Token.IsCancellationRequested)
            """, """
            false
            true
            """),

        (Contract.Ok("CMD-091-ALIAS", "SYN-MOD-001:alias_and_selective_import", """
            import "./counter.old8" as counter
            counter.bump()
            PrintLine(counter.bump())
            PrintLine(counter.count)
            """, """
            3
            3
            """) with
            {
                SupportFiles = new Dictionary<string, string>
                {
                    ["counter.old8"] = """
                        count <- 1
                        func bump() {
                            count <- count + 1
                            return count
                        }
                        """
                }
            }),

        Contract.Error("CMD-092-POSTFIX", "SYN-OP-004:non_numeric_negative", """
            x <- true
            PrintLine("start")
            y <- x++
            """, code: "INVALID_OPERATION_ERROR", line: 3),

        Contract.Error("CMD-092-STRING-STMT", "SYN-OP-004:non_numeric_negative", """
            x <- "s"
            x++
            """, code: "INVALID_OPERATION_ERROR", line: 2),

        Contract.Ok("CMD-093-NEGATE", "SYN-FN-002:higher_order_pass_return", """
            t <- (4, 5)
            PrintLine(t.Min((x) -> -x))
            """, "-5")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Exceptions_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
