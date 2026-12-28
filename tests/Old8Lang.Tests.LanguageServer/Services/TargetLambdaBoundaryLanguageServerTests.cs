using Old8Lang.LanguageServer.Services;
using Old8Lang.Semantic;

namespace Old8Lang.Tests.LanguageServer.Services;

public class TargetLambdaBoundaryLanguageServerTests
{
    [Theory]
    [InlineData("x")]
    [InlineData("x:int")]
    public void LocalTarget_KeepsParameterVisibleWithoutUndefinedDiagnostic(string parameter)
    {
        var source = $$"""
            func sample():int {
                square:(int) -> int <- ({{parameter}}) -> x * x
                return square(4)
            }
            """;
        var manager = new DocumentManager();
        var document = manager.UpdateDocument("file:///memory/target-lambda.old8", source, documentVersion: 1);
        Assert.DoesNotContain(document.Diagnostics, d => d.Message.Contains("未定义", StringComparison.Ordinal));
        Stage3SemanticService.AnalyzeAndAttach(document, null, null, null);
        Assert.NotNull(document.SemanticResult);
        var analysis = document.SemanticResult;
        Assert.Contains(analysis.Evidence, e => e.Kind == "lambda-parameter" && e.Name == "x" && e.TypeName == "int");
    }

    [Fact]
    public void MissingTarget_UnknownIsEvidence_NotAnUndefinedBinding()
    {
        const string source = """
            square <- (x) -> x * x
            value <- square(4)
            """;
        var manager = new DocumentManager();
        var document = manager.UpdateDocument("file:///memory/unknown-lambda.old8", source, documentVersion: 1);
        Assert.DoesNotContain(document.Diagnostics, d => d.Message.Contains("未定义", StringComparison.Ordinal));
        Stage3SemanticService.AnalyzeAndAttach(document, null, null, null);
        Assert.NotNull(document.SemanticResult);
        var analysis = document.SemanticResult;
        Assert.Contains(analysis.Evidence, e => e.Kind == "lambda-parameter" && e.Name == "x" &&
            e.EvidenceKind == TypeEvidenceKind.Unknown);
    }
}
