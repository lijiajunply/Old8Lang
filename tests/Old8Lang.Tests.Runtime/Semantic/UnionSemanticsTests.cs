using Old8Lang.Semantic;

namespace Old8Lang.Tests.Runtime.Semantic;

public class UnionSemanticsTests
{
    private static StaticSemanticResult Analyze(
        string source,
        Func<string, string?, StaticResolvedModule?>? moduleProvider = null,
        string? filePath = null)
    {
        return StaticSemanticAnalysis.AnalyzeText(
            source,
            uri: "file:///memory/main.old8",
            filePath: filePath,
            level: TypeCheckLevel.Strict,
            mode: SemanticTargetMode.Interpreter,
            moduleProvider: moduleProvider);
    }

    private static string Dump(StaticSemanticResult result) =>
        string.Join("\n", result.Diagnostics.Select(d => $"{d.Code} {d.Severity} {d.Line}:{d.Column} {d.Message}"));

    private static StaticResolvedModule ProviderModule(string key, string uri, string source)
    {
        var parsed = StaticSemanticFrontend.Parse(source, uri, null);
        var selection = TypeCheckConfig.Resolve(null, [], null, uri: uri);
        return new StaticResolvedModule(key, uri, null, source, parsed.Ast!, [], selection);
    }

    private const string GenericUnionSource = """
        union LoadState<T> {
            Loading
            Success(data:T)
            Failed(message:string)
        }
        func Label(state:LoadState<string>) -> string {
            return switch state {
                case LoadState.Loading -> "loading"
                case LoadState.Success(text) -> text
                case LoadState.Failed(reason) -> reason
            }
        }
        """;

    [Fact]
    public void E1_GenericUnion_FullTagCoverage_IsExhaustive()
    {
        var result = Analyze(GenericUnionSource);
        Assert.True(!result.Diagnostics.Any(d => d.Code == StaticDiagnosticCodes.NonExhaustive), Dump(result));
        var coverage = Assert.Single(result.BranchCoverage, c => c.DomainKind == "union-closed");
        Assert.Equal("union-closed", coverage.DomainKind);
        Assert.True(coverage.IsExhaustive);
        Assert.Empty(coverage.MissingValues);
    }

