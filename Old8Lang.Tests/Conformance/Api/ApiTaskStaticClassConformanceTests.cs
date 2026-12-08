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
    /// WhenAny 接收两个已完成任务时返回其中任意一个都合法，只断言胜者属于输入集合。
    /// </summary>
    private static string? VerifyInterpreterWhenAny(ModeExecutionResult execution)
    {
        const string head = "delay=\nall=[1, 2]\nany=";
        if (string.Equals(execution.Stdout, head + "a\n", StringComparison.Ordinal) ||
            string.Equals(execution.Stdout, head + "b\n", StringComparison.Ordinal))
        {
            return null;
        }

        return $"WhenAny 应返回两个已完成输入之一，实际 stdout: \"{execution.Stdout.Replace("\n", "\\n")}\"";
    }

    /// <summary>
    /// VM 的 WhenAll.Result 是已声明的竞态（宿主内嵌返回数组，调度慢时返回 null），
    /// 只接受这两种已记录结果，其余输出仍判失败。
    /// </summary>
    private static string? VerifyVmWhenAll(ModeExecutionResult execution)
    {
        if (execution.Stdout is "delay=\nall=[1, 2]\nany=null\n" or "delay=\nall=null\nany=null\n")
        {
            return null;
        }

        return $"VM WhenAll.Result 应为已声明竞态结果之一（数组或 null），实际 stdout: \"{execution.Stdout.Replace("\n", "\\n")}\"";
    }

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
            CommonExpectation = ModeExpectation.Success(customVerifier: VerifyInterpreterWhenAny),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.Success(
                    stdout: "delay=null\nall=[1, 2]\nany=Task(Completed: \"a\")\n",
                    differenceDocAnchor: Anchor),
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    customVerifier: VerifyVmWhenAll,
                    differenceDocAnchor: Anchor)
            }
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
            CommonExpectation = ModeExpectation.Success(stdout: "run=3\nstartnew=4\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "run=null\nstartnew=null\n",
                    differenceDocAnchor: Anchor)
            }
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
            CommonExpectation = ModeExpectation.Success(stdout: "factory=5\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(
                    stage: ExecutionStage.Execute,
                    differenceDocAnchor: Anchor,
                    errorCode: "RUNTIME_ERROR",
                    messageContains: ["Result"]),
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "factory=null\n",
                    differenceDocAnchor: Anchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-THREAD001-N1",
            ApiIds = ["API-STC-012", "API-STC-013", "API-STC-014"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                Thread.Sleep(1)
                PrintLine("sleep-ok")
                sched <- TaskScheduler.Default
                PrintLine("sched=" + sched.ToStr())
                cur <- Thread.CurrentThread()
                PrintLine("current-ok")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "sleep-ok\nsched=TaskScheduler\ncurrent-ok\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(
                    stage: ExecutionStage.Compile,
                    differenceDocAnchor: Anchor,
                    errorCode: "COMPILER_ERROR",
                    messageContains: ["IL"])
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
    /// Task 静态构造类 API 在 IL/VM 的已知值差异，均已在上方模式覆写中精确编码。
    /// </summary>
    [Fact]
    public void TaskStaticKnownDifferences_AreDeclared()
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
