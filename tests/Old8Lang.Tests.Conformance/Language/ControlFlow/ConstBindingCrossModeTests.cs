using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

/// <summary>const 只读绑定在三模式下的注解定位、写入拒绝与删除拒绝核对。</summary>
[Trait("Category", "Conformance")]
public class ConstBindingCrossModeTests
{
    private static readonly ExecutionMode[] Modes =
    [
        ExecutionMode.Interpreter,
        ExecutionMode.Il,
        ExecutionMode.Vm
    ];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-CTL-009-N1", "SYN-CTL-009:normal", """
            const <- 3
            func read(ro: const <- 5):int {
                value: const <- ro
                return value + const
            }
            PrintLine(read())
            PrintLine(const)
            """, "8\n3"),

        Contract.Ok("SYN-CTL-009-N2", "SYN-CTL-009:boundary", """
            const <- 7
            func read(x: const <- 2):int {
                return x + const
            }
            PrintLine(read())
            const <- 8
            PrintLine(const)
            func scoped():int {
                total <- 0
                if true {
                    a: const <- 10
                    total <- total + a
                }
                if true {
                    b: const <- 20
                    total <- total + b
                }
                return total
            }
            PrintLine(scoped())
            """, "9\n8\n30"),

        Contract.Error("SYN-CTL-009-E1", "SYN-CTL-009:negative_syntax", """
            ro: const <-
            """, code: "SYNTAX_ERROR", line: 1, stage: ExecutionStage.Parse)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ConstBinding_PassesAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    private static void AssertRejectedAllModes(string code, string expectedCode, string messagePart)
    {
        foreach (var mode in Modes)
        {
            var (_, error) = MigratedConformanceBridge.RunOutcome(mode, code);
            Assert.Contains(messagePart, error?.Message ?? "");
            if (error is Old8Exception old8Error)
            {
                Assert.Equal(expectedCode, old8Error.ErrorCode);
            }
        }
    }

    [Theory]
    [InlineData("ro : const <- 1\nro <- 2")]
    [InlineData("func run():int {\n ro : const <- 1\n ro <- 2\n return ro\n}\nrun()")]
    [InlineData("func run():int {\n ro : const <- 1\n ro +<- 2\n return ro\n}\nrun()")]
    public void ConstReassignment_RejectedWithTypeErrorAllModes(string code)
    {
        AssertRejectedAllModes(code, "TYPE_ERROR", "const");
    }

    [Theory]
    [InlineData("k : const <- 5\ndel k")]
    [InlineData("func run():int {\n k : const <- 5\n del k\n return 0\n}\nrun()")]
    public void ConstDeletion_RejectedInAllModes(string code)
    {
        AssertRejectedAllModes(code, "INVALID_OPERATION_ERROR", "只读变量");
    }
}
