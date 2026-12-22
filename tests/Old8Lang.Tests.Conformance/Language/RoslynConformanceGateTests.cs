using Old8Lang.Runtime.Contracts;
using Old8Lang.Tests.Conformance.Infrastructure;
using Old8Lang.Tests.Conformance.Language.Classes;
using Old8Lang.Tests.Conformance.Language.ControlFlow;
using Old8Lang.Tests.Conformance.Language.PatternsQuery;
using Old8Lang.Tests.Conformance.Language.Types;

namespace Old8Lang.Tests.Conformance.Language;

/// <summary>R1/R2 语法族在 RoslynCSharp 真实转译后端下的契约门禁。</summary>
public class RoslynConformanceGateTests
{
    public static IEnumerable<object[]> R1CaseData()
    {
        foreach (var (suite, cases) in R1Suites())
        {
            foreach (var caseDef in cases)
            {
                yield return [suite, caseDef.CaseId, caseDef];
            }
        }
    }

    private static IEnumerable<(string Suite, IReadOnlyList<ConformanceCase> Cases)> R1Suites()
    {
        yield return ("Lexical", LexicalConformanceTests.Cases);
        yield return ("ControlFlow", ControlFlowConformanceTests.Cases);
        yield return ("Collections", CollectionsConformanceTests.Cases);
        yield return ("Operators", OperatorsConformanceTests.Cases);
        yield return ("Functions", FunctionsConformanceTests.Cases);
    }

    [Theory]
    [MemberData(nameof(R1CaseData))]
    public void R1_Suites_RoslynEngineMatchesContract(string suite, string caseId, ConformanceCase caseDef)
    {
        var runner = new ConformanceRunner(
            new Dictionary<ExecutionMode, IBackendAdapter>
            {
                [ExecutionMode.Il] = new IlAdapter(IlEngineKind.RoslynCSharp)
            },
            catalog: null);
        var target = caseDef with
        {
            ModesOverride = [ExecutionMode.Il],
            CommonExpectation = caseDef.GetExpectationFor(ExecutionMode.Il)
        };
        var report = runner.Run(target);
        var result = Assert.Single(report.ModeResults);
        Assert.True(result.Passed,
            $"{suite} {caseId} 在 RoslynCSharp 下未通过: {string.Join("; ", result.FailureReasons)}");
    }

    public static IEnumerable<object[]> R3ClassCaseData()
    {
        foreach (var caseDef in ClassesConformanceTests.Cases)
        {
            yield return ["Classes", caseDef.CaseId, caseDef];
        }

        foreach (var caseDef in ColonInheritanceConformanceTests.Cases)
        {
            yield return ["ColonInheritance", caseDef.CaseId, caseDef];
        }
    }

    [Theory]
    [MemberData(nameof(R3ClassCaseData))]
    public void R3_01_ClassesAndInheritance_RoslynEngineMatchesContract(string suite, string caseId,
        ConformanceCase caseDef)
    {
        var runner = new ConformanceRunner(
            new Dictionary<ExecutionMode, IBackendAdapter>
            {
                [ExecutionMode.Il] = new IlAdapter(IlEngineKind.RoslynCSharp)
            },
            catalog: null);
        var target = caseDef with
        {
            ModesOverride = [ExecutionMode.Il],
            CommonExpectation = caseDef.GetExpectationFor(ExecutionMode.Il)
        };
        var report = runner.Run(target);
        var result = Assert.Single(report.ModeResults);
        Assert.True(result.Passed,
            $"{suite} {caseId} 在 RoslynCSharp 下未通过: {string.Join("; ", result.FailureReasons)}");
    }

    public static IEnumerable<object[]> R3MatchCaseData()
    {
        foreach (var caseDef in SwitchExpressionConformanceTests.Cases)
        {
            yield return ["SwitchExpression", caseDef.CaseId, caseDef];
        }

        foreach (var caseDef in PatternQueryConformanceTests.Cases)
        {
            yield return ["PatternsQuery", caseDef.CaseId, caseDef];
        }
    }

    [Theory]
    [MemberData(nameof(R3MatchCaseData))]
    public void R3_03_PatternsAndSwitch_RoslynEngineMatchesContract(string suite, string caseId,
        ConformanceCase caseDef)
    {
        var runner = new ConformanceRunner(
            new Dictionary<ExecutionMode, IBackendAdapter>
            {
                [ExecutionMode.Il] = new IlAdapter(IlEngineKind.RoslynCSharp)
            },
            catalog: null);
        var target = caseDef with
        {
            ModesOverride = [ExecutionMode.Il],
            CommonExpectation = caseDef.GetExpectationFor(ExecutionMode.Il)
        };
        var report = runner.Run(target);
        var result = Assert.Single(report.ModeResults);
        Assert.True(result.Passed,
            $"{suite} {caseId} 在 RoslynCSharp 下未通过: {string.Join("; ", result.FailureReasons)}");
    }

    public static IEnumerable<object[]> R3TypesCaseData()
    {
        foreach (var caseDef in ModulesTypesConformanceTests.ExecutableCases)
        {
            if (caseDef.GetExpectationFor(ExecutionMode.Il).OutcomeKind == ExpectedOutcomeKind.Unsupported)
                continue;
            yield return [caseDef.CaseId, caseDef];
        }
    }

    [Theory]
    [MemberData(nameof(R3TypesCaseData))]
    public void R3_03_TypesAndAnnotations_RoslynEngineMatchesContract(string caseId,
        ConformanceCase caseDef)
    {
        var runner = new ConformanceRunner(
            new Dictionary<ExecutionMode, IBackendAdapter>
            {
                [ExecutionMode.Il] = new IlAdapter(IlEngineKind.RoslynCSharp)
            },
            catalog: null);
        var target = caseDef with
        {
            ModesOverride = [ExecutionMode.Il],
            CommonExpectation = caseDef.GetExpectationFor(ExecutionMode.Il)
        };
        var report = runner.Run(target);
        var result = Assert.Single(report.ModeResults);
        Assert.True(result.Passed,
            $"Types {caseId} 在 RoslynCSharp 下未通过: {string.Join("; ", result.FailureReasons)}");
    }
}
