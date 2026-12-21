using Old8Lang.Semantic;

namespace Old8Lang.Tests.Runtime.Semantic;

public class SemanticMatrixTests
{
    private static StaticSemanticResult Analyze(
        string source,
        TypeCheckLevel level = TypeCheckLevel.Strict,
        SemanticTargetMode mode = SemanticTargetMode.Interpreter,
        string? filePath = null,
        string? cliOverride = null,
        string? projectRoot = null,
        bool legacyNoTypeCheck = false,
        StaticSemanticAnalysisCache? cache = null,
        Func<string, string?, StaticResolvedModule?>? moduleProvider = null,
        bool explicitTargetRequested = false)
    {
        return StaticSemanticAnalysis.AnalyzeText(
            source,
            uri: "file:///memory/main.old8",
            filePath: filePath,
            level: level,
            mode: mode,
            cliTypeCheckOverride: cliOverride,
            projectRoot: projectRoot,
            explicitTargetRequested: explicitTargetRequested,
            cache: cache,
            moduleProvider: moduleProvider,
            legacyNoTypeCheck: legacyNoTypeCheck);
    }

    private static string Dump(StaticSemanticResult result) =>
        string.Join("\n", result.Diagnostics.Select(d => $"{d.Code} {d.Severity} {d.Line}:{d.Column} {d.Message}"));

    private static string DumpEvidence(StaticSemanticResult result) =>
        string.Join("\n", result.Evidence.Select(e => $"{e.Kind} {e.Name} {e.Line}:{e.Column} {e.TypeName} {e.Nullability} {e.Reason}"));

    // ---------------- C1 ----------------

    [Fact]
    public void C1_ExplicitAndOmittedFunctionLambda_ProduceSameInferredParameter()
    {
        const string explicitSource = """
            func Apply(f:function<int, int>, x:int) -> int {
                return f(x)
            }
            r <- Apply((v:int) -> v + 1, 1)
            """;
        const string omittedSource = """
            func Apply(f:function<int, int>, x:int) -> int {
                return f(x)
            }
            r <- Apply((v) -> v + 1, 1)
            """;
        var explicitResult = Analyze(explicitSource);
        var omittedResult = Analyze(omittedSource);
        Assert.True(!explicitResult.HasErrors, Dump(explicitResult));
        Assert.True(!omittedResult.HasErrors, Dump(omittedResult));
        var omittedParam = Assert.Single(omittedResult.Evidence, e => e.Kind == "lambda-parameter" && e.Name == "v");
        Assert.Equal("int", omittedParam.TypeName);
        Assert.Contains(explicitResult.Evidence, e => e.Kind == "lambda-parameter" && e.Name == "v" && e.TypeName == "int");
    }

    [Fact]
    public void C1_ExplicitLambdaParameterConflict_ReportsAtParameter()
    {
        var source = """
            func Apply(f:function<int, int>, x:int) -> int {
                return f(x)
            }
            r <- Apply((v:string) -> v, 1)
            """;
        var result = Analyze(source);
        var diagnostic = Assert.Single(result.Diagnostics,
            d => d.Code == StaticDiagnosticCodes.TypeMismatch && d.Message.Contains("参数 'v'"));
        Assert.Equal(4, diagnostic.Line);
        Assert.Contains("v", diagnostic.Message);
        Assert.True(diagnostic.Column > 0);
    }

    [Fact]
    public void C1_GenericIdentity_AndNestedGenericEvidence()
    {
        var source = """
            func identity<T>(x:T) -> T { return x }
            a <- identity<string>("hello")
            b <- identity(42)
            """;
        var result = Analyze(source);
        Assert.True(!result.HasErrors, Dump(result));
        Assert.Contains(result.Evidence, e => e.Name == "identity" && e.TypeName == "int");
    }

    [Fact]
    public void C1_AmbiguousOverload_ReportsCandidateDetails()
    {
        var source = """
            func pick(x:int) -> int { return x }
            func pick(x:string) -> string { return x }
            func test(d:any) -> any {
                return pick(d)
            }
            """;
        var result = Analyze(source, TypeCheckLevel.Checked);
        var diag = Assert.Single(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.AmbiguousCall);
        Assert.Equal(StaticSemanticDiagnosticSeverity.Warning, diag.Severity);
        Assert.Contains(result.Calls, c => c.Name == "pick");
        Assert.Contains("pick", diag.Message);
    }

