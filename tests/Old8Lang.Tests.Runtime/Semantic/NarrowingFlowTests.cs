using Old8Lang.Semantic;

namespace Old8Lang.Tests.Runtime.Semantic;

public class NarrowingFlowTests
{
    private static StaticSemanticResult Analyze(string source, TypeCheckLevel level = TypeCheckLevel.Strict,
        SemanticTargetMode mode = SemanticTargetMode.Interpreter) =>
        StaticSemanticAnalysis.AnalyzeText(source, uri: "file:///memory/narrowing.old8",
            level: level, mode: mode);

    [Theory]
    [InlineData(SemanticTargetMode.Interpreter)]
    [InlineData(SemanticTargetMode.Il)]
    [InlineData(SemanticTargetMode.Vm)]
    public void EarlyReturnAndConjunctionNarrowNullable(SemanticTargetMode mode)
    {
        const string source = """
            func early(s:string?):int {
                if s == null { return 0 }
                return s.Length
            }
            func conjunction(s:string?, t:string?):int {
                if s != null and t != null {
                    return s.Length + t.Length
                }
                return 0
            }
            func negated(s:string?):int {
                if !(s == null) {
                    return s.Length
                }
                return 0
            }
            """;
        var result = Analyze(source, mode: mode);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
    }

    [Fact]
    public void ReassignmentInvalidatesEarlierNarrowing()
    {
        const string source = """
            func f(s:string?):int {
                if s == null { return 0 }
                s <- null
                return s.Length
            }
            """;
        var result = Analyze(source);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
    }

    [Fact]
    public void BranchMergeKeepsProofOnlyWhenEveryPathPreservesIt()
    {
        const string bothKeep = """
            func f(s:string?, flag:bool):int {
                if s == null { return 0 }
                if flag {
                    n <- s.Length
                }
                return s.Length
            }
            """;
        const string elseBreaks = """
            func g(s:string?, flag:bool):int {
                if s == null { return 0 }
                if flag {
                    s <- null
                } else {
                    s <- null
                }
                return s.Length
            }
            """;
        Assert.DoesNotContain(Analyze(bothKeep).Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
        Assert.Contains(Analyze(elseBreaks).Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
    }
}
