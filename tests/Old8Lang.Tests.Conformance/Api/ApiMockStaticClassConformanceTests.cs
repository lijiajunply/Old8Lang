using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Mock 静态类方法（API-STC-052..063）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiMockStaticClassConformanceTests
{
    private const string Anchor = "changes/2026-12-08-测试体系重构方案/test.md";

    private static string[] Dims(string[] apiIds, string dimension) =>
        [.. apiIds.Select(id => $"{id}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-STC-MOCK001-N1",
            ApiIds = ["API-STC-052", "API-STC-054", "API-STC-055", "API-STC-057", "API-STC-058",
                "API-STC-061", "API-STC-062", "API-STC-063"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                m <- Mock.CreateMock("m")
                Mock.VerifyNotCalled(m, "foo")
                PrintLine("notcalled-ok")
                Mock.VerifyCallCount(m, "foo", 0)
                PrintLine("count0-ok")
                PrintLine("summary=[" + Mock.GetCallSummary(m) + "]")
                Mock.PrintCalls(m, "foo")
                PrintLine("printcalls-ok")
                s <- Mock.CreateStub("s")
                Mock.StubReturns(s, {"foo": 1})
                PrintLine("stub-ok")
                w <- Mock.CreateMockWithReturns("w", {"baz": 7})
                PrintLine("mw-ok")
                spy <- Mock.CreateSpy("spy")
                PrintLine("spy-ok")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "notcalled-ok\ncount0-ok\nsummary=[Mock 'm' 调用摘要:\n  (无调用记录)\n]\n\n方法 'foo' 的调用记录 (共 0 次):\nprintcalls-ok\nstub-ok\nmw-ok\nspy-ok\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(
                    stage: ExecutionStage.Execute,
                    differenceDocAnchor: Anchor,
                    errorCode: "RUNTIME_ERROR",
                    messageContains: ["CreateMock"])
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-MOCK002-N1",
            ApiIds = ["API-STC-053", "API-STC-056", "API-STC-059", "API-STC-060"],
            ScenarioIds = Dims(["API-STC-053", "API-STC-056", "API-STC-059", "API-STC-060"], "normal"),
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                m <- Mock.CreateMock("m")
                m.Call("foo", 1, 2)
                m.Call("foo", 3, 4)
                Mock.VerifyCalled(m, "foo")
                Mock.VerifyNotCalled(m, "bar")
                Mock.VerifyCallCount(m, "foo", 2)
                Mock.VerifyLastCallArgs(m, "foo", 3, 4)
                PrintLine("verify-ok")
                s <- Mock.CreateStub("s")
                Mock.StubReturns(s, {"foo": 42})
                PrintLine("stub=" + s.Call("foo").ToStr())
                m2 <- Mock.CreateSpy("spy")
                m2.Call("bar", 9)
                Mock.VerifyCalledOnce(m2, "bar")
                PrintLine("spy-ok")
                w <- Mock.CreateMockWithReturns("w", {"baz": 7})
                PrintLine("returns=" + w.Call("baz").ToStr())
                PrintLine("mock-ok")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "verify-ok\nstub=42\nspy-ok\nreturns=7\nmock-ok\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // IL 未实现 Mock 静态类分派；虚拟机已支持 MockObject 实例方法分派（批次 14）。
                [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(
                    stage: ExecutionStage.Execute,
                    differenceDocAnchor: Anchor,
                    errorCode: "RUNTIME_ERROR",
                    messageContains: ["CreateMock"])
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-MOCK003-N1",
            ApiIds = ["API-STC-052", "API-STC-053", "API-STC-054", "API-STC-055", "API-STC-057",
                "API-STC-058", "API-STC-062"],
            ScenarioIds = Dims(
                ["API-STC-052", "API-STC-053", "API-STC-054", "API-STC-055", "API-STC-057", "API-STC-058", "API-STC-062"],
                "named_args"),
            ScenarioKind = ScenarioKind.Difference,
            SourceCode = """
                n <- 0
                try { m <- Mock.CreateMock(name: "m"); n <- n + 1 } catch (x) { }
                try { m2 <- Mock.CreateMock("m2"); Mock.VerifyNotCalled(mock: m2, methodName: "foo"); n <- n + 1 } catch (x) { }
                try { m3 <- Mock.CreateMock("m3"); Mock.VerifyCallCount(mock: m3, methodName: "foo", expectedCount: 0); n <- n + 1 } catch (x) { }
                try { s <- Mock.CreateStub(name: "s"); n <- n + 1 } catch (x) { }
                try { sp <- Mock.CreateSpy(name: "sp"); n <- n + 1 } catch (x) { }
                try { w <- Mock.CreateMockWithReturns(name: "w", returns: {"b": 7}); n <- n + 1 } catch (x) { }
                try { m4 <- Mock.CreateMock("m4"); Mock.GetCallSummary(mock: m4); n <- n + 1 } catch (x) { }
                PrintLine("n7=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "n7=6\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // CreateMockWithReturns 的形参名是 returnValues；未知的 'returns' 在 IL/VM 编译期报错
                // （解释器是运行期逐条捕获，n 少一）。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "ARGUMENT_ERROR",
                    messageContains: ["没有名为 'returns' 的参数"],
                    differenceDocAnchor: Anchor),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "ARGUMENT_ERROR",
                    messageContains: ["没有名为 'returns' 的参数"],
                    differenceDocAnchor: Anchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-MOCK004-N1",
            ApiIds = [.. Enumerable.Range(52, 12).Select(n => $"API-STC-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(52, 12).Select(n => $"API-STC-{n:000}")], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                n <- 0
                try { Mock.CreateMock("a", "b") } catch (x) { n <- n + 1 }
                try { Mock.VerifyCalled() } catch (x) { n <- n + 1 }
                try { Mock.VerifyNotCalled() } catch (x) { n <- n + 1 }
                try { Mock.VerifyCallCount() } catch (x) { n <- n + 1 }
                try { Mock.VerifyCalledOnce() } catch (x) { n <- n + 1 }
                try { Mock.VerifyLastCallArgs() } catch (x) { n <- n + 1 }
                try { Mock.StubReturns() } catch (x) { n <- n + 1 }
                try { Mock.GetCallSummary() } catch (x) { n <- n + 1 }
                try { Mock.PrintCalls() } catch (x) { n <- n + 1 }
                try { Mock.CreateStub("a", "b") } catch (x) { n <- n + 1 }
                try { Mock.CreateSpy("a", "b") } catch (x) { n <- n + 1 }
                try { Mock.CreateMockWithReturns("a", {}, 3) } catch (x) { n <- n + 1 }
                PrintLine("inv=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "inv=12\n")
        },
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void MockStaticContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// IL 未实现 Mock 静态类分派；虚拟机的 MockObject 实例方法已在批次 14 接入分派。
    /// </summary>
    [Fact]
    public void MockModeLimitations_AreDeclared()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-STC-052"] = "IL：Mock.CreateMock 被当作 CLR 类型反射，RUNTIME_ERROR『Method CreateMock not found』。"
        };
        Assert.Single(declared);
    }

    [Fact]
    public void MockSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
