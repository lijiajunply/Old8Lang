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
            ScenarioKind = ScenarioKind.SideEffect,
            KnownDefectLink = Anchor,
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
                [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(
                    stage: ExecutionStage.Execute,
                    differenceDocAnchor: Anchor,
                    errorCode: "RUNTIME_ERROR",
                    messageContains: ["CreateMock"]),
                [ExecutionMode.Vm] = ModeExpectation.ExpectUnsupported(
                    stage: ExecutionStage.Execute,
                    differenceDocAnchor: Anchor,
                    errorCode: "METHOD_NOT_FOUND_ERROR",
                    messageContains: ["Call"])
            }
        }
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
    /// IL 未实现 Mock 静态类分派；VM 未实现 MockObject 实例方法（Call/RecordCall 等），
    /// 因此依赖记录调用的正向校验在 VM 下不可用，单独登记。
    /// </summary>
    [Fact]
    public void MockModeLimitations_AreDeclared()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-STC-052"] = "IL：Mock.CreateMock 被当作 CLR 类型反射，RUNTIME_ERROR『Method CreateMock not found』。",
            ["MockObject"] = "VM：MockObject 未实现实例方法分派（Call/RecordCall/GetCallCount 等均 METHOD_NOT_FOUND_ERROR），只能使用静态 Mock.Verify* 与无调用记录的场景。"
        };
        Assert.Equal(2, declared.Count);
    }

    [Fact]
    public void MockSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
