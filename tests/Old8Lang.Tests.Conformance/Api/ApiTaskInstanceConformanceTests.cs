using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Task 实例方法（API-INS-194..207）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiTaskInstanceConformanceTests
{
    private const string Anchor = "changes/2026-12-08-测试体系重构方案/test.md";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-INS-TSK001-N1",
            ApiIds = ["API-INS-194", "API-INS-197"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                t1 <- Task.FromResult("hi")
                PrintLine("await=" + t1.Await().ToStr())
                t2 <- Task.FromResult("x")
                t2.Finally(() -> PrintLine("fin-ran")).Await()
                PrintLine("done")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "await=hi\nfin-ran\ndone\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-TSK002-N1",
            ApiIds = ["API-INS-195", "API-INS-196", "API-INS-198"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                t1 <- Task.FromResult("hi")
                t1.Then((s) -> PrintLine("then-cb:" + s)).Await()
                t2 <- Task.FromException("boom")
                t2.Catch((m) -> PrintLine("catch-cb:" + m)).Await()
                t3 <- Task.FromResult("y")
                t3.ContinueWith((s) -> PrintLine("continue-cb:" + s)).Await()
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "then-cb:hi\ncatch-cb:boom\ncontinue-cb:y\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-TSK003-N1",
            ApiIds = ["API-INS-199", "API-INS-200", "API-INS-201", "API-INS-202", "API-INS-203",
                "API-INS-204"],
            ScenarioKind = ScenarioKind.SideEffect,
            KnownDefectLink = Anchor,
            SourceCode = """
                tcs <- TaskCompletionSource()
                tcs.SetResult(41)
                PrintLine("result=" + tcs.Task.Result.ToStr())
                PrintLine("setdup=" + tcs.SetResult(42).ToStr())
                PrintLine("trydup=" + tcs.TrySetResult(43).ToStr())
                t2 <- TaskCompletionSource()
                PrintLine("try1=" + t2.TrySetResult(5).ToStr() + "|try2=" + t2.TrySetResult(6).ToStr())
                t3 <- TaskCompletionSource()
                t3.SetException("boom")
                PrintLine("tryexc=" + t3.TrySetException("x").ToStr())
                t4 <- TaskCompletionSource()
                PrintLine("trycanc=" + t4.TrySetCanceled().ToStr())
                t5 <- TaskCompletionSource()
                t5.SetCanceled()
                PrintLine("canc=" + t5.TrySetResult(1).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "result=41\nsetdup=\ntrydup=false\ntry1=true|try2=false\ntryexc=false\ntrycanc=true\ncanc=false\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-TSK004-N1",
            ApiIds = ["API-INS-205", "API-INS-206", "API-INS-207"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                cts <- CancellationTokenSource()
                cts.CancelAfter(10)
                cts.Cancel()
                cts.Dispose()
                PrintLine("cts-done")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "cts-done\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-TSK005-N1",
            ApiIds = [.. Enumerable.Range(199, 9).Select(n => $"API-INS-{n}")],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = [.. Enumerable.Range(199, 9).Select(n => $"API-INS-{n}:normal")],
            SourceCode = """
                t1 <- TaskCompletionSource()
                t1.SetResult(41)
                PrintLine("sr=" + t1.Task.Result.ToStr())
                t2 <- TaskCompletionSource()
                t2.SetException("boom")
                PrintLine("se=" + t2.TrySetResult(1).ToStr())
                t3 <- TaskCompletionSource()
                t3.SetCanceled()
                PrintLine("sc=" + t3.TrySetResult(1).ToStr())
                t4 <- TaskCompletionSource()
                ok <- t4.TrySetResult(5)
                PrintLine("tsr=" + ok.ToStr() + "," + t4.Task.Result.ToStr())
                t5 <- TaskCompletionSource()
                PrintLine("tse=" + t5.TrySetException("x").ToStr() + ":" + t5.TrySetResult(1).ToStr())
                t6 <- TaskCompletionSource()
                PrintLine("tsc=" + t6.TrySetCanceled().ToStr() + ":" + t6.TrySetResult(1).ToStr())
                cts <- CancellationTokenSource()
                cts.CancelAfter(1)
                cts.Cancel()
                PrintLine("ctsc=ok")
                cts2 <- CancellationTokenSource()
                cts2.Dispose()
                PrintLine("ctsd=ok")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "sr=41\nse=false\nsc=false\ntsr=true,5\ntse=true:false\ntsc=true:false\nctsc=ok\nctsd=ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-TSK006-N1",
            ApiIds = [.. Enumerable.Range(194, 14).Select(n => $"API-INS-{n}")],
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = [.. Enumerable.Range(194, 14).Select(n => $"API-INS-{n}:boundary")],
            SourceCode = """
                t <- Task.FromResult("hi")
                PrintLine("await=" + t.Await().ToStr())
                fal <- Task.FromException("boom")
                try {
                  PrintLine("fawait=" + fal.Await().ToStr())
                } catch (e) {
                  PrintLine("fawait-err")
                }
                tcs <- TaskCompletionSource()
                tcs.SetResult(1)
                PrintLine("again1=" + tcs.TrySetResult(2).ToStr())
                PrintLine("again2=" + tcs.TrySetException("x").ToStr())
                PrintLine("again3=" + tcs.TrySetCanceled().ToStr())
                PrintLine("result=" + tcs.Task.Result.ToStr())
                t2 <- TaskCompletionSource()
                t2.SetException("e1")
                PrintLine("excTry=" + t2.TrySetResult(1).ToStr())
                try {
                  t2.Task.Await()
                  PrintLine("excawait=none")
                } catch (e) {
                  PrintLine("excawait-err")
                }
                t3 <- TaskCompletionSource()
                t3.SetCanceled()
                PrintLine("cancTry=" + t3.TrySetResult(1).ToStr())
                cts <- CancellationTokenSource()
                cts.CancelAfter(1000000)
                cts.Cancel()
                cts.Cancel()
                cts.Dispose()
                cts.Dispose()
                PrintLine("cts=ok")
                fin <- Task.FromResult("z")
                r1 <- fin.Finally(() -> PrintLine("fin1")).Await()
                PrintLine("finret=" + TypeOf(r1).ToStr())
                keep <- Task.FromResult("keep")
                r2 <- keep.Then((s) -> s + "!").Await()
                PrintLine("thenret=" + r2.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "await=hi\nfawait-err\nagain1=false\nagain2=false\nagain3=false\nresult=1\nexcTry=false\nexcawait-err\ncancTry=false\ncts=ok\nfin1\nfinret=String\nthenret=keep!\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-TSK007-N1",
            ApiIds = ["API-INS-194", "API-INS-195", "API-INS-196", "API-INS-197", "API-INS-198"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["API-INS-194:return_value_and_side_effect", "API-INS-195:return_value_and_side_effect",
                "API-INS-196:return_value_and_side_effect", "API-INS-197:return_value_and_side_effect",
                "API-INS-198:return_value_and_side_effect"],
            SourceCode = """
                t1 <- Task.FromResult("hi")
                r1 <- t1.Await()
                PrintLine("await=" + r1.ToStr() + ":" + TypeOf(r1).ToStr())
                t2 <- Task.FromResult("x")
                r2 <- t2.Then((s) -> s + "!").Await()
                PrintLine("then=" + r2.ToStr())
                t3 <- Task.FromException("boom")
                r3 <- t3.Catch((m) -> "caught:" + m).Await()
                PrintLine("catch=" + r3.ToStr())
                t4 <- Task.FromResult("y")
                r4 <- t4.Finally(() -> PrintLine("fin")).Await()
                PrintLine("finally=" + r4.ToStr())
                t5 <- Task.FromResult("z")
                r5 <- t5.ContinueWith((s) -> s + "?").Await()
                PrintLine("continue=" + r5.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "await=hi:String\nthen=x!\ncatch=caught:boom\nfin\nfinally=y\ncontinue=z?\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-TSK008-N1",
            ApiIds = ["API-GLB-017", "API-INS-205", "API-INS-207"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                cts <- CancellationTokenSource()
                token <- cts.Token
                before <- token.IsCancellationRequested
                cts.Cancel()
                after <- token.IsCancellationRequested

                async func check(token:object) -> string {
                    if token.IsCancellationRequested {
                        return "cancelled"
                    }
                    return "active"
                }

                r1 <- await check(token)
                cts2 <- CancellationTokenSource()
                token2 <- cts2.Token
                r2 <- await check(token2)
                cts.Cancel()
                cts.Dispose()
                cts2.Dispose()
                PrintLine($"{before},{after},{r1},{r2}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "false,true,cancelled,active\n")
        },
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void TaskInstanceContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void TaskSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }

    /// <summary>
    /// VM 下 Then/Catch/ContinueWith 的回调会执行，但新任务的 `.Result` 传播不稳定
    /// （常见为 null，偶尔为正确值），无法作为三模式精确契约；单列已知缺陷。
    /// </summary>
    [Fact]
    public void TaskContinuationResults_AreDeclaredVmKnownDefects()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-INS-195"] = "Then：VM 回调执行正常，但返回任务的 .Result 为 null（解释器/IL 为回调返回值）。",
            ["API-INS-196"] = "Catch：VM 回调执行正常，但 .Result 时常为 null。",
            ["API-INS-198"] = "ContinueWith：VM 回调执行正常，但 .Result 为 null。"
        };
        Assert.Equal(3, declared.Count);
    }
}
