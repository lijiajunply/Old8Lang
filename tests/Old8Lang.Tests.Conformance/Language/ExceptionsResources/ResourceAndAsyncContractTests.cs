namespace Old8Lang.Tests.Conformance.Language.ExceptionsResources;

/// <summary>异常、资源释放、Result 传播、结构化并发与 <c>await using</c>。</summary>
[Trait("Category", "Conformance")]
public class ResourceAndAsyncContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Error("SYN-ERR-001-CE1", "SYN-ERR-001:negative", """
            try {
                PrintLine("a")
            } catch (e) {
                PrintLine("b")
            }
            """, code: "SYNTAX_ERROR", line: 3, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-ERR-002-CN1", "SYN-ERR-002:concurrency_resource_auto_dispose", """
            s <- MutexCreate()
            using m <- s {
                MutexLock(m)
                PrintLine("in")
            }
            try {
                MutexLock(s)
                PrintLine("usable")
            } catch e {
                PrintLine("disposed")
            }
            """, """
            in
            disposed
            """),

        Contract.Error("SYN-ERR-002-CE1", "SYN-ERR-002:negative", """
            PrintLine("start")
            using r <- MutexCreate()
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-ERR-003-CE1", "SYN-ERR-003:outside_function_negative", """
            PrintLine("start")
            defer { PrintLine("x") }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-ERR-005-CE1", "SYN-ERR-005:negative", """
            try {
                async for x in 5 { PrintLine(x) }
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "TYPE_ERROR"),

        Contract.Error("SYN-ERR-006-CE1", "SYN-ERR-006:negative", """
            PrintLine("start")
            select {
                case x <- 5 {
                    PrintLine("a")
                }
            }
            """, code: "SYNTAX_ERROR", line: 3, stage: ExecutionStage.Parse),

        Contract.Error("SYN-ERR-006-CE2", "SYN-ERR-006:negative", """
            PrintLine("start")
            select {
                default -> PrintLine("a")
                foo
            }
            """, code: "SYNTAX_ERROR", line: 4, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-ERR-007-CN1", "SYN-ERR-007:normal", """
            func read(n:int):Result<int, string> {
                if n < 0 { return Result<int, string>.Err("neg") }
                return Result<int, string>.Ok(n * 2)
            }
            func test(n:int):Result<int, string> {
                v <- read(n)?
                return Result<int, string>.Ok(v + 1)
            }
            PrintLine(test(3).GetOrNull())
            PrintLine(test(-1).IsFailure())
            """, """
            7
            true
            """),

        // 裁定 CMD-006：先 finally，后 defer。
        Contract.Ok("SYN-ERR-007-CN2", "SYN-ERR-007:cleanup", """
            func read():Result<int, string> { return Result<int, string>.Err("neg") }
            func test():Result<int, string> {
                defer { PrintLine("defer") }
                try {
                    v <- read()?
                    PrintLine("unreachable")
                    return Result<int, string>.Ok(v)
                } finally {
                    PrintLine("finally")
                }
            }
            PrintLine(test().IsFailure())
            """, """
            finally
            defer
            true
            """)
            .AwaitVm("CMD-006"),

        Contract.Ok("SYN-ERR-007-CN3", "SYN-ERR-007:cleanup", """
            func read():Result<int, string> { return Result<int, string>.Err("neg") }
            func test():Result<int, string> {
                try {
                    v <- read()?
                    PrintLine("unreachable")
                    return Result<int, string>.Ok(v)
                } finally {
                    PrintLine("finally")
                }
            }
            PrintLine(test().IsFailure())
            """, """
            finally
            true
            """),

        Contract.Error("SYN-ERR-007-CE1", "SYN-ERR-007:negative_syntax", """
            func read():Result<int, string> { return Result<int, string>.Ok(1) }
            func bad():Result<int, string> {
                PrintLine(read()?)
                return read()
            }
            """, code: "SYNTAX_ERROR", line: 3, stage: ExecutionStage.Parse),

        Contract.Error("SYN-ERR-007-CE2", "SYN-ERR-007:negative_syntax", """
            func read():Result<int, string> { return Result<int, string>.Ok(1) }
            v <- read()?
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-ERR-008-CN1", "SYN-ERR-008:normal", """
            async func work(n:int):int {
                await Task.Delay(5)
                PrintLine("done")
                return n
            }
            async func main():int {
                async scope {
                    a <- work(1)
                    b <- work(2)
                }
                PrintLine("after")
                return 1
            }
            PrintLine(await main())
            """, """
            done
            done
            after
            1
            """),

        Contract.Ok("SYN-ERR-008-CN2", "SYN-ERR-008:normal", """
            async func w():int {
                await Task.Delay(1)
                return 3
            }
            async func main():int {
                async scope {
                    a <- w()
                    return 7
                }
                return 0
            }
            PrintLine(await main())
            """, "7"),

        Contract.Ok("SYN-ERR-008-CN3", "SYN-ERR-008:cancellation", """
            gate <- TaskCompletionSource()
            started <- TaskCompletionSource()
            async func waiter():int {
                try {
                    started.TrySetResult(0)
                    await gate.Task
                    return 1
                } finally {
                    PrintLine("waiter-cleanup")
                }
            }
            async func failing():int {
                await started.Task
                throw ValueError("boom")
            }
            async func main():int {
                try {
                    async scope {
                        a <- waiter()
                        b <- failing()
                    }
                } catch e {
                    PrintLine("caught")
                }
                return 1
            }
            PrintLine(await main())
            """, """
            waiter-cleanup
            caught
            1
            """),

        Contract.Error("SYN-ERR-008-CE1", "SYN-ERR-008:negative_syntax", """
            PrintLine("start")
            func f() {
                async scope {
                    PrintLine("x")
                }
            }
            f()
            """, code: "SYNTAX_ERROR", line: 3, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-ERR-009-CN1", "SYN-ERR-009:normal", """
            async func close():int {
                PrintLine("closed")
                return 1
            }
            class R { func DisposeAsync():any { return close() } }
            async func main():int {
                await using r <- R() {
                    PrintLine("body")
                }
                PrintLine("after")
                return 1
            }
            PrintLine(await main())
            """, """
            body
            closed
            after
            1
            """),

        Contract.Ok("SYN-ERR-009-CN2", "SYN-ERR-009:cleanup", """
            async func close(n) {
                PrintLine("closed:" + n)
                return 1
            }
            class R {
                name <- ""
                func init(name) { this.name <- name }
                func DisposeAsync():any { return close(this.name) }
            }
            async func main():int {
                try {
                    await using a <- R("a") {
                        await using b <- R("b") {
                            throw ValueError("boom")
                        }
                    }
                } catch e:ValueError {
                    PrintLine(e.Message)
                }
                return 1
            }
            PrintLine(await main())
            """, """
            closed:b
            closed:a
            boom
            1
            """),

        Contract.Error("SYN-ERR-009-CE1", "SYN-ERR-009:negative_syntax", """
            class R { }
            async func main():int {
                await using R() {
                    PrintLine("x")
                return 1
            }
            """, code: "SYNTAX_ERROR", line: 6, stage: ExecutionStage.Parse),

        // `async { ... }` 块直接得到异步流；EBNF 尚未收录，见 changes/Todo.md。
        Contract.Ok("SYN-ERR-005-CN1", "SYN-ERR-005:await_and_yield_interleaved", """
            s <- async {
                yield 1
                await Task.Delay(1)
                yield 2
            }
            async for x in s {
                PrintLine(x)
            }
            """, """
            1
            2
            """)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ResourcesAndAsync_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
