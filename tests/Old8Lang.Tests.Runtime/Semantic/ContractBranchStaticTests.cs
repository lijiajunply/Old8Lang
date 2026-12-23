using Old8Lang.Semantic;

namespace Old8Lang.Tests.Runtime.Semantic;

public class ContractBranchStaticTests
{
    private static StaticSemanticResult Analyze(string source, TypeCheckLevel level) =>
        StaticSemanticAnalysis.AnalyzeText(source, uri: "file:///memory/contract_branch.old8", level: level);

    private const string ThreeStateSource = """
        func definitelyViolates(flag:bool):int ensures { result > 0 } {
            if flag { return 0 } else { return 0 }
        }
        func definitelySatisfies(flag:bool):int ensures { result >= 0 } {
            if flag { return 0 } else { return 1 }
        }
        func unknown(flag:bool):int ensures { result > 0 } {
            if flag { return 0 } else { return 1 }
        }
        func localViolation():int ensures { result > 0 } {
            x <- 0
            return x
        }
        func constantTrueViolation():int ensures { result > 0 } {
            if true { return 0 } else { return 1 }
        }
        func comparisonViolation():int ensures { result > 0 } {
            if 1 < 2 { return 0 } else { return 1 }
        }
        func assignedFlagViolation():int ensures { result > 0 } {
            flag <- true
            if flag { return 0 } else { return 1 }
        }
        func constantFalseSatisfies():int ensures { result > 0 } {
            if false { return 0 } else { return 1 }
        }
        func rangeSatisfies():int ensures { result > 0 } {
            x <- 3
            if x >= 0 and x <= 10 { return 1 } else { return 0 }
        }
        func branchAssignSatisfies():int ensures { result > 0 } {
            x <- 0
            if 0 < 1 { x <- 1 } else { x <- 2 }
            return x
        }
        """;

    [Fact]
    public void IntervalAnalysis_UsesPreconditionRangesForPostconditions()
    {
        const string source = """
            func impossible(x:int):int
                requires { x >= 0 and x <= 10 }
                ensures { x > 100 }
            {
                return x
            }
            func provable(x:int):int
                requires { x >= 0 and x <= 10 }
                ensures { x + 1 > 0 }
            {
                return x
            }
            func fromArithmetic(x:int):int
                requires { x > 10 }
                ensures { x - 1 > 0 }
            {
                return x
            }
            """;

        var checkedResult = Analyze(source, TypeCheckLevel.Checked);
        var warnings = checkedResult.Diagnostics
            .Where(d => d.Code == StaticDiagnosticCodes.ContractPostconditionViolation)
            .ToArray();
        Assert.Single(warnings);
        Assert.Contains("'impossible'", warnings[0].Message);

        var strict = Analyze(source, TypeCheckLevel.Strict);
        Assert.Single(strict.Diagnostics, d =>
            d.Code == StaticDiagnosticCodes.ContractPostconditionViolation &&
            d.Severity == StaticSemanticDiagnosticSeverity.Error);
    }

    [Fact]
    public void BranchAnalysis_ReportsOnlyDefiniteViolationsInCheckedAndStrict()
    {
        var dynamic = Analyze(ThreeStateSource, TypeCheckLevel.Dynamic);
        Assert.DoesNotContain(dynamic.Diagnostics, d => d.Code.StartsWith("O8-CONTRACT", StringComparison.Ordinal));

        var checkedResult = Analyze(ThreeStateSource, TypeCheckLevel.Checked);
        var warnings = checkedResult.Diagnostics
            .Where(d => d.Code == StaticDiagnosticCodes.ContractPostconditionViolation)
            .OrderBy(d => d.Line).ToArray();
        Assert.Equal(5, warnings.Length);
        Assert.All(warnings, warning => Assert.Equal(StaticSemanticDiagnosticSeverity.Warning, warning.Severity));
        Assert.Contains(warnings, warning => warning.Message.Contains("'definitelyViolates'"));
        Assert.Contains(warnings, warning => warning.Message.Contains("'localViolation'"));
        Assert.Contains(warnings, warning => warning.Message.Contains("'constantTrueViolation'"));
        Assert.Contains(warnings, warning => warning.Message.Contains("'comparisonViolation'"));
        Assert.Contains(warnings, warning => warning.Message.Contains("'assignedFlagViolation'"));
        Assert.DoesNotContain(warnings, warning => warning.Message.Contains("'definitelySatisfies'"));
        Assert.DoesNotContain(warnings, warning => warning.Message.Contains("'unknown'"));
        Assert.DoesNotContain(warnings, warning => warning.Message.Contains("'constantFalseSatisfies'"));
        Assert.DoesNotContain(warnings, warning => warning.Message.Contains("'rangeSatisfies'"));
        Assert.DoesNotContain(warnings, warning => warning.Message.Contains("'branchAssignSatisfies'"));

        var strict = Analyze(ThreeStateSource, TypeCheckLevel.Strict);
        Assert.Equal(5, strict.Diagnostics.Count(d => d.Code == StaticDiagnosticCodes.ContractPostconditionViolation &&
                                                       d.Severity == StaticSemanticDiagnosticSeverity.Error));
    }

