using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Combinatorial;

/// <summary>
/// P4 高风险交互：闭包写回 × 循环捕获、return/break × try-finally。
/// 每个交互固定一份内联源码与精确 stdout；既定的三模式差异用模式覆写 + 文档锚点锁定。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P4HighRisk")]
public class HighRiskInteractionConformanceTests
{
    private const string VmFinallyAnchor = "Docs/MODE_SUPPORT.md#虚拟机模式";
    private static readonly ConformanceRunner Runner = new(catalog: null);

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "P4-HRI-001",
            FeatureIds = ["P4-HRISK-CLOSURE"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                // 闭包写回外层局部变量 × 顶层 for 循环每轮闭包捕获
                c <- 0
                inc <- () -> {
                    c <- c + 1
                    return c
                }
                inc()
                inc()
                PrintLine("writeback=" + c.ToStr())

                fs <- {}
                for j <- 0, j < 3, j++ {
                    fs.Add(() -> j)
                }
                out <- ""
                for f in fs {
                    out <- out + f().ToStr()
                }
                PrintLine("loop=" + out)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "writeback=2\nloop=012\n")
        },
        new ConformanceCase
        {
            CaseId = "P4-HRI-002",
            FeatureIds = ["P4-HRISK-FINALLY"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                // return × try-finally、throw × try-finally、break × try-finally 的组合
                pos <- 0
                func retInTry() -> int {
                    try {
                        return 1
                    } finally {
                        PrintLine("finally1")
                    }
                }
                pos <- retInTry()
                PrintLine("pos=" + pos.ToStr())

                func throwInTry() -> int {
                    try {
                        throw "orig"
                    } finally {
                        PrintLine("finally-1")
                        pos <- pos + 1
                    }
                    return 999
                }
                try {
                    throwInTry()
                } catch (e) {
                    PrintLine("neg=" + pos.ToStr() + "|" + e.ToStr())
                }

                total <- 0
                for i <- 0, i < 3, i++ {
                    try {
                        if (i == 2) {
                            break
                        }
                        total <- total + 10
                    } finally {
                        total <- total + 1
                    }
                }
                PrintLine("break=" + total.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "finally1\npos=1\nfinally-1\nneg=2|orig\nbreak=23\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // 已实测的 VM 差异：break 退出 try 时不执行 finally，total 停在 22
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "finally1\npos=1\nfinally-1\nneg=2|orig\nbreak=22\n",
                    differenceDocAnchor: VmFinallyAnchor)
            },
            KnownDefectLink = "changes/Todo.md"
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void HighRiskInteractions_PassThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef, Runner);
    }

    [Fact]
    public void VmBreakFinallyOverride_IsDocumentedAndPinned()
    {
        var caseDef = Cases.Single(c => c.CaseId == "P4-HRI-002");
        var vmExpectation = caseDef.GetExpectationFor(ExecutionMode.Vm);

        Assert.True(caseDef.HasDocumentedOverride(ExecutionMode.Vm));
        Assert.Equal(VmFinallyAnchor, vmExpectation.DifferenceDocAnchor);
        Assert.NotEqual(caseDef.CommonExpectation.ExpectedStdout, vmExpectation.ExpectedStdout);
        Assert.Contains("break=22", vmExpectation.ExpectedStdout, StringComparison.Ordinal);
        Assert.Contains("break=23", caseDef.CommonExpectation.ExpectedStdout, StringComparison.Ordinal);
    }
}
