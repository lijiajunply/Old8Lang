namespace Old8Lang.Tests.Conformance.Api;

/// <summary>Mock 验证失败时的语言级错误。预期取自 Docs/API_REFERENCE.md。</summary>
[Trait("Category", "Conformance")]
public class ApiMockContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        (Contract.Ok("API-STC-056-C1", "API-STC-056:error_behavior", """
            m <- Mock.CreateMock("m")
            try {
                Mock.VerifyCalled(mock: m, methodName: "f")
                PrintLine("accepted")
            } catch e {
                PrintLine(e.ErrorCode is string)
            }
            """, "true") with
            {
                ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
                {
                    [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(ExecutionStage.Execute,
                        "Docs/API_REFERENCE.md#63-mock-模拟对象", "RUNTIME_ERROR", expectedLine: 1)
                }
            })
            .Also("API-STC-056:named_args"),

        (Contract.Ok("API-STC-059-C1", "API-STC-059:error_behavior", """
            m <- Mock.CreateMock("m")
            try {
                Mock.VerifyCalledOnce(mock: m, methodName: "f")
                PrintLine("accepted")
            } catch e {
                PrintLine(e.ErrorCode is string)
            }
            """, "true") with
            {
                ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
                {
                    [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(ExecutionStage.Execute,
                        "Docs/API_REFERENCE.md#63-mock-模拟对象", "RUNTIME_ERROR", expectedLine: 1)
                }
            })
            .Also("API-STC-059:named_args"),

        (Contract.Ok("API-STC-058-C1", "API-STC-058:error_behavior", """
            m <- Mock.CreateMock("m")
            try {
                Mock.VerifyCallCount(m, "f", 2)
                PrintLine("accepted")
            } catch e {
                PrintLine(e.ErrorCode is string)
            }
            """, "true") with
            {
                ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
                {
                    [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(ExecutionStage.Execute,
                        "Docs/API_REFERENCE.md#63-mock-模拟对象", "RUNTIME_ERROR", expectedLine: 1)
                }
            }),

        (Contract.Ok("API-STC-060-C1", "API-STC-060:error_behavior", """
            m <- Mock.CreateMock("m")
            try {
                Mock.VerifyLastCallArgs(m, "f", 1)
                PrintLine("accepted")
            } catch e {
                PrintLine(e.ErrorCode is string)
            }
            """, "true") with
            {
                ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
                {
                    [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(ExecutionStage.Execute,
                        "Docs/API_REFERENCE.md#63-mock-模拟对象", "RUNTIME_ERROR", expectedLine: 1)
                }
            }),

        (Contract.Ok("API-STC-057-C1", "API-STC-057:error_behavior", """
            m <- Mock.CreateMock("m"); m.Call("f", 1)
            try {
                Mock.VerifyNotCalled(m, "f")
                PrintLine("accepted")
            } catch e {
                PrintLine(e.ErrorCode is string)
            }
            """, "true") with
            {
                ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
                {
                    [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(ExecutionStage.Execute,
                        "Docs/API_REFERENCE.md#63-mock-模拟对象", "RUNTIME_ERROR", expectedLine: 1)
                }
            })
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Api_MatchesReference(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
