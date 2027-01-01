using Old8Lang.Compiler.Diagnostics;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Interpreter;
using Old8Lang.Semantic;

namespace Old8Lang.Tests.Backends.Compiler.Diagnostics;

/// <summary>IL 重载调用的提示边界：多个未定调用逐个降级为 U01，唯一重载不产生提示。</summary>
public class IlPerformanceHintRuleOverloadTests
{
    private const string Uri = "file:///memory/perf-il-overload.old8";
    private const string FileName = "perf-il-overload.old8";

    private static StaticSemanticResult Analyze(string source) =>
        StaticSemanticAnalysis.AnalyzeText(
            source,
            uri: Uri,
            filePath: FileName,
            level: TypeCheckLevel.Checked,
            mode: SemanticTargetMode.Il,
            projectRoot: Path.Combine(Path.GetTempPath(), "old8-perf-p2"));

    private static IReadOnlyList<PerformanceHint> Evaluate(StaticSemanticResult analysis) =>
        new IlPerformanceHintRule().Evaluate(new PerformanceHintContext(PerformanceDiagnosticTarget.Il, analysis));

    private static string GenerateSource(string source) =>
        RoslynIlCompiler.GenerateSource(new LangInterpreter().Build(source, FileName), FileName);

    private static string[] GeneratedLines(string generated) =>
        generated.ReplaceLineEndings("\n").Split('\n');

    private static int LineOf(string source, string marker)
    {
        var lines = source.ReplaceLineEndings("\n").Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            if (lines[index].Contains(marker, StringComparison.Ordinal)) return index + 1;
        }

        throw new InvalidOperationException($"fixture 缺少标记 {marker}");
    }

    [Fact]
    public void MultipleUnresolvedOverloadCalls_EmitU01Each_AndUniqueOverloadNoHint()
    {
        const string source = """
            func pick(x:int):int { return x }
            func pick(x:string):string { return x }
            func single(x:int):int { return x }
            func run(a, b) {
                first <- pick(a)
                second <- pick(b)
                chosen <- single(1)
                return chosen
            }
            """;
        var analysis = Analyze(source);
        var hints = Evaluate(analysis);
        var generated = GenerateSource(source);
        var firstLine = LineOf(source, "pick(a)");
        var secondLine = LineOf(source, "pick(b)");
        var uniqueLine = LineOf(source, "single(1)");
        Assert.Equal(2, hints.Count);
        Assert.All(hints, hint =>
        {
            Assert.Equal(PerformanceReasonIds.Insufficient, hint.ReasonId);
            Assert.Equal(PerformanceHintEvidenceKind.Unknown, hint.EvidenceKind);
            Assert.Contains("静态证据不足", hint.Detail, StringComparison.Ordinal);
            Assert.Null(hint.Advice);
        });
        Assert.Equal([firstLine, secondLine], hints.Select(hint => hint.Range.Line));
        Assert.DoesNotContain(hints, hint => hint.Range.Line == uniqueLine);
        Assert.DoesNotContain(hints, hint => hint.ReasonId == PerformanceReasonIds.IlCallTargetAmbiguous);
        var resolverLines = GeneratedLines(generated)
            .Where(line => line.Contains("IlOverloadResolver.Invoke(", StringComparison.Ordinal))
            .ToList();
        Assert.Contains(resolverLines, line => line.Contains($"SourcePosition({firstLine},", StringComparison.Ordinal));
        Assert.Contains(resolverLines, line => line.Contains($"SourcePosition({secondLine},", StringComparison.Ordinal));
        Assert.DoesNotContain(resolverLines, line => line.Contains($"SourcePosition({uniqueLine},", StringComparison.Ordinal));
        Assert.Contains("__fnT_single(", generated);
    }
}
