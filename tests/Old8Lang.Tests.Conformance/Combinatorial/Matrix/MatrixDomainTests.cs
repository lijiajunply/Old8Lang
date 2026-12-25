namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>矩阵自测：域完整、抽样均匀且可复现、根因规则没有失效，并能独立发现方案中的四个探针问题。</summary>
[Trait("Category", "Conformance")]
public class MatrixDomainTests
{
    private static readonly HashSet<string> NoFeatures = [];

    [Fact]
    public void Snippets_CoverEverySyntaxEntryExactlyOnce()
    {
        Assert.Equal(CatalogRegistry.Default.FeatureIds.Order(StringComparer.Ordinal),
            SyntaxSnippets.All.Select(s => s.FeatureId).Order(StringComparer.Ordinal));
        Assert.All(SyntaxSnippets.All, s => Assert.Equal(s.Scope == SnippetScope.Anywhere, s.ScopeReason is null));
    }

    [Fact]
    public void ContextMatrix_IsCompleteExceptUnspecifiedCombinations()
    {
        var missing = SyntaxSnippets.All.Where(s => s.HasContexts)
            .SelectMany(s => SyntaxContexts.All.Where(c => SyntaxContextMatrix.Build(s, c) is null).Select(c => $"{s.FeatureId} {c.Name}"));

        // 书面语义没有规定在 defer 块内再写这几项语法会怎样。
        Assert.Equal(["SYN-ERR-003 defer", "SYN-ERR-007 defer", "SYN-ERR-008 defer", "SYN-ERR-009 defer"], missing);
    }

    [Fact]
    public void ResultPropagation_ContextsKeepGrammarAndRealContext()
    {
        ConformanceCase Case(string context) => SyntaxContextMatrix.All.Single(c => c.CaseId == $"CTX-SYN-ERR-007-{context}");

        var finallyCase = Case("finally");
        Assert.Equal(ScenarioKind.Error, finallyCase.ScenarioKind);
        var finallyError = Assert.IsType<ErrorExpectation>(finallyCase.CommonExpectation.Error);
        Assert.Equal(ExecutionStage.Parse, finallyError.ExpectedStage);
        Assert.Equal("SYNTAX_ERROR", finallyError.ErrorCode);
        Assert.Equal(6, finallyError.ExpectedLine);
        Assert.Equal("parsed <- parse()?", finallyCase.SourceCode.Split('\n')[5].Trim());
        Assert.Contains("func ctxHostRun():Result<int, string>", finallyCase.SourceCode);
        Assert.Contains("} finally {", finallyCase.SourceCode);

        foreach (var contextName in new[] { "default_argument", "comprehension" })
        {
            var caseDef = Case(contextName);
            Assert.Equal(ScenarioKind.Normal, caseDef.ScenarioKind);
            Assert.Equal(ExpectedOutcomeKind.Success, caseDef.CommonExpectation.OutcomeKind);
            Assert.Equal("1\n1\n", caseDef.CommonExpectation.ExpectedStdout);
            Assert.Contains("func ctxRun():Result<int, string>", caseDef.SourceCode);
            Assert.Contains(".GetOrNull()", caseDef.SourceCode);
        }

        Assert.Contains("func ctxUse(value <- ctxRun())", Case("default_argument").SourceCode);
        Assert.Contains("[ctxRun().GetOrNull() for ctxItem in [1]]", Case("comprehension").SourceCode);
        Assert.Equal("CMD-030", Case("default_argument").AwaitingByMode.GetValueOrDefault(ExecutionMode.Vm));
        Assert.Equal("CMD-030", Case("default_argument").AwaitingByMode.GetValueOrDefault(ExecutionMode.VmRoundTrip));

        foreach (var (contextName, expectedLine) in new[]
                 {
                     ("lambda", 3), ("nested_closure", 5), ("generator", 3), ("async_function", 3)
                 })
        {
            var negative = Case(contextName);
            Assert.Equal(ScenarioKind.Error, negative.ScenarioKind);
            Assert.Equal(ExecutionStage.Parse, negative.CommonExpectation.Error?.ExpectedStage);
            Assert.Equal("SYNTAX_ERROR", negative.CommonExpectation.Error?.ErrorCode);
            Assert.Equal(expectedLine, negative.CommonExpectation.Error?.ExpectedLine);
        }

        Assert.Equal(16, SyntaxContextMatrix.All.Count(c => c.FeatureIds[0] == "SYN-ERR-007"));
    }