    [Fact]
    public void E1_MissingTag_ReportsExactMissingDeclarationTag()
    {
        const string source = """
            union LoadState<T> {
                Loading
                Success(data:T)
                Failed(message:string)
            }
            func Label(state:LoadState<string>) -> string {
                return switch state {
                    case LoadState.Loading -> "loading"
                    case LoadState.Success(text) -> text
                }
            }
            """;
        var result = Analyze(source);
        var diagnostic = Assert.Single(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("LoadState.Failed", diagnostic.Message);
        var coverage = Assert.Single(result.BranchCoverage, c => c.DomainKind == "union-closed");
        Assert.False(coverage.IsExhaustive);
        Assert.Contains("LoadState.Failed", coverage.MissingValues);
    }

    [Fact]
    public void E1_PartialPayloadArity_OrLiteral_DoesNotCoverTag()
    {
        const string wrongArity = """
            union Box {
                Pair(a:int, b:int)
                Empty
            }
            func f(b:Box) -> int {
                return switch b {
                    case Box.Pair(x) -> 0
                    case Box.Empty -> 1
                }
            }
            """;
        var arityResult = Analyze(wrongArity);
        var arityDiag = Assert.Single(arityResult.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("Box.Pair", arityDiag.Message);

        const string literalPayload = """
            union Box {
                Value(v:int)
                Empty
            }
            func f(b:Box) -> int {
                return switch b {
                    case Box.Value(1) -> 0
                    case Box.Empty -> 1
                }
            }
            """;
        var literalResult = Analyze(literalPayload);
        var literalDiag = Assert.Single(literalResult.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("Box.Value", literalDiag.Message);
    }

    [Fact]
    public void E1_GuardedFullTag_DoesNotRemoveTagFromCoverage()
    {
        const string source = """
            union LoadState<T> {
                Loading
                Success(data:T)
                Failed(message:string)
            }
            func Label(state:LoadState<string>, verbose:bool) -> string {
                return switch state {
                    case LoadState.Loading -> "loading"
                    case LoadState.Success(text) -> text
                    case LoadState.Failed(reason) if verbose -> reason
                }
            }
            """;
        var result = Analyze(source);
        var diagnostic = Assert.Single(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("LoadState.Failed", diagnostic.Message);
        Assert.True(!result.Diagnostics.Any(d => d.Code == StaticDiagnosticCodes.Unreachable), Dump(result));
    }

    [Fact]
    public void E1_GuardedOrPartialSameTagAfterUnguardedFullTag_ReportsUnreachable()
    {
        const string guardedAfter = """
            union LoadState<T> {
                Loading
                Success(data:T)
                Failed(message:string)
            }
            func Label(state:LoadState<string>, verbose:bool) -> string {
                return switch state {
                    case LoadState.Loading -> "loading"
                    case LoadState.Success(text) -> text
                    case LoadState.Success(text) if verbose -> "guarded"
                    case LoadState.Failed(reason) -> reason
                }
            }
            """;
        var guardedResult = Analyze(guardedAfter);
        var guardedUnreachable = Assert.Single(guardedResult.Diagnostics,
            d => d.Code == StaticDiagnosticCodes.Unreachable);
        Assert.Contains("LoadState.Success", guardedUnreachable.Message);

        const string partialAfter = """
            union Box {
                Value(v:int)
                Empty
            }
            func f(b:Box) -> int {
                return switch b {
                    case Box.Value(v) -> v
                    case Box.Value(1) -> 1
                    case Box.Empty -> 0
                }
            }
            """;
        var partialResult = Analyze(partialAfter);
        var partialUnreachable = Assert.Single(partialResult.Diagnostics,
            d => d.Code == StaticDiagnosticCodes.Unreachable);
        Assert.Contains("Box.Value", partialUnreachable.Message);

        const string mismatchedGeneric = """
            union LoadState<T> {
                Idle
                Done(value:T)
            }
            func Label(state:LoadState<int>) -> string {
                return switch state {
                    case LoadState<string>.Done(v) -> "wrong"
                    case LoadState.Done(v) -> "done"
                    case LoadState.Idle -> "idle"
                }
            }
            """;
        var mismatchedResult = Analyze(mismatchedGeneric);
        Assert.True(!mismatchedResult.Diagnostics.Any(d => d.Code == StaticDiagnosticCodes.Unreachable),
            Dump(mismatchedResult));
    }

    [Fact]
    public void E1_NullableUnion_RequiresNullBranch_AndRejectsTrailingBranchWhenAllCovered()
    {
        const string missingNull = """
            union State {
                Ready
                Held(value:string)
            }
            func f(s:State?) -> string {
                return switch s {
                    case State.Ready -> "ready"
                    case State.Held(v) -> v
                }
            }
            """;
        var missingResult = Analyze(missingNull);
        var diagnostic = Assert.Single(missingResult.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("null", diagnostic.Message);

        const string complete = """
            union State {
                Ready
                Held(value:string)
            }
            func f(s:State?) -> string {
                return switch s {
                    case State.Ready -> "ready"
                    case State.Held(v) -> v
                    case null -> "null"
                }
            }
            """;
        var completeResult = Analyze(complete);
        Assert.True(!completeResult.Diagnostics.Any(d => d.Code == StaticDiagnosticCodes.NonExhaustive), Dump(completeResult));
        Assert.True(Assert.Single(completeResult.BranchCoverage, c => c.DomainKind == "union-closed").IsExhaustive);

        const string trailingBranch = """
            union State {
                Ready
                Held(value:string)
            }
            func f(s:State) -> string {
                return switch s {
                    case State.Ready -> "ready"
                    case State.Held(v) -> v
                    case State.Ready -> "again"
                }
            }
            """;
        var trailingResult = Analyze(trailingBranch);
        Assert.True(trailingResult.Diagnostics.Any(d => d.Code == StaticDiagnosticCodes.Unreachable), Dump(trailingResult));
    }

    [Fact]
    public void E1_CrossModuleAliases_ResolveNominalUnionAndExhaustiveness()
    {
        const string aSource = """
            union State {
                Ready
                Held(value:string)
            }
            """;
        const string bSource = """
            union State {
                Ready
                Held(value:string)
            }
            """;
        var aModule = ProviderModule("a", "file:///mod/a.old8", aSource);
        var bModule = ProviderModule("b", "file:///mod/b.old8", bSource);
        StaticResolvedModule? Provider(string key, string? _) => key switch
        {
            "./a.old8" => aModule,
            "./b.old8" => bModule,
            "a" => aModule,
            "b" => bModule,
            _ => null
        };

        const string source = """
            import "./a.old8" as A
            import "./b.old8" as B
            import { State as AState } from "./a.old8"
            func DescribeA(s:AState) -> string {
                return switch s {
                    case A.State.Ready -> "ready"
                    case A.State.Held(v) -> v
                }
            }
            func DescribeAlias(s:AState) -> string {
                return switch s {
                    case AState.Ready -> "ready"
                    case AState.Held(v) -> v
                }
            }
            func WrongModulePattern(s:AState) -> string {
                return switch s {
                    case B.State.Ready -> "ready"
                    case B.State.Held(v) -> v
                }
            }
            """;
        var result = Analyze(source, Provider);
        var nonExhaustive = Assert.Single(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("State.Ready", nonExhaustive.Message);
        Assert.Contains("State.Held", nonExhaustive.Message);
        var unionCoverage = result.BranchCoverage.Where(c => c.DomainKind == "union-closed").ToList();
        Assert.Equal(3, unionCoverage.Count);
        Assert.Equal(2, unionCoverage.Count(c => c.IsExhaustive));
        Assert.Single(unionCoverage, c => !c.IsExhaustive);
    }
}
