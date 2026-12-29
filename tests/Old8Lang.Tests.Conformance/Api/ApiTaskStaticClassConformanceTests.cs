
namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Task / Thread / TaskScheduler 静态类方法（API-STC-001..014）公共行为契约。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiTaskStaticClassConformanceTests
{
    private const string Anchor = "changes/2026-12-08-测试体系重构方案/test.md";

    /// <summary>
    /// WhenAny 对两个已完成任务返回任意一个都符合契约；其余行必须精确匹配。
    /// </summary>
    private static string? VerifyWhenAny(ModeExecutionResult execution)
    {
        const string head = "delay=\nall=[1, 2]\nany=";
        if (string.Equals(execution.Stdout, head + "a\n", StringComparison.Ordinal) ||
            string.Equals(execution.Stdout, head + "b\n", StringComparison.Ordinal))
        {
            return null;
        }

        return $"WhenAny 应返回两个已完成输入之一，实际 stdout: \"{execution.Stdout.Replace("\n", "\\n")}\"";
    }

    private static string[] Dims(string[] apiIds, string dimension) =>
        [.. apiIds.Select(id => $"{id}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-STC-TASK001-N1",
            ApiIds = ["API-STC-004", "API-STC-005", "API-STC-006", "API-STC-007", "API-STC-008"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                t <- Task.FromResult("hi")
                PrintLine("from=" + t.Result.ToStr())
                Task.WaitAll([Task.FromResult(1)])
                PrintLine("waitall=ok")
                PrintLine("waitany=" + Task.WaitAny([Task.FromResult(1), Task.FromResult(2)]).ToStr())
                PrintLine("completed=" + Task.Completed().ToStr())
                te <- Task.FromException("boom")
                PrintLine("fmtexc=" + te.Catch((x) -> "c:" + x).Await().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "from=hi\nwaitall=ok\nwaitany=0\ncompleted=Task(Completed: )\nfmtexc=c:boom\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK002-N1",
            ApiIds = ["API-STC-001", "API-STC-002", "API-STC-003"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("delay=" + Task.Delay(5).Await().ToStr())
                ta <- Task.WhenAll([Task.FromResult(1), Task.FromResult(2)])
                PrintLine("all=" + ta.Result.ToStr())
                tw <- Task.WhenAny([Task.FromResult("a"), Task.FromResult("b")])
                PrintLine("any=" + tw.Result.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(customVerifier: VerifyWhenAny)
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK003-N1",
            ApiIds = ["API-STC-009", "API-STC-010"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("run=" + Task.Run(() -> 3).Result.ToStr())
                PrintLine("startnew=" + Task.StartNew(() -> 4).Result.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "run=3\nstartnew=4\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK004-N1",
            ApiIds = ["API-STC-011"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("factory=" + Task.Factory.StartNew(() -> 5).Result.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "factory=5\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-THREAD001-N1",
            ApiIds = ["API-STC-012", "API-STC-013", "API-STC-014"],
            ScenarioIds = Dims(["API-STC-012", "API-STC-013", "API-STC-014"], "normal"),
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                Thread.Sleep(1)
                PrintLine("sleep-ok")
                sched <- TaskScheduler.Default
                PrintLine("sched=" + sched.ToStr())
                cur <- Thread.CurrentThread()
                PrintLine("current-ok")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "sleep-ok\nsched=TaskScheduler\ncurrent-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK005-N1",
            ApiIds = ["API-STC-001", "API-STC-007", "API-STC-008", "API-STC-009", "API-STC-010", "API-STC-011"],
            ScenarioIds = Dims(
                ["API-STC-001", "API-STC-007", "API-STC-008", "API-STC-009", "API-STC-010", "API-STC-011"],
                "named_args"),
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                n <- 0
                try { Task.Delay(milliseconds: 1); n <- n + 1 } catch x { }
                try { Task.FromResult(result: "a"); n <- n + 1 } catch x { }
                try { Task.FromException(message: "e"); n <- n + 1 } catch x { }
                try { Task.Run(action: () -> 1); n <- n + 1 } catch x { }
                try { Task.StartNew(action: () -> 1); n <- n + 1 } catch x { }
                try { Task.Factory.StartNew(action: () -> 1); n <- n + 1 } catch x { }
                PrintLine("n6=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "n6=6\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK006-N1",
            ApiIds = ["API-STC-002", "API-STC-003"],
            ScenarioIds = Dims(["API-STC-002", "API-STC-003"], "named_args"),
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                n <- 0
                try { Task.WhenAll(tasks: [Task.FromResult(1)]); n <- n + 1 } catch x { }
                try { Task.WhenAny(tasks: [Task.FromResult(1)]); n <- n + 1 } catch x { }
                PrintLine("n2=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "n2=2\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK007-N1",
            ApiIds = ["API-STC-004", "API-STC-005"],
            ScenarioIds = Dims(["API-STC-004", "API-STC-005"], "named_args"),
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                n <- 0
                try { Task.WaitAll(tasks: [Task.FromResult(1)]); n <- n + 1 } catch x { }
                try { Task.WaitAny(tasks: [Task.FromResult(1)]); n <- n + 1 } catch x { }
                PrintLine("n2=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "n2=2\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK008-N1",
            ApiIds = ["API-STC-001", "API-STC-007", "API-STC-008", "API-STC-009", "API-STC-010"],
            ScenarioIds = Dims(
                ["API-STC-001", "API-STC-007", "API-STC-008", "API-STC-009", "API-STC-010"],
                "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                n <- 0
                try { Task.Delay(1, 2) } catch x { n <- n + 1 }
                try { Task.FromResult(1, 2) } catch x { n <- n + 1 }
                try { Task.FromException("e", 2) } catch x { n <- n + 1 }
                try { Task.Run(() -> 1, 2) } catch x { n <- n + 1 }
                try { Task.StartNew(() -> 1, 2) } catch x { n <- n + 1 }
                PrintLine("inv=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "inv=5\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    messageContains: ["IL代码验证失败"],
                    differenceDocAnchor: Anchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK009-N1",
            ApiIds = ["API-STC-002", "API-STC-003"],
            ScenarioIds = Dims(["API-STC-002", "API-STC-003"], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                n <- 0
                try { Task.WhenAll([Task.FromResult(1)], 2) } catch x { n <- n + 1 }
                try { Task.WhenAny([Task.FromResult(1)], 2) } catch x { n <- n + 1 }
                PrintLine("inv=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "inv=2\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    messageContains: ["IL代码验证失败"],
                    differenceDocAnchor: Anchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK010-N1",
            ApiIds = ["API-STC-004", "API-STC-005"],
            ScenarioIds = Dims(["API-STC-004", "API-STC-005"], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                n <- 0
                try { Task.WaitAll([Task.FromResult(1)], 2) } catch x { n <- n + 1 }
                try { Task.WaitAny([Task.FromResult(1)], 2) } catch x { n <- n + 1 }
                PrintLine("inv=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "inv=2\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "ARGUMENT_ERROR",
                    messageContains: ["WaitAll 期望"],
                    differenceDocAnchor: Anchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK011-N1",
            ApiIds = ["API-STC-006"],
            ScenarioIds = ["API-STC-006:invalid_args_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                Task.Completed(1)
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ARGUMENT_ERROR",
                messageContains: ["Completed 期望 0 个参数"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "ARGUMENT_ERROR",
                    messageContains: ["Completed 期望 0 个参数"],
                    differenceDocAnchor: Anchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK012-N1",
            ApiIds = ["API-STC-008"],
            ScenarioIds = ["API-STC-008:error_behavior"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                Task.FromException("boom").Await()
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "RUNTIME_ERROR",
                messageContains: ["boom"])
        },
        new ConformanceCase
        {
            CaseId = "API-STC-THREAD002-N1",
            ApiIds = ["API-STC-012"],
            ScenarioIds = ["API-STC-012:named_args"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                try { Thread.Sleep(milliseconds: 1); PrintLine("sleep-named-ok") } catch x { PrintLine("named-err") }
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "sleep-named-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-THREAD003-N1",
            ApiIds = ["API-STC-012"],
            ScenarioIds = ["API-STC-012:invalid_args_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                Thread.Sleep(1, 2)
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ARGUMENT_ERROR",
                messageContains: ["Sleep 期望 1 个参数"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["方法 'Sleep' 不支持"],
                    differenceDocAnchor: Anchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-THREAD004-N1",
            ApiIds = ["API-STC-013"],
            ScenarioIds = ["API-STC-013:invalid_args_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                Thread.CurrentThread(1)
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ARGUMENT_ERROR",
                messageContains: ["CurrentThread 不需要参数"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["方法 'CurrentThread' 不支持"],
                    differenceDocAnchor: Anchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK013-N1",
            ApiIds = ["API-STC-002"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func work(n:int):int {
                    await Task.Delay(2)
                    return n
                }

                tasks <- {work(10), work(20), work(30)}
                results <- await Task.WhenAll(tasks)
                first <- results[0]
                last <- results[-1]
                total <- 0
                for item in results {
                    total <- total + item
                }
                PrintLine($"{first},{last},{total}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "10,30,60\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK014-N1",
            ApiIds = ["API-STC-002"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                async func successTask():int {
                    return 42
                }

                async func failingTask():int {
                    throw "Task error"
                }

                async func whenAllFault():string {
                    t1 <- successTask()
                    t2 <- failingTask()
                    try {
                        results <- await Task.WhenAll({t1, t2})
                        return "noerr"
                    } catch e {
                        return "caught"
                    }
                }

                async func mayFail(shouldFail:bool):int {
                    if shouldFail {
                        throw "Task error"
                    }
                    return 42
                }

                async func countErrors():int {
                    tasks <- {mayFail(true), mayFail(false), mayFail(true)}
                    errorCount <- 0
                    for task in tasks {
                        try {
                            result <- await task
                        } catch e {
                            errorCount <- errorCount + 1
                        }
                    }
                    return errorCount
                }

                r1 <- await whenAllFault()
                r2 <- await countErrors()
                PrintLine($"{r1},{r2}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "caught,2\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK015-N1",
            ApiIds = ["API-STC-001"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                attempts <- 0

                async func unreliableOperation():string {
                    attempts <- attempts + 1
                    if attempts < 3 {
                        throw "operation failed"
                    }
                    return "success"
                }

                async func retryOperation():string {
                    for i in [1~5] {
                        try {
                            return await unreliableOperation()
                        } catch {
                            if i == 5 {
                                throw "all attempts failed"
                            }
                            await Task.Delay(2)
                        }
                    }
                    return "unreachable"
                }

                progress <- 0

                async func operationWithProgress():string {
                    for i in [1~10] {
                        await Task.Delay(1)
                        progress <- i * 10
                    }
                    return "completed"
                }

                resourceAcquired <- false

                async func operationWithResource():string {
                    resourceAcquired <- true
                    try {
                        await Task.Delay(2)
                        return "resource used"
                    } finally {
                        resourceAcquired <- false
                    }
                }

                async func externalServiceCall(param:string):string {
                    await Task.Delay(2)
                    return "response for: " + param
                }

                r1 <- await retryOperation()
                r2 <- await operationWithProgress()
                p <- progress
                r3 <- await operationWithResource()
                acq <- resourceAcquired
                r4 <- await externalServiceCall("test")
                PrintLine($"{r1},{r2},{p},{r3},{acq},{r4}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "success,completed,100,resource used,false,response for: test\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK016-N1",
            ApiIds = ["API-STC-004", "API-STC-005", "API-STC-006"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                completed <- Task.Completed()
                PrintLine(completed.IsCompleted.ToStr())
                Task.WaitAll([Task.FromResult(1), Task.FromResult(2)])
                PrintLine("waitall-ok")
                idx <- Task.WaitAny([Task.FromResult(1), Task.FromResult(2)])
                PrintLine(idx.ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "true\nwaitall-ok\n0\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK017-N1",
            ApiIds = ["API-STC-003"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                tw <- Task.WhenAny([Task.Delay(1)])
                PrintLine("any=" + tw.Result.ToStr())
                PrintLine("await=" + tw.Await().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "any=\nawait=\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK018-N1",
            ApiIds = ["API-STC-011", "API-STC-014"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                f <- Task.Factory
                PrintLine("factory=" + f.ToStr())
                PrintLine("sched=" + TaskScheduler.Default.ToStr())
                PrintLine("value=" + f.StartNew(() -> 5).Result.ToStr())
                PrintLine("named=" + f.StartNew(action: () -> 6, scheduler: TaskScheduler.Default).Result.ToStr())
                PrintLine("direct=" + Task.Factory.StartNew(action: () -> 7, scheduler: TaskScheduler.Default).Result.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "factory=TaskFactory\nsched=TaskScheduler\nvalue=5\nnamed=6\ndirect=7\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK019-N1",
            ApiIds = ["API-STC-011"],
            ScenarioIds = ["API-STC-011:named_args"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                Task.Factory.StartNew(() -> 5, 42)
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["期望 TaskScheduler，但得到 Int"])
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK020-N1",
            ApiIds = ["API-STC-011"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                f <- Task.Factory
                f.Run(() -> 1)
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "METHOD_NOT_FOUND_ERROR",
                messageContains: ["未找到方法 'Run'"])
        },
        Contract.Undecided("CMD-107-TASKSCHEDULER", "API-STC-014:invalid_args_negative", """
            TaskScheduler.Default()
            PrintLine("accepted")
            """, "TaskScheduler.Default 是属性，文档没有约定按方法调用时的行为；三种模式分别报错、编译失败与接受，应如何处理？", "accepted")
            .ObservedIn(ExecutionMode.Interpreter, ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute, errorCode: "ATTRIBUTE_ERROR", expectedLine: 1))
            .ObservedIn(ExecutionMode.Il, ModeExpectation.ExpectError(
                stage: ExecutionStage.Compile, errorCode: "COMPILER_ERROR", expectedLine: 1)),
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void TaskStaticContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void TaskStaticSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