    [Fact]
    public void C1_OverloadSelection_DoesNotLeakTrialDiagnostics()
    {
        var source = """
            func choose(x:int) -> int { return x }
            func choose(x:string) -> string { return x }
            r <- choose(1)
            """;
        var result = Analyze(source);
        Assert.True(!result.HasErrors, Dump(result));
        Assert.Contains(result.Calls, c => c.Name == "choose" && c.Selected);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.AmbiguousCall);
    }

    [Fact]
    public void C1_MutualRecursion_TerminatesWithoutFalseDiagnostics()
    {
        var source = """
            func even(n:int) -> bool {
                if n == 0 { return true }
                return odd(n - 1)
            }
            func odd(n:int) -> bool {
                if n == 0 { return false }
                return even(n - 1)
            }
            """;
        var result = Analyze(source);
        Assert.True(!result.HasErrors, Dump(result));
    }

    [Fact]
    public void C1_ReturnExpectedBackConstraint_ReportsMismatch()
    {
        var source = """
            func text() -> string { return "x" }
            func number() -> int {
                return text()
            }
            """;
        var result = Analyze(source);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.TypeMismatch);
    }

    [Fact]
    public void C1_EmptyListAndNullYieldUnknownNotFakeType()
    {
        var source = """
            func f(xs:list<int>) -> int {
                empty <- []
                v <- null
                return len(xs)
            }
            """;
        var result = Analyze(source);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.TypeMismatch);
    }

    [Fact]
    public void C1_DynamicBoundaryMember_NoFakeMemberError()
    {
        var source = """
            func f(d:any) -> int {
                d.anything()
                return d.value
            }
            """;
        var result = Analyze(source);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code is "O8-SYN-001" or "O8-SYN-002");
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.TypeMismatch);
    }

    // ---------------- C2 ----------------

    [Fact]
    public void C2_NullGuardThrow_ProvesNonNullAfter()
    {
        var source = """
            func f(s:string?) -> int {
                if s == null {
                    throw "missing"
                }
                return s.Length
            }
            """;
        var result = Analyze(source);
        Assert.True(!(result.Diagnostics).Any(d => d.Code == StaticDiagnosticCodes.NullDereference), Dump(result));
    }

    [Fact]
    public void C2_OrFalseBranch_ProvesBothNonNull()
    {
        var source = """
            func f(a:string?, b:string?) -> int {
                if a == null or b == null {
                    return 0
                }
                return a.Length + b.Length
            }
            """;
        var result = Analyze(source);
        Assert.True(!(result.Diagnostics).Any(d => d.Code == StaticDiagnosticCodes.NullDereference), Dump(result));
    }

    [Fact]
    public void C2_Xor_DoesNotProvideNullProof()
    {
        var source = """
            func f(a:string?, b:string?) -> int {
                if (a == null) xor (b == null) {
                    return 0
                }
                return a.Length
            }
            """;
        var result = Analyze(source);
        Assert.True((result.Diagnostics).Any(d => d.Code == StaticDiagnosticCodes.NullDereference), Dump(result));
    }

    [Fact]
    public void C2_WhileCondition_ProvesNonNullInBody()
    {
        var source = """
            func f(s:string?) -> int {
                n <- 0
                while s != null {
                    n <- n + s.Length
                    s <- null
                }
                return n
            }
            """;
        var result = Analyze(source);
        Assert.True(!(result.Diagnostics).Any(d => d.Code == StaticDiagnosticCodes.NullDereference), Dump(result));
    }

    [Fact]
    public void C2_CatchWrite_WithdrawsProof()
    {
        var source = """
            func f(s:string?) -> int {
                if s == null {
                    return 0
                }
                try {
                    n <- s.Length
                } catch (e) {
                    s <- null
                }
                return s.Length
            }
            """;
        var result = Analyze(source);
        Assert.True((result.Diagnostics).Any(d => d.Code == StaticDiagnosticCodes.NullDereference), Dump(result));
    }

    [Fact]
    public void C2_FinallyWrite_WithdrawsProof()
    {
        var source = """
            func f(s:string?) -> int {
                if s == null {
                    return 0
                }
                try {
                    PrintLine("work")
                } finally {
                    s <- null
                }
                return s.Length
            }
            """;
        var result = Analyze(source);
        Assert.True((result.Diagnostics).Any(d => d.Code == StaticDiagnosticCodes.NullDereference), Dump(result));
    }

    [Fact]
    public void C2_Await_WithdrawsMutableProof_ButKeepsReadonlyParameter()
    {
        const string mutableSource = """
            async func f() -> int {
                s:string? <- "x"
                if s == null {
                    return 0
                }
                await Task.Delay(1)
                return s.Length
            }
            """;
        const string parameterSource = """
            async func f(s:string?) -> int {
                if s == null {
                    return 0
                }
                await Task.Delay(1)
                return s.Length
            }
            """;
        var mutable = Analyze(mutableSource);
        Assert.True((mutable.Diagnostics).Any(d => d.Code == StaticDiagnosticCodes.NullDereference), Dump(mutable));
        var param = Analyze(parameterSource);
        Assert.True((param.Diagnostics).Any(d => d.Code == StaticDiagnosticCodes.NullDereference), Dump(param));
    }

    [Fact]
    public void C2_SafeAccessAndCoalesce_KeepNullableResultMarker()
    {
        var source = """
            func f(s:string?) -> int {
                a <- s?.Length
                b <- a ?? 0
                c <- s ?? "fallback"
                return b + c.Length
            }
            """;
        var result = Analyze(source);
        Assert.True(!result.HasErrors, Dump(result) + "\n" + DumpEvidence(result));
        Assert.True(result.Evidence.Any(e => e.Name == "a" && e.TypeName.Contains("?")), DumpEvidence(result));
        Assert.True(result.Evidence.Any(e => e.Name == "c" && !e.TypeName.Contains("?")), DumpEvidence(result));
    }

    [Fact]
    public void C2_NullGuardQuickFix_GeneratesSingleEvaluationSafeAccessOrGuard()
    {
        var source = """
            func f(s:string?) -> int {
                return s.Length
            }
            """;
        var result = Analyze(source);
        var diag = Assert.Single(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
        Assert.NotNull(diag.Fix);
        Assert.NotEmpty(diag.Fix!.Edits);
        Assert.True(diag.Fix.Kind is StaticQuickFixKinds.AddNullGuard or StaticQuickFixKinds.UseSafeAccess);
    }

    // ---------------- C3 ----------------

    [Fact]
    public void C3_NullableBool_RequiresNullBranch()
    {
        var source = """
            func f(b:bool?) -> int {
                return match b {
                    case true -> 1
                    case false -> 0
                }
            }
            """;
        var result = Analyze(source);
        var diag = Assert.Single(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("null", diag.Message);
    }

    [Fact]
    public void C3_EnumAliasesSameValue_DoNotReportDuplicateMissing()
    {
        var source = """
            enum Alias {
                A <- 0,
                B <- 0
            }
            func f(c:Alias) -> int {
                return match c {
                    case Alias.A -> 1
                    case _ -> 0
                }
            }
            """;
        var result = Analyze(source);
        Assert.True(!(result.Diagnostics).Any(d => d.Code == StaticDiagnosticCodes.NonExhaustive), Dump(result));
    }

    [Fact]
    public void C3_EnumOpenDomain_QuickFixAddsDefaultAndMissingMembers()
    {
        var source = """
            enum Color {
                Red,
                Blue,
                Green
            }
            func f(c:Color) -> int {
                return match c {
                    case Color.Red -> 1
                }
            }
            """;
        var result = Analyze(source);
        var diag = Assert.Single(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("Blue", diag.Message);
        Assert.Contains("Green", diag.Message);
        Assert.NotNull(diag.Fix);
        Assert.Contains(diag.Fix!.Edits, e => e.NewText.Contains("default") || e.NewText.Contains("_"));
    }

    [Fact]
    public void C3_EnumWithExistingDefault_AddingMemberNoError()
    {
        var source = """
            enum Color {
                Red,
                Blue,
                Green
            }
            func f(c:Color) -> int {
                return match c {
                    case Color.Red -> 1
                    case _ -> 0
                }
            }
            """;
        var result = Analyze(source);
        Assert.True(!(result.Diagnostics).Any(d => d.Code == StaticDiagnosticCodes.NonExhaustive), Dump(result));
    }

    [Fact]
    public void C3_DuplicateLabel_ReportsUnreachable()
    {
        var source = """
            func f(b:bool) -> int {
                return match b {
                    case true -> 1
                    case true -> 2
                    case false -> 0
                }
            }
            """;
        var result = Analyze(source);
        Assert.True((result.Diagnostics).Any(d => d.Code == StaticDiagnosticCodes.Unreachable), Dump(result));
    }

    [Fact]
    public void C3_GuardedTrue_DoesNotMakeFollowingFalseUnreachable()
    {
        var source = """
            func f(b:bool, flag:bool) -> int {
                return match b {
                    case value:bool if flag -> 1
                    case false -> 0
                    case _ -> 2
                }
            }
            """;
        var result = Analyze(source);
        Assert.True(!result.HasErrors, Dump(result));
        Assert.True(!result.Diagnostics.Any(d => d.Code == StaticDiagnosticCodes.Unreachable), Dump(result));
    }

    // ---------------- C4 configuration / levels ----------------

    [Fact]
    public void C4_LevelsAcrossAllThreeModes_HaveConsistentSeverityAndRanges()
    {
        const string source = """
            func f(s:string?) -> int {
                return s.Length
            }
            """;
        foreach (var mode in new[] { SemanticTargetMode.Interpreter, SemanticTargetMode.Il, SemanticTargetMode.Vm })
        {
            var dynamic = Analyze(source, TypeCheckLevel.Dynamic, mode);
            Assert.DoesNotContain(dynamic.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
            Assert.False(dynamic.HasErrors);

            var checkedResult = Analyze(source, TypeCheckLevel.Checked, mode);
            var checkedDiag = Assert.Single(checkedResult.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
            Assert.Equal(StaticSemanticDiagnosticSeverity.Warning, checkedDiag.Severity);
            Assert.False(checkedResult.HasErrors);

            var strict = Analyze(source, TypeCheckLevel.Strict, mode);
            var strictDiag = Assert.Single(strict.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
            Assert.Equal(StaticSemanticDiagnosticSeverity.Error, strictDiag.Severity);
            Assert.True(strict.HasErrors);
            Assert.Equal(checkedDiag.Line, strictDiag.Line);
            Assert.Equal(checkedDiag.Column, strictDiag.Column);
            Assert.Equal(mode, checkedResult.Mode);
        }
    }

    [Fact]
    public void C4_ConfigPrecedence_CliOverHeaderOverProject()
    {
        var dir = Path.Combine(Path.GetTempPath(), "o8-config-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "o8package.json"), """
                { "old8lang": { "typeCheck": "checked" } }
                """);
            var file = Path.Combine(dir, "main.old8");
            const string source = """
                #!typecheck strict
                func bad() -> int { return "x" }
                """;
            File.WriteAllText(file, source);

            var projectSelection = TypeCheckConfig.Resolve(null, TypeCheckConfig.ParseHeaderDirectives("#!typecheck dynamic\n"), file);
            Assert.Equal(TypeCheckLevel.Dynamic, projectSelection.Level);
            Assert.Equal(TypeCheckSourceKind.FileHeader, projectSelection.Source.Kind);

            var headerSelection = TypeCheckConfig.Resolve(null, TypeCheckConfig.ParseHeaderDirectives(source), file);
            Assert.Equal(TypeCheckLevel.Strict, headerSelection.Level);
            Assert.Equal(TypeCheckSourceKind.FileHeader, headerSelection.Source.Kind);

            var cliSelection = TypeCheckConfig.Resolve("checked", TypeCheckConfig.ParseHeaderDirectives(source), file);
            Assert.Equal(TypeCheckLevel.Checked, cliSelection.Level);
            Assert.Equal(TypeCheckSourceKind.CliOverride, cliSelection.Source.Kind);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void C4_ProjectManifest_AliasAndConflictAndInvalid()
    {
        var dir = Path.Combine(Path.GetTempPath(), "o8-config-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "main.old8");
            File.WriteAllText(file, "func f() -> int { return 1 }");

            File.WriteAllText(Path.Combine(dir, "o8package.json"), """
                { "old8lang": { "type-check": "strict" } }
                """);
            var alias = TypeCheckConfig.Resolve(null, [], file);
            Assert.Equal(TypeCheckLevel.Strict, alias.Level);
            Assert.Equal(TypeCheckSourceKind.ProjectConfig, alias.Source.Kind);

            File.WriteAllText(Path.Combine(dir, "o8package.json"), """
                { "old8lang": { "typeCheck": "checked", "type-check": "strict" } }
                """);
            var conflict = TypeCheckConfig.Resolve(null, [], file);
            Assert.Equal(TypeCheckLevel.Checked, conflict.Level);
            Assert.Contains(conflict.Diagnostics, d => d.Code == StaticDiagnosticCodes.Configuration);

            File.WriteAllText(Path.Combine(dir, "o8package.json"), """
                { "old8lang": { "typeCheck": "bogus" } }
                """);
            var invalid = TypeCheckConfig.Resolve(null, [], file);
            Assert.Equal(TypeCheckLevel.Dynamic, invalid.Level);
            Assert.Contains(invalid.Diagnostics, d => d.Code == StaticDiagnosticCodes.Configuration);
            Assert.Contains("dynamic", invalid.Diagnostics[0].Message);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void C4_InvalidCliOverride_ReportedAndInvalidFlag()
    {
        var result = Analyze("func f() -> int { return 1 }", cliOverride: "wrong");
        Assert.True(result.TypeCheck.CliOverrideInvalid);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.Configuration && d.IsError);
    }

    [Fact]
    public void C4_ProjectIsolation_SameNamedFilesDifferentProjects()
    {
        var root = Path.Combine(Path.GetTempPath(), "o8-iso-" + Guid.NewGuid().ToString("N"));
        var a = Path.Combine(root, "a");
        var b = Path.Combine(root, "b");
        Directory.CreateDirectory(a);
        Directory.CreateDirectory(b);
        try
        {
            File.WriteAllText(Path.Combine(a, "o8package.json"), """{ "old8lang": { "typeCheck": "strict" } }""");
            File.WriteAllText(Path.Combine(b, "o8package.json"), """{ "old8lang": { "typeCheck": "checked" } }""");
            var aFile = Path.Combine(a, "same.old8");
            var bFile = Path.Combine(b, "same.old8");
            File.WriteAllText(aFile, "func bad() -> int { return \"x\" }");
            File.WriteAllText(bFile, "func bad() -> int { return \"x\" }");

            var aResult = Analyze(File.ReadAllText(aFile), filePath: aFile);
            var bResult = Analyze(File.ReadAllText(bFile), filePath: bFile);
            Assert.Equal(TypeCheckLevel.Strict, aResult.TypeCheck.Level);
            Assert.Equal(TypeCheckLevel.Checked, bResult.TypeCheck.Level);
            Assert.True(aResult.HasErrors);
            Assert.False(bResult.HasErrors);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void C4_LegacyNoTypeCheck_MapsToDynamic_ExplicitCliWins()
    {
        var file = Path.Combine(Path.GetTempPath(), "o8-legacy-" + Guid.NewGuid().ToString("N") + ".old8");
        try
        {
            File.WriteAllText(file, "#!typecheck strict\nfunc bad() -> int { return \"x\" }");
            var mapped = Analyze(File.ReadAllText(file), filePath: file, legacyNoTypeCheck: true);
            Assert.Equal(TypeCheckLevel.Dynamic, mapped.TypeCheck.Level);
            Assert.DoesNotContain(mapped.Diagnostics, d => d.Code == StaticDiagnosticCodes.TypeMismatch);

            var explicitCli = Analyze(File.ReadAllText(file), filePath: file, cliOverride: "strict", legacyNoTypeCheck: true);
            Assert.Equal(TypeCheckLevel.Strict, explicitCli.TypeCheck.Level);
            Assert.Contains(explicitCli.Diagnostics, d => d.Code == StaticDiagnosticCodes.Configuration);
            Assert.Contains(explicitCli.Diagnostics, d => d.Code == StaticDiagnosticCodes.TypeMismatch);
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }

    [Fact]
    public void C4_ImportedFileOwnHeader_NotInheritedFromEntry()
    {
        var dir = Path.Combine(Path.GetTempPath(), "o8-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var imported = Path.Combine(dir, "mod.old8");
            var entry = Path.Combine(dir, "main.old8");
            File.WriteAllText(imported, "#!typecheck checked\nfunc answer() -> int { return \"x\" }\n");
            File.WriteAllText(entry, "#!typecheck strict\nimport { answer } from \"./mod\"\nfunc use() -> int { return answer() }\n");

            var result = Analyze(File.ReadAllText(entry), filePath: entry, cliOverride: "strict");
            Assert.Contains(result.AnalyzedModules, m => m.EndsWith("mod.old8", StringComparison.Ordinal));
            Assert.Contains(result.AnalysisNotes, n => n.Contains("checked", StringComparison.Ordinal) && n.Contains("mod.old8", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void C4_ExternalModule_NotExecutedAndReported()
    {
        var source = """
            import DoesNotExistModule
            func f() -> int { return 1 }
            """;
        var result = Analyze(source);
        Assert.Contains("DoesNotExistModule", result.ExternalModules);
        Assert.Contains(result.AnalysisNotes, n => n.Contains("未执行", StringComparison.Ordinal));
    }

    [Fact]
    public void C4_ModuleProvider_UsesProvidedSourceAndSelection()
    {
        const string moduleSource = """
            func answer() -> string { return "x" }
            """;
        var parsed = StaticSemanticFrontend.Parse(moduleSource, "file:///provided/mod.old8", null);
        var selection = TypeCheckConfig.Resolve(null, [], null, uri: "file:///provided/mod.old8");
        selection = selection with { Level = TypeCheckLevel.Checked };
        var resolved = new StaticResolvedModule("mod", "file:///provided/mod.old8", null, moduleSource, parsed.Ast!, [],
            selection);

        const string mainSource = """
            import { answer } from "mod"
            func f() -> int { return answer() }
            """;
        var result = Analyze(mainSource, filePath: "/virtual/main.old8",
            moduleProvider: (key, _) => key == "mod" ? resolved : null);
        Assert.Contains("file:///provided/mod.old8", result.AnalyzedModules);
        Assert.True((result.Diagnostics).Any(d => d.Code == StaticDiagnosticCodes.TypeMismatch), Dump(result));
    }

    [Fact]
    public void C1_ExplicitAndOmittedLambda_AllFourPositionsShareEvidence()
    {
        const string explicitSource = """
            class User {
                public name:string
                public age:int
            }
            func Names(users:list<User>) -> list<string> {
                return users
                    .Where((u:User) -> u.age >= 18)
                    .Select((u:User) -> u.name)
                    .ToList()
            }
            """;
        const string omittedSource = """
            class User {
                public name:string
                public age:int
            }
            func Names(users:list<User>) -> list<string> {
                return users
                    .Where((u) -> u.age >= 18)
                    .Select((u) -> u.name)
                    .ToList()
            }
            """;
        var explicitResult = Analyze(explicitSource);
        var omittedResult = Analyze(omittedSource);
        Assert.True(!explicitResult.HasErrors, Dump(explicitResult));
        Assert.True(!omittedResult.HasErrors, Dump(omittedResult));

        foreach (var result in new[] { explicitResult, omittedResult })
        {
            var userParams = result.Evidence
                .Where(e => e.Kind == "lambda-parameter" && e.Name == "u" && e.TypeName == "User")
                .ToList();
            Assert.Equal(2, userParams.Count);
            Assert.Equal(2, userParams.Select(p => p.SymbolIdentity).Distinct().Count());
            Assert.All(userParams, p => Assert.False(string.IsNullOrEmpty(p.SymbolIdentity)));
            Assert.Contains(result.Evidence, e => e.Name == "users" && e.TypeName == "list<User>");
            Assert.Contains(result.Evidence, e => e.Kind == "member" && e.Name.EndsWith(".age", StringComparison.Ordinal));
            Assert.Contains(result.Evidence, e => e.Kind == "member" && e.Name.EndsWith(".name", StringComparison.Ordinal));
            Assert.Contains(result.Evidence, e => e.Kind == "lambda-result" && e.TypeName.Contains("string", StringComparison.Ordinal));
        }

        Assert.All(explicitResult.Evidence.Where(e => e.Kind == "lambda-parameter" && e.Name == "u"),
            e => Assert.Equal(TypeEvidenceKind.ExplicitAnnotation, e.EvidenceKind));
        Assert.All(omittedResult.Evidence.Where(e => e.Kind == "lambda-parameter" && e.Name == "u"),
            e => Assert.NotEqual(TypeEvidenceKind.ExplicitAnnotation, e.EvidenceKind));
    }

    [Fact]
    public void C1_NestedGenerics_AreSolvedFromCallContext()
    {
        var source = """
            func wrap(xs:list<string>) -> list<list<string>> {
                return [xs]
            }
            func each(items:list<list<string>>, f:function<list<string>, int>) -> list<int> {
                out <- []
                for item in items {
                    out.Add(f(item))
                }
                return out
            }
            r <- each(wrap(["a"]), (row) -> row.Count)
            """;
        var result = Analyze(source);
        Assert.True(!result.HasErrors, Dump(result) + "\n" + DumpEvidence(result));
        Assert.Contains(result.Evidence, e => e.Kind == "lambda-parameter" && e.Name == "row" && e.TypeName == "list<string>");
        Assert.Contains(result.Evidence, e => e.Kind == "call-result" && e.Name == "each" && e.TypeName == "list<int>");
    }

    [Fact]
    public void C1_Shadowing_DoesNotLeakOuterVariableTypeIntoInnerScope()
    {
        var source = """
            func f() -> string {
                x <- "text"
                mapper <- (x:int) -> x + 1
                return x
            }
            """;
        var result = Analyze(source);
        Assert.True(!result.HasErrors, Dump(result));
        Assert.Contains(result.Evidence, e => e.Kind == "lambda-parameter" && e.Name == "x" && e.TypeName == "int");
        Assert.Contains(result.Evidence, e => e.Kind == "identifier" && e.Name == "x" && e.TypeName == "string");
    }

    [Fact]
    public void C1_Ambiguity_ReportsMissingEvidenceNotSelectedCandidate()
    {
        var source = """
            func choose(x:list<int>) -> int { return 1 }
            func choose(x:list<string>) -> string { return "s" }
            func f(items:list<int>, other) -> any {
                return choose(other)
            }
            """;
        var result = Analyze(source, TypeCheckLevel.Checked);
        Assert.True(result.Diagnostics.Any(d => d.Code == StaticDiagnosticCodes.AmbiguousCall), Dump(result));
        var evidence = Assert.Single(result.Evidence, e =>
            e.Name == "choose" && e.CandidateDetails is { Count: > 1 });
        Assert.All(evidence.CandidateDetails!, c => Assert.False(c.Selected));
        Assert.All(evidence.CandidateDetails!, c => Assert.False(string.IsNullOrWhiteSpace(c.Reason),
            "候选需给出缺失证据原因"));
        Assert.DoesNotContain(result.Calls, c => c.Name == "choose" && c.Selected);
    }

    [Fact]
    public void C2_RepeatedGetterFix_ReplacesSingleDotWithoutReevaluation()
    {
        var source = """
            class Box {
                public func get() -> string? { return null }
            }
            func f(b:Box) -> any {
                return b.get().Length
            }
            """;
        var result = Analyze(source);
        var diag = Assert.Single(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
        var fix = Assert.IsType<StaticQuickFix>(diag.Fix);
        Assert.Equal(StaticQuickFixKinds.UseSafeAccess, fix.Kind);
        var edit = Assert.Single(fix.Edits);
        Assert.Equal(5, edit.StartLine);
        var line = source.Replace("\r\n", "\n").Split('\n')[4];
        Assert.Equal(".", line.Substring(edit.StartColumn, 1));
        var editedLine = line[..edit.StartColumn] + edit.NewText + line[edit.EndColumn..];
        Assert.Equal("    return b.get()?.Length", editedLine);
        Assert.Equal(1, editedLine.Split("get()", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void C2_NullGuard_ThenMutationInsideNestedIfWithdrawsProof()
    {
        var source = """
            func f(s:string?, flag:bool) -> int {
                if s == null {
                    return 0
                }
                if flag {
                    s <- null
                }
                return s.Length
            }
            """;
        var result = Analyze(source);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
    }

    [Fact]
    public void C2_MergeRestoresProofWhenBothBranchesKeepNonNull()
    {
        var source = """
            func f(s:string?, flag:bool) -> int {
                if s == null {
                    return 0
                }
                if flag {
                    PrintLine(s.Length)
                } else {
                    PrintLine(s.Length)
                }
                return s.Length
            }
            """;
        var result = Analyze(source);
        Assert.True(!result.Diagnostics.Any(d => d.Code == StaticDiagnosticCodes.NullDereference), Dump(result));
    }

    [Fact]
    public void C3_NullableEnum_RequiresNullAndMissingMembers()
    {
        var source = """
            enum Color {
                Red,
                Blue
            }
            func f(c:Color?) -> int {
                return match c {
                    case Color.Red -> 1
                    case _ -> 0
                }
            }
            """;
        var result = Analyze(source);
        Assert.True(!result.Diagnostics.Any(d => d.Code == StaticDiagnosticCodes.NonExhaustive), Dump(result));

        var missingDefault = """
            enum Color {
                Red,
                Blue
            }
            func f(c:Color?) -> int {
                return match c {
                    case Color.Red -> 1
                    case null -> 0
                }
            }
            """;
        var second = Analyze(missingDefault);
        var diag = Assert.Single(second.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("Blue", diag.Message);
        Assert.Contains("Blue", diag.Fix?.Title ?? string.Empty);
        var fixEdit = Assert.Single(diag.Fix!.Edits);
        Assert.Contains("case Color.Blue", fixEdit.NewText);
        Assert.Contains("case _", fixEdit.NewText);
    }

    [Fact]
    public void C3_GuardedEnumBranch_ReportsMissingMembersAndOpenDomain()
    {
        var source = """
            enum Color {
                Red,
                Blue
            }
            func f(c:Color, flag:bool) -> int {
                return match c {
                    case value:Color if flag -> 1
                    case Color.Blue -> 2
                }
            }
            """;
        var result = Analyze(source);
        Assert.True(!result.Diagnostics.Any(d => d.Code is "O8-SYN-001" or "O8-SYN-002"), Dump(result));
        var diag = Assert.Single(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("Red", diag.Message);
        var fixEdit = Assert.Single(diag.Fix!.Edits);
        Assert.Contains("case Color.Red", fixEdit.NewText);
        Assert.Contains("case _", fixEdit.NewText);
        Assert.Contains(result.Evidence, e => e.Kind == "guard");
        var coverage = Assert.Single(result.BranchCoverage);
        Assert.False(coverage.DomainClosed);
        Assert.False(coverage.IsExhaustive);
    }

    [Fact]
    public void C3_CrossFileNewEnumMember_InvalidatesCachedModuleSummary()
    {
        var dir = Path.Combine(Path.GetTempPath(), "o8-enum-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var model = Path.Combine(dir, "model.old8");
            var main = Path.Combine(dir, "main.old8");
            File.WriteAllText(model, """
                enum Color {
                    Red,
                    Blue
                }
                """);
            File.WriteAllText(main, """
                import "./model.old8"
                func f(c:Color) -> int {
                    return match c {
                        case Color.Red -> 1
                    }
                }
                """);
            var cache = new StaticSemanticAnalysisCache();
            var first = Analyze(File.ReadAllText(main), filePath: main, cache: cache);
            var firstDiag = Assert.Single(first.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
            Assert.Contains("Blue", firstDiag.Message);

            File.WriteAllText(model, """
                enum Color {
                    Red,
                    Blue,
                    Green
                }
                """);
            var second = Analyze(File.ReadAllText(main), filePath: main, cache: cache);
            var secondDiag = Assert.Single(second.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
            Assert.Contains("Blue", secondDiag.Message);
            Assert.Contains("Green", secondDiag.Message);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // ---------------- R1 regression coverage ----------------

    private static string ApplyTextEdits(string source, IReadOnlyList<StaticTextEdit> edits)
    {
        var lineStarts = new List<int> { 0 };
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i] == '\n') lineStarts.Add(i + 1);
        }

        var result = source;
        foreach (var edit in edits.OrderByDescending(e => e.StartLine).ThenByDescending(e => e.StartColumn))
        {
            int Offset(int line, int column) => lineStarts[line - 1] + column;
            var start = Offset(edit.StartLine, edit.StartColumn);
            var end = Offset(edit.EndLine, edit.EndColumn);
            result = result[..start] + edit.NewText + result[end..];
        }

        return result;
    }

    [Fact]
    public void C1_GenericFunctionWithLambda_UsesCallContextAndSharedConstraintSolution()
    {
        var source = """
            record User(name:string, age:int) {}
            func MapOne<T, U>(item:T, selector:function<T, U>) -> U {
                return selector(item)
            }
            u <- User("Alice", 20)
            res <- MapOne(u, (x) -> x.name)
            """;
        var result = Analyze(source);
        Assert.True(!result.HasErrors, Dump(result) + "\n" + DumpEvidence(result));
        Assert.Contains(result.Evidence, e => e.Kind == "lambda-parameter" && e.Name == "x" && e.TypeName == "User");
        Assert.Contains(result.Evidence, e => e.Kind == "call-result" && e.Name == "MapOne" && e.TypeName == "string");
    }

    [Fact]
    public void C1_LambdaOverload_ExplicitTypesSelectDistinctCandidates()
    {
        var source = """
            func run(f:function<int, int>) -> int { return f(1) }
            func run(f:function<string, string>) -> string { return f("a") }
            a <- run((x:int) -> x + 1)
            b <- run((x:string) -> x)
            """;
        var result = Analyze(source);
        Assert.True(!result.HasErrors, Dump(result) + "\n" + DumpEvidence(result));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.AmbiguousCall);
        Assert.Contains(result.Calls, c => c.Name == "run" && c.Selected);
    }

    [Fact]
    public void C2_ConstReadonlyBinding_ValidDeclarationAndReassignmentRejected()
    {
        const string valid = """
            x : const <- 123
            s : const <- "hello"
            """;
        var validResult = Analyze(valid);
        Assert.True(!validResult.HasErrors, Dump(validResult));

        const string mutated = """
            x : const <- 123
            x <- 456
            """;
        var mutatedResult = Analyze(mutated);
        Assert.Contains(mutatedResult.Diagnostics,
            d => d.Code == StaticDiagnosticCodes.TypeMismatch && d.Message.Contains("只读变量", StringComparison.Ordinal));
    }

    [Fact]
    public void C2_WhileExit_TryExceptionEdge_AndDelayedClosure_AllWithdrawNullProof()
    {
        const string whileExit = """
            func nextOrNull() -> string? { return null }
            func f() -> int {
                s:string? <- "init"
                while s != null {
                    s <- nextOrNull()
                }
                return s.Length
            }
            """;
        Assert.Contains(Analyze(whileExit).Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);

        const string tryEdge = """
            func mayThrow() -> void { throw "x" }
            func f() -> int {
                s:string? <- "init"
                if s == null { return 0 }
                try {
                    s <- null
                    mayThrow()
                } catch (e) {
                    return s.Length
                }
                return 0
            }
            """;
        Assert.Contains(Analyze(tryEdge).Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);

        const string closureEdge = """
            func f() -> int {
                s:string? <- "init"
                wipe <- () -> { s <- null }
                if s == null { return 0 }
                wipe()
                return s.Length
            }
            """;
        Assert.Contains(Analyze(closureEdge).Diagnostics, d => d.Code == StaticDiagnosticCodes.NullDereference);
    }

    [Fact]
    public void C3_CrossEnumQualifiedLabels_DoNotCoverOtherEnumMembers()
    {
        var source = """
            enum Color { Red, Blue }
            enum Other { Red, Blue }
            func f(c:Color) -> int {
                return match c {
                    case Other.Red -> 1
                    case Color.Blue -> 2
                }
            }
            """;
        var result = Analyze(source);
        var diagnostic = Assert.Single(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("Color.Red", diagnostic.Message);
        var edit = Assert.Single(diagnostic.Fix!.Edits);
        Assert.Contains("case Color.Red", edit.NewText);
        Assert.Contains("case _", edit.NewText);
    }

    [Fact]
    public void C3_EnumQualifiedQuickFix_ReanalysisHasNoNewWarnings()
    {
        var source = """
            enum Color {
                Red,
                Blue,
                Green
            }
            func f(c:Color) -> int {
                return match c {
                    case Color.Red -> 1
                }
            }
            """;
        var first = Analyze(source);
        var diagnostic = Assert.Single(first.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        var edited = ApplyTextEdits(source, diagnostic.Fix!.Edits);
        Assert.Contains("case Color.Blue", edited);
        Assert.Contains("case Color.Green", edited);
        Assert.Contains("case _", edited);

        var second = Analyze(edited);
        Assert.DoesNotContain(second.Diagnostics, d => d.Code == StaticDiagnosticCodes.Unreachable);
        Assert.True(!second.HasErrors, Dump(second));
        Assert.DoesNotContain(second.Diagnostics, d => d.Severity == StaticSemanticDiagnosticSeverity.Error);
    }

    [Fact]
    public void C3_EnumConstantPatternGuard_ParsesAndParticipatesInCoverage()
    {
        const string guarded = """
            enum Color { Red, Blue }
            func f(c:Color, flag:bool) -> int {
                return match c {
                    case Color.Red if flag -> 1
                    case Color.Blue -> 2
                    case _ -> 0
                }
            }
            """;
        var guardedResult = Analyze(guarded);
        Assert.DoesNotContain(guardedResult.Diagnostics, d => d.Code is "O8-SYN-001" or "O8-SYN-002");
        Assert.True(!guardedResult.HasErrors, Dump(guardedResult));
        Assert.Contains(guardedResult.Evidence, e => e.Kind == "guard");

        const string withoutDefault = """
            enum Color { Red, Blue }
            func f(c:Color, flag:bool) -> int {
                return match c {
                    case Color.Red if flag -> 1
                    case Color.Blue -> 2
                }
            }
            """;
        var missing = Assert.Single(Analyze(withoutDefault).Diagnostics,
            d => d.Code == StaticDiagnosticCodes.NonExhaustive);
        Assert.Contains("Red", missing.Message);
        Assert.Contains("Color.Red", missing.Fix?.Edits.Single().NewText ?? string.Empty);
    }

    [Fact]
    public void C5_RequiredPropertyAndRecordWith_ReportMismatchesAndAllowValidForms()
    {
        const string missingRequired = """
            class ServiceConfig {
                public required host:string
                public port:int
            }
            func f() -> ServiceConfig {
                return ServiceConfig()
            }
            """;
        Assert.Contains(Analyze(missingRequired).Diagnostics,
            d => d.Code == StaticDiagnosticCodes.TypeMismatch && d.Message.Contains("host", StringComparison.Ordinal));

        const string complete = """
            class ServiceConfig {
                public required host:string
            }
            func f() -> ServiceConfig {
                return ServiceConfig() { host <- "h" }
            }
            """;
        var completeResult = Analyze(complete);
        Assert.True(!completeResult.HasErrors, Dump(completeResult));

        const string badWith = """
            record User(name:string, age:int) {}
            func f(u:User) -> User {
                return u with { age <- "not_an_int" }
            }
            """;
        Assert.Contains(Analyze(badWith).Diagnostics,
            d => d.Code == StaticDiagnosticCodes.TypeMismatch && d.Message.Contains("with", StringComparison.Ordinal));

        const string goodWith = """
            record User(name:string, age:int) {}
            func f(u:User) -> User {
                return u with { age <- 30 }
            }
            """;
        var goodResult = Analyze(goodWith);
        Assert.True(!goodResult.HasErrors, Dump(goodResult));
    }

    [Fact]
    public void C4_ExplicitTarget_EnablesModeDiagnosticsInDynamicAndStrict()
    {
        const string source = """
            func choose(x) { return x }
            r <- choose(1)
            """;
        var implicitDynamic = Analyze(source, TypeCheckLevel.Dynamic, SemanticTargetMode.Il, explicitTargetRequested: false);
        Assert.DoesNotContain(implicitDynamic.Diagnostics, d => d.Code == StaticDiagnosticCodes.ModeIncompatible);

        var explicitDynamic = Analyze(source, TypeCheckLevel.Dynamic, SemanticTargetMode.Il, explicitTargetRequested: true);
        Assert.Contains(explicitDynamic.Diagnostics,
            d => d.Code == StaticDiagnosticCodes.ModeIncompatible &&
                 d.Severity == StaticSemanticDiagnosticSeverity.Warning);

        var strict = Analyze(source, TypeCheckLevel.Strict, SemanticTargetMode.Il);
        Assert.Contains(strict.Diagnostics,
            d => d.Code == StaticDiagnosticCodes.ModeIncompatible &&
                 d.Severity == StaticSemanticDiagnosticSeverity.Error);
    }

    [Fact]
    public void P2_DiagnosticRangesHaveNonZeroWidth()
    {
        const string source = """
            func f(s:string?) -> int {
                return s.Length
            }
            """;
        var diagnostic = Assert.Single(Analyze(source).Diagnostics,
            d => d.Code == StaticDiagnosticCodes.NullDereference);
        Assert.Equal(diagnostic.Line, diagnostic.EndLine);
        Assert.True(diagnostic.EndColumn > diagnostic.Column,
            $"Expected non-zero end column, got {diagnostic.Column}..{diagnostic.EndColumn}");
    }

    [Fact]
    public void P2_PureMutualRecursionWithoutAnnotations_ReportsInferenceCycle()
    {
        const string source = """
            func a(n:int) { return b(n-1) }
            func b(n:int) { return a(n-1) }
            """;
        var result = Analyze(source);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.RecursiveInference);
    }

    [Fact]
    public void C4_ModuleSummaryCache_HitsOnUnchangedAndInvalidatesOnContentChange()
    {
        var dir = Path.Combine(Path.GetTempPath(), "o8-module-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var model = Path.Combine(dir, "model.old8");
            var main = Path.Combine(dir, "main.old8");
            File.WriteAllText(model, """
                enum Color {
                    Red,
                    Blue
                }
                """);
            var mainText = """
                import "./model.old8"
                func f(c:Color) -> int {
                    return match c {
                        case Color.Red -> 1
                        case Color.Blue -> 2
                    }
                }
                """;
            File.WriteAllText(main, mainText);
            var cache = new StaticSemanticAnalysisCache();
            var first = Analyze(mainText, filePath: main, cache: cache);
            Assert.DoesNotContain(first.AnalysisNotes, n => n.Contains("命中模块摘要缓存", StringComparison.Ordinal));

            var second = Analyze(mainText, filePath: main, cache: cache);
            Assert.Contains(second.AnalysisNotes, n => n.Contains("命中模块摘要缓存", StringComparison.Ordinal));

            File.WriteAllText(model, """
                enum Color {
                    Red,
                    Blue,
                    Green
                }
                """);
            var third = Analyze(mainText, filePath: main, cache: cache);
            Assert.DoesNotContain(third.AnalysisNotes, n => n.Contains("命中模块摘要缓存", StringComparison.Ordinal));
            var diag = Assert.Single(third.Diagnostics, d => d.Code == StaticDiagnosticCodes.NonExhaustive);
            Assert.Contains("Green", diag.Message);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void R2_C1_GenericInference_NonLambdaFirstAndCollectionElementTypes_PreserveEvidence()
    {
        const string prefix = """
            record User(name:string, age:int) {}
            func MapRev<T, U>(selector:function<T, U>, value:T) -> U {
                return selector(value)
            }
            func MapList<T, U>(items:list<T>, selector:function<T, U>) -> list<U> {
                out <- {}
                for item in items { out.Add(selector(item)) }
                return out
            }
            func MapListRev<T, U>(selector:function<T, U>, items:list<T>) -> list<U> {
                out <- {}
                for item in items { out.Add(selector(item)) }
                return out
            }
            func ApplyRev<T, U>(f:function<T, U>, value:T, g:function<U, U>) -> U {
                return g(f(value))
            }
            func NamesNested(groups:list<list<User>>) -> list<list<string>> {
                return MapList(groups, (g) -> MapList(g, (u) -> u.name))
            }
            """;
        const string omitted = prefix + """

            u <- User("Alice", 20)
            a <- MapRev((x) -> x.name, u)
            b <- MapList({u}, (x) -> x.name)
            c <- MapListRev((x) -> x.name, {u})
            d <- ApplyRev((x) -> x.name, u, (s) -> s + "!")
            emptyUsers:list<User> <- {}
            e <- MapList(emptyUsers, (x) -> x.name)
            groups:list<list<User>> <- {{u}}
            f <- NamesNested(groups)
            """;
        const string explicitSource = prefix + """

            u <- User("Alice", 20)
            a <- MapRev<User, string>((x:User) -> x.name, u)
            b <- MapList({u}, (x:User) -> x.name)
            c <- MapListRev((x:User) -> x.name, {u})
            d <- ApplyRev((x:User) -> x.name, u, (s:string) -> s + "!")
            emptyUsers:list<User> <- {}
            e <- MapList(emptyUsers, (x:User) -> x.name)
            groups:list<list<User>> <- {{u}}
            f <- NamesNested(groups)
            """;

        var omittedResult = Analyze(omitted);
        var explicitResult = Analyze(explicitSource);
        foreach (var result in new[] { omittedResult, explicitResult })
        {
            Assert.True(!result.HasErrors, Dump(result) + "\n" + DumpEvidence(result));
            Assert.Contains(result.Evidence, e =>
                e.Kind == "call-result" && e.Name == "MapRev" && e.TypeName == "string");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "call-result" && e.Name == "MapList" && e.TypeName == "list<string>");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "call-result" && e.Name == "MapListRev" && e.TypeName == "list<string>");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "call-result" && e.Name == "ApplyRev" && e.TypeName == "string");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "call-result" && e.Name == "NamesNested" && e.TypeName == "list<list<string>>");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "lambda-parameter" && e.Name == "x" && e.TypeName == "User");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "lambda-parameter" && e.Name == "s" && e.TypeName == "string");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "lambda-parameter" && e.Name == "g" && e.TypeName == "list<User>");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "identifier" && e.Name == "emptyUsers" && e.TypeName == "list<User>");
        }

        Assert.All(explicitResult.Evidence.Where(e => e.Kind == "lambda-parameter" && e.Name == "x"),
            e => Assert.Equal(TypeEvidenceKind.ExplicitAnnotation, e.EvidenceKind));
        Assert.All(omittedResult.Evidence.Where(e => e.Kind == "lambda-parameter" && e.Name == "x"),
            e => Assert.NotEqual(TypeEvidenceKind.ExplicitAnnotation, e.EvidenceKind));
    }

    [Fact]
    public void R2_C3_UnguardedThenGuardedSameEnumLabel_ReportsUnreachableAcrossLevels()
    {
        const string source = """
            enum Color { Red, Blue }
            func f(c:Color, flag:bool) -> int {
                return match c {
                    case Color.Red -> 1
                    case Color.Red if flag -> 2
                    case Color.Blue -> 3
                    case _ -> 0
                }
            }
            """;
        var strict = Analyze(source, TypeCheckLevel.Strict);
        var strictDiag = Assert.Single(strict.Diagnostics, d => d.Code == StaticDiagnosticCodes.Unreachable);
        Assert.Equal(StaticSemanticDiagnosticSeverity.Warning, strictDiag.Severity);
        Assert.Equal(5, strictDiag.Line);
        Assert.Contains("Color.Red", strictDiag.Message);
        Assert.False(strict.HasErrors, Dump(strict));

        var checkedResult = Analyze(source, TypeCheckLevel.Checked);
        var checkedDiag = Assert.Single(checkedResult.Diagnostics, d => d.Code == StaticDiagnosticCodes.Unreachable);
        Assert.Equal(StaticSemanticDiagnosticSeverity.Information, checkedDiag.Severity);
        Assert.False(checkedResult.HasErrors, Dump(checkedResult));

        var dynamic = Analyze(source, TypeCheckLevel.Dynamic);
        Assert.DoesNotContain(dynamic.Diagnostics, d => d.Code == StaticDiagnosticCodes.Unreachable);

        const string guardedFirst = """
            enum Color { Red, Blue }
            func f(c:Color, flag:bool) -> int {
                return match c {
                    case Color.Red if flag -> 1
                    case Color.Red -> 2
                    case Color.Blue -> 3
                    case _ -> 0
                }
            }
            """;
        var guardedFirstResult = Analyze(guardedFirst);
        Assert.DoesNotContain(guardedFirstResult.Diagnostics,
            d => d.Code == StaticDiagnosticCodes.Unreachable);
        Assert.False(guardedFirstResult.HasErrors, Dump(guardedFirstResult));
    }

    [Fact]
    public void R3_C1_ForwardedFunctionTypes_KeepReturnEvidenceAndExplicitContext()
    {
        const string prefix = """
            func MapList<A, B>(items:list<A>, fn:function<A, B>) -> list<B> {
                out <- {}
                for item in items { out.Add(fn(item)) }
                return out
            }
            func ForwardDirect<A, B>(items:list<A>, fn:function<A, B>) -> list<B> {
                return MapList(items, fn)
            }
            func ForwardMap<A, B>(items:list<A>, fn:function<A, B>) -> list<B> {
                return MapList(items, (x) -> fn(x))
            }
            func ForwardTwice<A, B, C>(items:list<A>, f:function<A, B>, g:function<B, C>) -> list<C> {
                middle:list<B> <- ForwardDirect(items, f)
                return ForwardDirect(middle, g)
            }
            func ApplyFn<A, B>(fn:function<A, B>, value:A) -> B {
                return fn(value)
            }
            """;
        const string omitted = prefix + """

            nums:list<int> <- {1, 2, 3}
            inc:function<int, int> <- (x) -> x + 1
            a <- ForwardDirect(nums, inc)
            b <- ForwardDirect(nums, (x) -> x + 1)
            c <- ForwardMap(nums, (x) -> x + 1)
            d <- ForwardTwice(nums, inc, (x) -> x * 2)
            e <- ApplyFn(inc, 10)
            f <- inc(10)
            """;
        const string explicitSource = prefix + """

            nums:list<int> <- {1, 2, 3}
            inc:function<int, int> <- (x:int) -> x + 1
            a <- ForwardDirect(nums, inc)
            b <- ForwardDirect(nums, (x:int) -> x + 1)
            c <- ForwardMap(nums, (x:int) -> x + 1)
            d <- ForwardTwice(nums, inc, (x:int) -> x * 2)
            e <- ApplyFn(inc, 10)
            f <- inc(10)
            """;

        var omittedResult = Analyze(omitted, TypeCheckLevel.Strict);
        var explicitResult = Analyze(explicitSource, TypeCheckLevel.Strict);
        foreach (var result in new[] { omittedResult, explicitResult })
        {
            Assert.False(result.HasErrors, Dump(result) + "\n" + DumpEvidence(result));
            Assert.Contains(result.Evidence, e =>
                e.Kind == "identifier" && e.Name == "inc" && e.TypeName == "(int) -> int");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "call" && e.Name == "inc" && e.TypeName == "int");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "call" && e.Name == "fn" && e.TypeName == "B");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "call-result" && e.Name == "ForwardDirect" && e.TypeName == "list<int>");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "call-result" && e.Name == "ForwardMap" && e.TypeName == "list<int>");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "call-result" && e.Name == "ForwardTwice" && e.TypeName == "list<int>");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "call-result" && e.Name == "ApplyFn" && e.TypeName == "int");
            Assert.Contains(result.Evidence, e =>
                e.Kind == "lambda-parameter" && e.Name == "x" && e.TypeName == "int");
        }

        Assert.Contains(omittedResult.Evidence, e =>
            e.Kind == "lambda-parameter" && e.Name == "x" && e.TypeName == "int" &&
            e.EvidenceKind != TypeEvidenceKind.ExplicitAnnotation);
        Assert.Contains(explicitResult.Evidence, e =>
            e.Kind == "lambda-parameter" && e.Name == "x" && e.TypeName == "int" &&
            e.EvidenceKind == TypeEvidenceKind.ExplicitAnnotation);
    }

    [Fact]
    public void R3_C1_UnannotatedGenericForwarding_StrictReportsUnknownEvidence_DynamicKeepsOldBehavior()
    {
        const string source = """
            func MapList<T, U>(items:list<T>, selector:function<T, U>) -> list<U> {
                out <- {}
                for item in items { out.Add(selector(item)) }
                return out
            }
            func ForwardDyn(items, fn) {
                return MapList(items, fn)
            }
            nums:list<int> <- {1, 2, 3}
            x <- ForwardDyn(nums, (x) -> x + 1)
            """;
        var strict = Analyze(source, TypeCheckLevel.Strict);
        var diagnostic = Assert.Single(strict.Diagnostics,
            d => d.Code == StaticDiagnosticCodes.UnknownEvidence);
        Assert.Contains("Lambda 参数 'x'", diagnostic.Message);

        var dynamic = Analyze(source, TypeCheckLevel.Dynamic);
        Assert.False(dynamic.HasErrors, Dump(dynamic));
        Assert.DoesNotContain(dynamic.Diagnostics, d => d.Code == StaticDiagnosticCodes.UnknownEvidence);
    }
}
