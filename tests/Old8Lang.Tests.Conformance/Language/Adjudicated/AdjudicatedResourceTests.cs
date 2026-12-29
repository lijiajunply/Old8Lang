namespace Old8Lang.Tests.Conformance.Language.Adjudicated;

/// <summary>资源释放、线程、错误包装，以及尚待裁定的行为。</summary>
/// <remarks>裁定依据见 changes/2026-12-23-语言契约测试体系/design.md §6。预期一律写正确行为，违反的模式单独登记。</remarks>
[Trait("Category", "Conformance")]
public class AdjudicatedResourceTests
{
    private const string StageDifference = "Docs/MODE_SUPPORT.md#il-模式";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("CMD-004-DISPOSE", "SYN-ERR-002:dispose_on_normal_and_exception", """
            class R {
                func Dispose() { PrintLine("disposed") }
            }
            using r <- R() {
                PrintLine("body")
            }
            PrintLine("after")
            """, """
            body
            disposed
            after
            """)
            .KnownDefect("CMD-004", ExecutionMode.Interpreter),

        Contract.Ok("CMD-004-THROW", "SYN-ERR-002:dispose_on_normal_and_exception", """
            class R {
                func Dispose() { PrintLine("disposed") }
            }
            try {
                using r <- R() {
                    throw "boom"
                }
            } catch e {
                PrintLine("caught")
            }
            """, """
            disposed
            caught
            """)
            .KnownDefect("CMD-004", ExecutionMode.Interpreter),

        // 小写 dispose() 是对照组，四种执行都应通过。
        Contract.Ok("CMD-004-LOWER", "SYN-ERR-002:dispose_on_normal_and_exception", """
            class R {
                func dispose() { PrintLine("disposed") }
            }
            using r <- R() {
                PrintLine("body")
            }
            try {
                using r <- R() {
                    throw "boom"
                }
            } catch e {
                PrintLine("caught")
            }
            """, """
            body
            disposed
            disposed
            caught
            """),

        Contract.Ok("CMD-005-COMPLETE", "SYN-PAT-006:early_break_finally_using_cleanup", """
            func gen() {
                defer { PrintLine("deferred") }
                yield 1
                yield 2
            }
            for x in gen() { PrintLine(x) }
            PrintLine("end")
            """, """
            1
            2
            deferred
            end
            """)
            .KnownDefect("CMD-005", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-005", ExecutionMode.Vm),

        Contract.Ok("CMD-005-BREAK", "SYN-PAT-006:early_break_finally_using_cleanup", """
            func gen() {
                defer { PrintLine("deferred") }
                yield 1
                yield 2
            }
            for x in gen() {
                PrintLine(x)
                break
            }
            PrintLine("end")
            """, """
            1
            deferred
            end
            """)
            .KnownDefect("CMD-005", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-005", ExecutionMode.Vm),

        Contract.Ok("CMD-006-ORDER", "SYN-ERR-003:runs_on_return_and_throw", """
            func f() {
                defer { PrintLine("defer") }
                try {
                    PrintLine("body")
                    return 1
                } finally {
                    PrintLine("finally")
                }
            }
            PrintLine(f())
            """, """
            body
            finally
            defer
            1
            """),

        Contract.Error("CMD-018-SCOPE", "SYN-ERR-002:negative", """
            class R {
                func dispose() { }
            }
            using r <- R() {
                inner <- 5
                PrintLine(inner)
            }
            PrintLine(inner)
            """, code: "NAME_ERROR", line: 8)
            .StageIn(ExecutionMode.Il, ExecutionStage.Compile, StageDifference)
            .KnownDefect("CMD-018", ExecutionMode.Interpreter)
            .KnownDefect("CMD-055", ExecutionMode.Il)
            .KnownDefect("CMD-018", ExecutionMode.Vm),

        Contract.Error("CMD-055-SCOPE", "SYN-CTL-003:branch_scope_isolation", """
            if true {
                inner <- 5
                PrintLine(inner)
            }
            PrintLine(inner)
            """, code: "NAME_ERROR", line: 5)
            .StageIn(ExecutionMode.Il, ExecutionStage.Compile, StageDifference)
            .KnownDefect("CMD-055", ExecutionMode.Il),

        // 递归过深须能捕获；IL 目前终止进程，因此在独立进程中执行。
        Contract.Ok("CMD-023-RECURSION", "SYN-FN-001:recursion", """
            func f(n) {
                return f(n + 1) + 1
            }
            try {
                f(0)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "RECURSION_ERROR")
            .ThroughCli()
            .KnownDefect("CMD-023", ExecutionMode.Il),

        Contract.Error("CMD-024-INFO", "API-GLB-092:invalid_args_negative", """
            PrintLine("start")
            GetClassInfo(5)
            """, code: "INVALID_OPERATION_ERROR", line: 2)
            .KnownDefect("CMD-049", ExecutionMode.Interpreter),

        Contract.Error("CMD-024-FIELD", "API-GLB-100:invalid_args_negative", """
            PrintLine("start")
            GetField(5, "x")
            """, code: "INVALID_OPERATION_ERROR", line: 2)
            .KnownDefect("CMD-049", ExecutionMode.Interpreter),

        Contract.Ok("CMD-041-RETRY", "API-INS-214:normal", """
            n <- 0
            func work() {
                n <- n + 1
                if n < 3 { throw "no" }
                return n
            }
            t <- spawn(work).Retry(5)
            t.Start()
            PrintLine(t.Join())
            """, "3")
            .KnownDefect("CMD-041", ExecutionMode.Il),

        Contract.Ok("CMD-042-USING", "SYN-ERR-002:normal", """
            class R {
                func dispose() { return 1 }
            }
            func f() {
                using a <- R() { return 5 }
            }
            PrintLine("r " + f().ToStr())
            """, "r 5"),

        Contract.Ok("CMD-048-RESULT", "API-STC-042:error_behavior", """
            r <- TestRunner.RunTest("t", () -> { throw "x y" })
            PrintLine(r["errorMessage"].Contains("x"))
            """, "true")
            .KnownDefect("CMD-048", ExecutionMode.Vm),

        Contract.Undecided("CMD-056-CANCEL", "API-INS-212:boundary", """
            t <- spawn(() -> { PrintLine("ran") })
            t.Cancel()
            PrintLine("end")
            """, "启动前调用 Thread.Cancel()，之后 Start() 应照常执行、不执行还是报错？", "end"),

        Contract.Undecided("CMD-057-THROWS", "API-STC-035:error_behavior", """
            Assert.Throws(() -> { Assert.True(false) })
            PrintLine("passed")
            """, "Assert.Throws 的回调中断言失败，应视为抛出异常还是原样上报？", "passed")
            .ObservedIn(ExecutionMode.Vm, ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute, errorCode: "ASSERTION_ERROR", expectedLine: 1))
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Adjudicated(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
