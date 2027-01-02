namespace Old8Lang.Tests.Conformance.Api;

/// <summary>W6 内置测试装饰器在解释器、IL 与 VM 下的声明与直接调用契约。</summary>
[Trait("Category", "Conformance")]
public class ApiW6TestDecoratorContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("W6-DECORATORS-LANG", "SYN-FN-004:normal", """
            log <- {}
            @beforeEach func setup() { log.Add("before") }
            @afterEach func cleanup() { log.Add("after") }
            @test func sample() { log.Add("test") }
            sample()
            setup()
            cleanup()
            PrintLine(log.Count)
            PrintLine(log[0] + ":" + log[1] + ":" + log[2])
            """, "3\ntest:before:after")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void BuiltinTestDecorators_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