    [Fact]
    public void ContextSample_CoversEveryContextAndSnippet()
    {
        var sampled = SyntaxContextMatrix.All.Where(SyntaxContextMatrix.IsSampled).ToArray();

        var perContext = sampled.CountBy(c => c.CaseId.Split('-')[^1]).ToDictionary();
        Assert.Equal(SyntaxContexts.All.Count, perContext.Count);
        Assert.All(perContext.Values, count => Assert.InRange(count, 20, 32));
        Assert.All(sampled.CountBy(c => c.FeatureIds[0]), pair => Assert.InRange(pair.Value, 4, 5));
        Assert.Equal(SyntaxSnippets.All.Count(s => s.HasContexts), sampled.DistinctBy(c => c.FeatureIds[0]).Count());
    }

    /// <summary>清单按公开的用例集合生成计划；夜间组合混入计划会使默认档缺少执行记录。</summary>
    [Fact]
    public void FullMatrices_AreNotExposedToInventory()
    {
        foreach (var type in new[] { typeof(SyntaxContextMatrix), typeof(ApiArgumentMatrix) })
        {
            Assert.DoesNotContain(type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static),
                p => typeof(IEnumerable<ConformanceCase>).IsAssignableFrom(p.PropertyType));
        }

        Assert.True(SyntaxContextMatrixTests.Cases.Count * 2 < SyntaxContextMatrix.All.Count);
    }

    [Fact]
    public void ChangedFeature_RunsInEveryContext()
    {
        bool InTier(ConformanceCase c, IReadOnlySet<string> changed) => SyntaxContextMatrix.IsInDefaultTier(c, changed);
        var changed = new HashSet<string> { "SYN-OP-001" };

        Assert.All(SyntaxContextMatrix.All.Where(c => c.FeatureIds[0] == "SYN-OP-001"), c => Assert.True(InTier(c, changed)));
        Assert.Contains(SyntaxContextMatrix.All, c => c.FeatureIds[0] == "SYN-OP-001" && !InTier(c, NoFeatures));
    }

    [Fact]
    public void TypeMatrix_HasThreeKindsPerCombination()
    {
        var cases = TypeConstraintMatrixTests.Generate().ToArray();
        var constraints = TypeConstraintDomain.Constraints;
        var points = TypeConstraintDomain.Points;
        var updates = constraints.Sum(c =>
            (c.Compound is null ? 0 : c.Compound.Value.Bad is null ? 1 : 3) + (c.Increment is null ? 0 : c.Increment.Value.BadFrom is null ? 1 : 3));

        Assert.Equal(constraints.Count * (points.Count * 3 - points.Count(p => p.NoLineReason is not null)) + updates, cases.Length);
        Assert.Equal(cases.Length, cases.DistinctBy(c => c.CaseId).Count());
    }

    [Fact]
    public void DefectRules_AllMatchSomeCombination()
    {
        var typeTuples = TypeConstraintMatrixTests.Generate().Select(TypeMatrixDefects.Tuple).ToArray();
        var syntaxTuples = SyntaxContextMatrix.All
            .Select(c => new[] { c.FeatureIds[0], c.CaseId.Split('-')[^1] }).ToArray();

        Assert.All(TypeMatrixDefects.Rules, rule => Assert.Contains(typeTuples, rule.Matches));
        Assert.All(SyntaxMatrixDefects.Rules, rule => Assert.Contains(syntaxTuples, rule.Matches));
    }

    /// <summary>验收条件 A5：test.md §2 的 N1–N4 由矩阵发现，不依赖专门编写的用例。</summary>
    [Theory]
    [InlineData("MTX-lambda-int-R", "CMD-001", ExecutionMode.Vm)]
    [InlineData("MTX-tuple_destructure-refined-R", "CMD-003", ExecutionMode.Il)]
    [InlineData("CTX-SYN-ERR-002-top", "CMD-004", ExecutionMode.Interpreter)]
    [InlineData("CTX-SYN-ERR-003-generator", "CMD-005", ExecutionMode.Interpreter)]
    [InlineData("CTX-SYN-ERR-003-generator", "CMD-005", ExecutionMode.Il)]
    public void Matrix_FindsProbeDefects(string caseId, string defectId, ExecutionMode mode)
    {
        var caseDef = TypeConstraintMatrixTests.Cases.Concat(SyntaxContextMatrixTests.Cases).Single(c => c.CaseId == caseId);

        Assert.Equal(defectId, caseDef.DefectLinkFor(mode) ?? caseDef.AwaitingByMode.GetValueOrDefault(mode));
    }
}
