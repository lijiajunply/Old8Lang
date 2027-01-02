using Old8Lang.Semantic;

namespace Old8Lang.Tests.Runtime.Semantic;

/// <summary>or 模式在 union 穷尽性分析中的标签并集覆盖契约。</summary>
public class OrPatternSemanticTests
{
    private static StaticSemanticResult Analyze(string source) =>
        StaticSemanticAnalysis.AnalyzeText(
            source,
            uri: "file:///memory/or-pattern.old8",
            filePath: null,
            level: TypeCheckLevel.Strict,
            mode: SemanticTargetMode.Interpreter);

    private static string Dump(StaticSemanticResult result) =>
        string.Join("\n", result.Diagnostics.Select(d => $"{d.Code} {d.Severity} {d.Line}:{d.Column} {d.Message}"));

    [Fact]
    public void OrPattern_UnionAlternatives_CoverAllTags()
    {
        const string source = """
            union S {
                A
                B(x: int)
                C(text: string)
            }
            func f(s:S):int {
                return switch s {
                    case S.A | S.B(_) | S.C(_) -> 1
                }
            }
            """;
        var result = Analyze(source);
        Assert.True(!result.Diagnostics.Any(d => d.Code == StaticDiagnosticCodes.NonExhaustive), Dump(result));
        var coverage = Assert.Single(result.BranchCoverage, c => c.DomainKind == "union-closed");
        Assert.True(coverage.IsExhaustive);
        Assert.Empty(coverage.MissingValues);
        Assert.Contains("S.A", coverage.CoveredValues);
        Assert.Contains("S.B", coverage.CoveredValues);
        Assert.Contains("S.C", coverage.CoveredValues);
    }

    [Fact]
    public void OrPattern_SameBindingAcrossAlternatives_CoversAllTagsAndBindsVariable()
    {
        const string source = """
            union S {
                A
                B(x: int)
                C(x: int)
            }
            func f(s:S):int {
                return switch s {
                    case S.A -> 0
                    case S.B(x) | S.C(x) -> x
                }
            }
            """;
        var result = Analyze(source);
        Assert.True(!result.Diagnostics.Any(d => d.Code == StaticDiagnosticCodes.NonExhaustive), Dump(result));
        var coverage = Assert.Single(result.BranchCoverage, c => c.DomainKind == "union-closed");
        Assert.True(coverage.IsExhaustive);
        Assert.Empty(coverage.MissingValues);
    }

    [Fact]
    public void OrPattern_MissingTagStillReportsNonExhaustive()
    {
        const string source = """
            union S {
                A
                B(x: int)
                C(text: string)
            }
            func f(s:S):int {
                return switch s {
                    case S.A | S.B(_) -> 1
                }
            }
            """;
        var result = Analyze(source);
        var diagnostic = Assert.Single(result.Diagnostics,
            d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("S.C", diagnostic.Message);
        var coverage = Assert.Single(result.BranchCoverage, c => c.DomainKind == "union-closed");
        Assert.False(coverage.IsExhaustive);
        Assert.Contains("S.C", coverage.MissingValues);
    }

    [Fact]
    public void OrPattern_GuardedAlternatives_DoNotCoverTags()
    {
        const string source = """
            union S {
                A
                B(x: int)
            }
            func f(s:S):int {
                return switch s {
                    case S.A | S.B(_) if true -> 1
                }
            }
            """;
        var result = Analyze(source);
        var diagnostic = Assert.Single(result.Diagnostics,
            d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("S.A", diagnostic.Message);
        Assert.Contains("S.B", diagnostic.Message);
    }
}
