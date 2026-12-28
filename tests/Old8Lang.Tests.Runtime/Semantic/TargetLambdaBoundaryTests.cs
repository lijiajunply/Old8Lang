using Old8Lang.Semantic;

namespace Old8Lang.Tests.Runtime.Semantic;

/// <summary>S0 只固化静态证据；这里的诊断不构成新的动态运行时限制。</summary>
public class TargetLambdaBoundaryTests
{
    private static StaticSemanticResult Analyze(string source, TypeCheckLevel level = TypeCheckLevel.Strict) =>
        StaticSemanticAnalysis.AnalyzeText(source, uri: "file:///memory/target-lambda.old8", level: level);

    [Theory]
    [InlineData("x")]
    [InlineData("x:int")]
    public void LocalTarget_ExplicitAndOmittedParameter_KeepTargetEvidence(string parameter)
    {
        var result = Analyze($$"""
            func sample():int {
                square:(int) -> int <- ({{parameter}}) -> x * x
                return square(4)
            }
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.IsError);
        Assert.Contains(result.Evidence, e => e.Kind == "lambda-parameter" && e.Name == "x" && e.TypeName == "int");
        Assert.Contains(result.Evidence, e => e.Kind == "call" && e.Name == "square" && e.TypeName == "int");
    }

    [Fact]
    public void NoTarget_LaterCall_DoesNotBackInferParameter()
    {
        const string source = """
            square <- (x) -> x * x
            value <- square(4)
            """;
        var strict = Analyze(source);
        Assert.Contains(strict.Diagnostics, d => d.Code == StaticDiagnosticCodes.UnknownEvidence && d.Line == 1);
        Assert.Contains(strict.Evidence, e => e.Kind == "lambda-parameter" && e.Name == "x" &&
            e.EvidenceKind == TypeEvidenceKind.Unknown);
        var dynamicResult = Analyze(source, TypeCheckLevel.Dynamic);
        Assert.DoesNotContain(dynamicResult.Diagnostics, d => d.Code == StaticDiagnosticCodes.UnknownEvidence);
    }

    [Theory]
    [InlineData("square:(int, int) -> int <- (x:int) -> x", 1)]
    [InlineData("square:(int) -> int <- (x:string) -> 1", 1)]
    [InlineData("square:(int) -> int <- (x) -> \"bad\"", 1)]
    public void DeclaredTarget_ConflictsHaveStaticLocation(string source, int line)
    {
        var result = Analyze(source);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.TypeMismatch && d.Line == line);
    }

    [Theory]
    [InlineData("square()")]
    [InlineData("square(1, 2)")]
    [InlineData("square(\"bad\")")]
    public void DeclaredTarget_CallSignatureEvidence_DoesNotProveArgumentValidation(string call)
    {
        var result = Analyze("square:(int) -> int <- (x) -> x\nreference <- square\n" + call);
        Assert.Contains(result.Evidence, e => e.Kind == "identifier" && e.Name == "square" && e.TypeName == "(int) -> int");
        Assert.Contains(result.Evidence, e => e.Kind == "call" && e.Name == "square" && e.TypeName == "int");
        // 不把当前缺少直接调用参数检查定为合法；正确错误阶段由既有动态契约和后续定向实测裁定。
    }

    [Fact]
    public void NonUniqueCandidate_DoesNotSelectFirstSignature()
    {
        var result = Analyze("""
            func choose(f:(int) -> int):int { return f(1) }
            func choose(f:(string) -> string):string { return f("a") }
            value <- choose((x) -> x)
            """, TypeCheckLevel.Checked);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.AmbiguousCall && d.Line == 3);
        Assert.DoesNotContain(result.Calls, c => c.Name == "choose" && c.Selected);
    }
}
