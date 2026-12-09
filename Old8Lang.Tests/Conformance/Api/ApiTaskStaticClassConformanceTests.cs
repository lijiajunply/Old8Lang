using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Task / Thread / TaskScheduler 静态类方法（API-STC-001..014）公共行为契约。
/// </summary>
[Collection("Sequential")]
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
            KnownDefectLink = Anchor,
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
            KnownDefectLink = Anchor,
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
            KnownDefectLink = Anchor,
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
            KnownDefectLink = Anchor,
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
            ScenarioKind = ScenarioKind.Difference,
            SourceCode = """
                n <- 0
                try { Task.Delay(milliseconds: 1); n <- n + 1 } catch (x) { }
                try { Task.FromResult(result: "a"); n <- n + 1 } catch (x) { }
                try { Task.FromException(message: "e"); n <- n + 1 } catch (x) { }
                try { Task.Run(action: () -> 1); n <- n + 1 } catch (x) { }
                try { Task.StartNew(action: () -> 1); n <- n + 1 } catch (x) { }
                try { Task.Factory.StartNew(action: () -> 1); n <- n + 1 } catch (x) { }
                PrintLine("n6=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "n6=0\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.Success(
                    stdout: "n6=6\n",
                    differenceDocAnchor: Anchor),
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "n6=6\n",
                    differenceDocAnchor: Anchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK006-N1",
            ApiIds = ["API-STC-002", "API-STC-003"],
            ScenarioIds = Dims(["API-STC-002", "API-STC-003"], "named_args"),
            ScenarioKind = ScenarioKind.Difference,
            SourceCode = """
                n <- 0
                try { Task.WhenAll(tasks: [Task.FromResult(1)]); n <- n + 1 } catch (x) { }
                try { Task.WhenAny(tasks: [Task.FromResult(1)]); n <- n + 1 } catch (x) { }
                PrintLine("n2=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "n2=0\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "n2=2\n",
                    differenceDocAnchor: Anchor),
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    messageContains: ["IL代码验证失败"],
                    differenceDocAnchor: Anchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TASK007-N1",
            ApiIds = ["API-STC-004", "API-STC-005"],
            ScenarioIds = Dims(["API-STC-004", "API-STC-005"], "named_args"),
            ScenarioKind = ScenarioKind.Difference,
            SourceCode = """
                n <- 0
                try { Task.WaitAll(tasks: [Task.FromResult(1)]); n <- n + 1 } catch (x) { }
                try { Task.WaitAny(tasks: [Task.FromResult(1)]); n <- n + 1 } catch (x) { }
                PrintLine("n2=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "n2=0\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "n2=2\n",
                    differenceDocAnchor: Anchor),
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "ARGUMENT_ERROR",
                    messageContains: ["WaitAll 期望"],
                    differenceDocAnchor: Anchor)
            }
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
                try { Task.Delay(1, 2) } catch (x) { n <- n + 1 }
                try { Task.FromResult(1, 2) } catch (x) { n <- n + 1 }
                try { Task.FromException("e", 2) } catch (x) { n <- n + 1 }
                try { Task.Run(() -> 1, 2) } catch (x) { n <- n + 1 }
                try { Task.StartNew(() -> 1, 2) } catch (x) { n <- n + 1 }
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
                try { Task.WhenAll([Task.FromResult(1)], 2) } catch (x) { n <- n + 1 }
                try { Task.WhenAny([Task.FromResult(1)], 2) } catch (x) { n <- n + 1 }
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
                try { Task.WaitAll([Task.FromResult(1)], 2) } catch (x) { n <- n + 1 }
                try { Task.WaitAny([Task.FromResult(1)], 2) } catch (x) { n <- n + 1 }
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
            ScenarioKind = ScenarioKind.Difference,
            SourceCode = """
                try { Thread.Sleep(milliseconds: 1); PrintLine("sleep-named-ok") } catch (x) { PrintLine("named-err") }
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "named-err\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "sleep-named-ok\n",
                    differenceDocAnchor: Anchor),
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["方法 'Sleep' 不支持"],
                    differenceDocAnchor: Anchor)
            }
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
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void TaskStaticContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// 以下条目是已登记的产品缺陷分类；用例保持正确契约并由 KnownDefectLink 标记失败状态。
    /// 本 Fact 只固定分类文本，不构成任何覆盖或通过证据。
    /// </summary>
    [Fact]
    public void TaskStaticKnownDefects_AreCategorized()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-STC-001"] = "Task.Delay(...).Await() 的 IL 返回 null（解释器/VM 为字符串空值）。",
            ["API-STC-002"] = "Task.WhenAll(...).Result 在 VM 下取值为竞态：数组或 null 取决于任务完成时序（2026-12-08 全量并行档实测到 null）。",
            ["API-STC-003"] = "Task.WhenAny(...).Result 的 IL 返回内层 Task 对象、VM 返回 null（解释器为内层结果值）。",
            ["API-STC-009"] = "Task.Run(...).Result 在 VM 下取值为竞态：宿主内嵌执行为 null，独立 CLI 进程执行时可能为 3。",
            ["API-STC-010"] = "Task.StartNew(...).Result 的 VM 返回 null（解释器/IL 为结果值）。",
            ["API-STC-011"] = "Task.Factory.StartNew(...).Result 的 IL 抛 RUNTIME_ERROR（Task.Result 成员缺失），VM 返回 null。",
            ["API-STC-012"] = "Thread.Sleep / TaskScheduler.Default / Thread.CurrentThread 在 IL 下触发编译期非法 IL（COMPILER_ERROR）。"
        };
        Assert.Equal(7, declared.Count);
    }

    [Fact]
    public void TaskStaticSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