    [Fact]
    public void StaticRequiresCheck_UsesKnownLocalScalarsAndRanges()
    {
        const string source = """
            func take(x:int):int
                requires { x >= 0 }
            {
                return x
            }
            func fromLiteral():int {
                x <- -1
                return take(x)
            }
            func fromArithmetic():int {
                x <- 2
                y <- x + 3
                return take(y)
            }
            """;

        var checkedResult = Analyze(source, TypeCheckLevel.Checked);
        var warnings = checkedResult.Diagnostics
            .Where(d => d.Code == StaticDiagnosticCodes.ContractPreconditionViolation)
            .ToArray();
        Assert.Single(warnings);
        Assert.Contains("'take'", warnings[0].Message);
        Assert.Contains("requires", warnings[0].Message);

        var strict = Analyze(source, TypeCheckLevel.Strict);
        Assert.Single(strict.Diagnostics, d =>
            d.Code == StaticDiagnosticCodes.ContractPreconditionViolation &&
            d.Severity == StaticSemanticDiagnosticSeverity.Error);

        var dynamic = Analyze(source, TypeCheckLevel.Dynamic);
        Assert.DoesNotContain(dynamic.Diagnostics, d => d.Code == StaticDiagnosticCodes.ContractPreconditionViolation);
    }

    [Fact]
    public void ReturnExpressionIntervals_UsePreconditionRangesForEnsures()
    {
        const string source = """
            func impossibleReturn(x:int):int
                requires { x >= 0 and x <= 10 }
                ensures { result > 100 }
            {
                return x + 1
            }
            func provableReturn(x:int):int
                requires { x >= 0 and x <= 10 }
                ensures { result > 0 }
            {
                return x + 1
            }
            func arithmeticReturn(x:int):int
                requires { x > 10 }
                ensures { result > 0 }
            {
                return x * 2 - 1
            }
            """;

        var checkedResult = Analyze(source, TypeCheckLevel.Checked);
        var warnings = checkedResult.Diagnostics
            .Where(d => d.Code == StaticDiagnosticCodes.ContractPostconditionViolation)
            .ToArray();
        Assert.Single(warnings);
        Assert.Contains("'impossibleReturn'", warnings[0].Message);

        var strict = Analyze(source, TypeCheckLevel.Strict);
        Assert.Single(strict.Diagnostics, d =>
            d.Code == StaticDiagnosticCodes.ContractPostconditionViolation &&
            d.Severity == StaticSemanticDiagnosticSeverity.Error);
    }

    [Theory]
    [InlineData("""
        func f(n:int):int requires { n > 0 } ensures { result < 0 } {
            n <- n * -1
            return n
        }
        """)]
    [InlineData("""
        func f():int ensures { result == 2 } {
            x <- 1
            g <- ():int -> {
                x <- 2
                return 0
            }
            y <- g()
            return x
        }
        """)]
    [InlineData("""
        func f(n:int):int requires { n > 0 } ensures { result < 0 } {
            g <- ():int -> {
                n <- -5
                return 0
            }
            y <- g()
            return n
        }
        """)]
    public void ReassignedOrCapturedValues_AreNotReportedAsViolations(string source) =>
        Assert.DoesNotContain(Analyze(source, TypeCheckLevel.Strict).Diagnostics,
            diagnostic => diagnostic.Code == StaticDiagnosticCodes.ContractPostconditionViolation);

    [Fact]
    public void ReassignedKnownValue_StillReportsDefiniteViolation()
    {
        var result = Analyze("""
            func f(n:int):int requires { n > 0 } ensures { result < 0 } {
                n <- 3
                return n
            }
            """, TypeCheckLevel.Strict);
        Assert.Contains(result.Diagnostics,
            diagnostic => diagnostic.Code == StaticDiagnosticCodes.ContractPostconditionViolation);
    }
}
