using Old8Lang.Semantic;

namespace Old8Lang.Tests.Runtime.Semantic;

public class StaticSemanticTests
{
    private static StaticSemanticResult Analyze(
        string source,
        TypeCheckLevel level = TypeCheckLevel.Strict,
        SemanticTargetMode mode = SemanticTargetMode.Interpreter,
        string? filePath = null,
        string? cliOverride = null,
        string? projectRoot = null)
    {
        return StaticSemanticAnalysis.AnalyzeText(
            source,
            uri: "file:///memory/main.old8",
            filePath: filePath,
            level: level,
            mode: mode,
            cliTypeCheckOverride: cliOverride,
            projectRoot: projectRoot);
    }

    [Fact]
    public void C1_LambdaContext_GenericProjection_InfersListString()
    {
        var source = """
            class User {
                public name:string
                public age:int
            }
            func Names(users:list<User>):list<string> {
                return users.AsLazy()
                    .Where((u) -> u.age >= 18)
                    .Select((u) -> u.name)
                    .ToList()
            }
            """;
        var result = Analyze(source);
        Assert.True(!result.HasErrors);
        var lambdaParams = result.Evidence.Where(e => e.Kind == "lambda-parameter" && e.Name == "u").ToList();
        Assert.NotEmpty(lambdaParams);
        Assert.All(lambdaParams, e => Assert.Equal("User", e.TypeName));
        Assert.Contains(result.Evidence, e => e.Kind == "lambda-result" && e.TypeName == "(User) -> string");
    }

    [Fact]
    public void ForInPatternBindings_AreVisibleToBodyAndGuard()
    {
        var source = """
            func scan(pairs) {
                total <- 0
                for (k, v) in pairs if k > 0 {
                    total <- total + k + v
                }
                return total
            }
            """;
        var result = Analyze(source, TypeCheckLevel.Checked);
        Assert.DoesNotContain(result.Diagnostics, d => d.IsError);
        Assert.DoesNotContain(result.Evidence, e =>
            e.Kind == "identifier" && (e.Name == "k" || e.Name == "v") &&
            e.UnknownReason == SemanticUnknownReason.NoBinding);
        Assert.Contains(result.Evidence, e =>
            e.Kind == "identifier" && e.Name == "k" && e.SymbolIdentity is not null);
        Assert.Contains(result.Evidence, e =>
            e.Kind == "identifier" && e.Name == "v" && e.SymbolIdentity is not null);
    }

