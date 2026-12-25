namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

/// <summary><c>nameof</c> 契约：取末段名称、不执行表达式，非法操作数与未知名称按行号报错。</summary>
[Trait("Category", "Conformance")]
public class NameofContractTests
{
    // 解释器执行到该语句才解析名称，IL 与 VM 在编译期解析。
    private const string StageDifference = "Docs/Old8Lang_Grammar.md#412-nameof-名称解析";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-OP-013-N1", "SYN-OP-013:normal", """
            class User {
                public name:string <- "x"
            }
            func label(value:int):string -> nameof(value)
            count <- 1
            PrintLine(nameof(count))
            PrintLine(nameof(User.name))
            PrintLine(label(7))
            """, """
            count
            name
            value
            """),

        Contract.Error("SYN-OP-013-E1", "SYN-OP-013:negative_syntax", """
            x <- 1
            PrintLine(nameof(x + 1))
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-OP-013-E2", "SYN-OP-013:unknown_name_negative", """
            x <- 1
            PrintLine(nameof(missing))
            """, code: "NAME_ERROR", line: 2)
            .StageIn(ExecutionMode.Il, ExecutionStage.Compile, StageDifference)
            .StageIn(ExecutionMode.Vm, ExecutionStage.Compile, StageDifference)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Nameof_PassesAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