    [Fact]
    public void C1_TypeMismatch_ReturnIntRaisesProofDiagnostic()
    {
        var source = """
            func bad():int {
                return "text"
            }
            """;
        var result = Analyze(source);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.TypeMismatch && d.Severity == StaticSemanticDiagnosticSeverity.Error);
    }

    [Fact]
    public void C1_AmbiguousOverload_ReportsAmbiguousDiagnostic()
    {
        var source = """
            func pick(x:int):int { return x }
            func pick(x:string):string { return x }
            func test() {
                r <- pick(dynamicValue)
            }
            """;
        var result = Analyze(source, TypeCheckLevel.Checked);
        Assert.Contains(result.Diagnostics, d => d.Code is StaticDiagnosticCodes.AmbiguousCall or StaticDiagnosticCodes.UnknownEvidence);
    }

    [Fact]
    public void C1_Recursion_Terminates()
    {
        var source = """
            func fib(n:int):int {
                if n <= 1 {
                    return n
                }
                return fib(n - 1) + fib(n - 2)
            }
            """;
        var result = Analyze(source);
        Assert.True(!result.HasErrors);
    }

    [Fact]
    public void C2_EarlyReturn_NullProof_NoFalsePositive()
    {
        var source = """
            func lengthOf(s:string?):int {
                if s == null {
                    return 0
                }
                return s.Length
            }
            """;
        var result = Analyze(source);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
    }

    [Fact]
    public void C2_NullDereference_ReportsOnNullable()
    {
        var source = """
            func broken(s:string?):int {
                return s.Length
            }
            """;
        var result = Analyze(source);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference && d.Severity == StaticSemanticDiagnosticSeverity.Error);
    }

    [Fact]
    public void C2_Reassignment_WithdrawsProof()
    {
        var source = """
            func broken():int {
                s:string? <- "x"
                if s == null { return 0 }
                s <- null
                return s.Length
            }
            """;
        var result = Analyze(source);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
    }

    [Fact]
    public void C3_BoolMatch_MissingBranch()
    {
        var source = """
            func f(b:bool):int {
                return switch b {
                    case true -> 1
                }
            }
            """;
        var result = Analyze(source);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive && d.Message.Contains("false"));
        var coverage = Assert.Single(result.BranchCoverage);
        Assert.Contains("false", coverage.MissingValues);
    }

    [Fact]
    public void C3_BoolMatch_Exhaustive_NoDiagnostic()
    {
        var source = """
            func f(b:bool):int {
                return switch b {
                    case true -> 1
                    case false -> 0
                }
            }
            """;
        var result = Analyze(source);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
    }

    [Fact]
    public void C3_GuardedBranch_DoesNotCoverDomain()
    {
        var source = """
            func f(b:bool, flag:bool):int {
                return switch b {
                    case value:bool if flag -> 1
                    case false -> 0
                }
            }
            """;
        var result = Analyze(source);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
    }

    [Fact]
    public void C3_EnumMatch_OpenDomain_RequiresDefault()
    {
        var source = """
            enum Color {
                Red,
                Blue
            }
            func f(c:Color):int {
                return switch c {
                    case Color.Red -> 1
                    case Color.Blue -> 2
                }
            }
            """;
        var result = Analyze(source);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        var coverage = Assert.Single(result.BranchCoverage);
        Assert.False(coverage.DomainClosed);
    }

    [Fact]
    public void C3_UnreachableAfterWildcard_Reported()
    {
        var source = """
            func f(x:int):int {
                return switch x {
                    default -> 0
                    case 1 -> 1
                }
            }
            """;
        var result = Analyze(source);
        Assert.Contains(result.Diagnostics, d => d.Code == "O8-SYN-001" && d.Message.Contains("default"));
    }

    [Fact]
    public void Dynamic_SuppressesProofDiagnostics()
    {
        var source = """
            func bad():int {
                return "text"
            }
            """;
        var result = Analyze(source, TypeCheckLevel.Dynamic);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.TypeMismatch);
        Assert.False(result.HasErrors);
    }

    [Fact]
    public void Checked_ProofError_IsWarning()
    {
        var source = """
            func bad():int {
                return "text"
            }
            """;
        var result = Analyze(source, TypeCheckLevel.Checked);
        var diag = Assert.Single(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.TypeMismatch);
        Assert.Equal(StaticSemanticDiagnosticSeverity.Warning, diag.Severity);
        Assert.False(result.HasErrors);
    }

    [Fact]
    public void C1_ExplicitLambdaAnnotation_AndOmitted_ProduceSameResult()
    {
        var explicitSource = """
            class User {
                public name:string
                public age:int
            }
            func Names(users:list<User>):list<string> {
                return users.AsLazy()
                    .Where((u:User) -> u.age >= 18)
                    .Select((u:User) -> u.name)
                    .ToList()
            }
            """;
        var omittedSource = """
            class User {
                public name:string
                public age:int
            }
            func Names(users:list<User>):list<string> {
                return users.AsLazy()
                    .Where((u) -> u.age >= 18)
                    .Select((u) -> u.name)
                    .ToList()
            }
            """;
        var explicitResult = Analyze(explicitSource);
        var omittedResult = Analyze(omittedSource);
        Assert.True(!explicitResult.HasErrors);
        Assert.True(!omittedResult.HasErrors);
        Assert.Equal(
            explicitResult.Evidence.First(e => e.Kind == "lambda-result" && e.TypeName == "(User) -> string").TypeName,
            omittedResult.Evidence.First(e => e.Kind == "lambda-result" && e.TypeName == "(User) -> string").TypeName);
    }

    [Fact]
    public void C2_AndShortCircuit_PremiseApplies()
    {
        var source = """
            func safe(a:string?, b:string?):int {
                if a != null and b != null {
                    return a.Length + b.Length
                }
                return 0
            }
            """;
        var result = Analyze(source);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
    }

    [Fact]
    public void C2_ReassignmentInsideLoop_WithdrawsProof()
    {
        var source = """
            func broken():int {
                s:string? <- "x"
                if s == null { return 0 }
                for i in [1, 2] {
                    s <- null
                }
                return s.Length
            }
            """;
        var result = Analyze(source);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
    }

    [Fact]
    public void C3_EnumOpenDomain_WithDefault_NoDiagnostic()
    {
        var source = """
            enum Color {
                Red,
                Blue
            }
            func f(c:Color):int {
                return switch c {
                    case Color.Red -> 1
                    case Color.Blue -> 2
                    default -> 0
                }
            }
            """;
        var result = Analyze(source);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        var coverage = Assert.Single(result.BranchCoverage);
        Assert.True(coverage.IsExhaustive);
        Assert.False(coverage.DomainClosed);
    }

    [Fact]
    public void C3_LegacySwitchStatement_AllowsPartialCases()
    {
        var source = """
            func f(x:int):int {
                switch x {
                    case 1 {
                        return 10
                    }
                }
                return 0
            }
            """;
        var result = Analyze(source);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
    }
}
