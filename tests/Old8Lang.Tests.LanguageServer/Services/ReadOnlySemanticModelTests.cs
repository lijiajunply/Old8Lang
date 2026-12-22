using System.Reflection.Emit;
using Newtonsoft.Json.Linq;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Semantic;
using Old8Lang.TypeSystem;
using OmniSharp.Extensions.LanguageServer.Protocol;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.Tests.LanguageServer.Services;

public class ReadOnlySemanticModelTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "old8lang-semantic-model-" + Guid.NewGuid().ToString("N"));

    public ReadOnlySemanticModelTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略清理失败
        }
    }

    private string Write(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, content);
        return path;
    }

    private static string UriOf(string path) => DocumentUri.FromFileSystemPath(path).ToString();

    private static JToken Settings(string json) => JToken.Parse(json);

    private static SemanticOccurrence FindOccurrence(SemanticAnalysisSnapshot model, string name, int line)
    {
        return Assert.Single(model.Occurrences, occurrence =>
            occurrence.Name == name && occurrence.Location.Line == line);
    }

    private static string OccurrenceSignature(SemanticOccurrence occurrence)
    {
        var candidates = string.Join(",", occurrence.Candidates.Select(candidate =>
            $"{candidate.Identity}:{candidate.Status}:{candidate.ParameterCount}:{candidate.RequiredParameterCount}:{candidate.IsMember}:{string.Join('/', candidate.ArgumentToParameter)}"));
        return $"{occurrence.Location.Uri}|{occurrence.Location.Line}:{occurrence.Location.Column}|{occurrence.Name}|" +
               $"{occurrence.SymbolIdentity}|{occurrence.ReferenceIdentity}|{occurrence.BindingSource}|{occurrence.IsSpeculative}|" +
               $"{occurrence.TypeEvidence.TypeName}:{occurrence.TypeEvidence.Kind}:{occurrence.TypeEvidence.Nullability}:{occurrence.TypeEvidence.UnknownReason}|" +
               $"{occurrence.UnknownReason}:{occurrence.DiagnosticCode}|{candidates}";
    }

    [Fact]
    public void Readiness_ReadyForValidProject_WithTypeEvidenceAndCallMapping()
    {
        Write("o8package.json", """{ "projectName": "ready", "old8lang": { "runtime": "interpreter" } }""");
        var source = """
                     func add(a: int, b: int) -> int {
                         return a + b
                     }
                     result: int <- add(1, 2)
                     """;
        var main = Write("main.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var store = new WorkspaceConfigurationStore();

        var model = ReadOnlySemanticModelBuilder.Build(document, index, store);

        Assert.Equal(SemanticModelReadiness.Ready, model.Readiness);
        Assert.True(model.IsReady);
        Assert.Empty(model.ReadinessReasons);
        Assert.Equal("ready", model.Project.ProjectName);
        Assert.Equal(SemanticTargetMode.Interpreter, model.Project.Mode);
        Assert.Equal("manifest", model.Project.ModeSource);
        Assert.Equal(1, model.Project.InternalDocumentVersion);
        Assert.Equal(1, model.Project.ClientDocumentVersion);
        Assert.Equal(UriOf(main), model.Project.DocumentUri);
        Assert.DoesNotContain(model.UnknownReasons, issue => issue.Reason == SemanticUnknownReason.ModeNotConfigured);

        var addCall = FindOccurrence(model, "add", 3);
        Assert.True(addCall.HasBinding);
        Assert.Equal(SemanticBindingSource.TopLevel, addCall.BindingSource);
        Assert.NotNull(addCall.SymbolIdentity);
        Assert.StartsWith($"{UriOf(main)}|0:", addCall.SymbolIdentity);
        Assert.Equal(addCall.SymbolIdentity, addCall.ReferenceIdentity);
        Assert.Equal(TypeEvidenceKind.ExplicitAnnotation, addCall.TypeEvidence.Kind);
        Assert.Equal("int", addCall.TypeEvidence.TypeName);
        Assert.Equal(SemanticNullability.NonNull, addCall.TypeEvidence.Nullability);
        Assert.Equal(SemanticUnknownReason.None, addCall.TypeEvidence.UnknownReason);
        Assert.NotNull(addCall.TypeEvidence.DeclaredAt);
        Assert.Equal(SemanticUnknownReason.None, addCall.UnknownReason);
        Assert.Null(addCall.DiagnosticCode);
        var candidate = Assert.Single(addCall.Candidates);
        Assert.Equal("add", candidate.Name);
        Assert.Equal(addCall.SymbolIdentity, candidate.Identity);
        Assert.Equal(SymbolKind.Function.ToString(), candidate.Kind);
        Assert.Equal("int", candidate.ReturnType);
        Assert.Equal(2, candidate.ParameterCount);
        Assert.Equal(2, candidate.RequiredParameterCount);
        Assert.False(candidate.IsMember);
        Assert.Equal(SemanticCandidateStatus.Selected, candidate.Status);
        Assert.Equal([0, 1], candidate.ArgumentToParameter);

        var resultDeclaration = FindOccurrence(model, "result", 3);
        Assert.Equal(TypeEvidenceKind.ExplicitAnnotation, resultDeclaration.TypeEvidence.Kind);
        Assert.Equal("int", resultDeclaration.TypeEvidence.TypeName);
        Assert.Equal(SemanticNullability.NonNull, resultDeclaration.TypeEvidence.Nullability);
    }

    [Fact]
    public void Readiness_BlockedWhenDocumentParseFails()
    {
        var source = "func broken( {\n";
        var main = Write("broken.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        Assert.Null(document.Ast);

        var model = ReadOnlySemanticModelBuilder.Build(document, new WorkspaceIndex(manager));

        Assert.Equal(SemanticModelReadiness.Blocked, model.Readiness);
        Assert.False(model.IsReady);
        var issue = Assert.Single(model.ReadinessReasons,
            candidate => candidate.Reason == SemanticUnknownReason.ParseFailed);
        Assert.True(issue.DiagnosticCode is DiagnosticCodes.SyntaxError or DiagnosticCodes.ParseError);
        Assert.Empty(model.Occurrences);
        Assert.Empty(model.ModeLimitations);
        Assert.Contains(model.UnknownReasons, unknown => unknown.Reason == SemanticUnknownReason.ModeNotConfigured);
    }

    [Fact]
    public void Readiness_PartialWhenManifestInvalidOrSnapshotIncomplete()
    {
        var manifestPath = Write("o8package.json", "{ invalid json");
        var main = Write("main.old8", "value <- 1\n");
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), "value <- 1\n", documentVersion: 1);

        var indexWithoutRoots = new WorkspaceIndex(manager);
        var incompleteModel = ReadOnlySemanticModelBuilder.Build(document, indexWithoutRoots);

        Assert.Equal(SemanticModelReadiness.Partial, incompleteModel.Readiness);
        Assert.Contains(incompleteModel.ReadinessReasons,
            issue => issue.Reason == SemanticUnknownReason.ProjectManifestInvalid);
        Assert.Contains(incompleteModel.ReadinessReasons,
            issue => issue.Reason == SemanticUnknownReason.ProjectSnapshotIncomplete);
        Assert.NotEmpty(incompleteModel.Occurrences);

        var indexWithBrokenFile = new WorkspaceIndex(manager);
        Write("broken.old8", "func broken( {\n");
        indexWithBrokenFile.SetRoots([_root]);
        var indexedModel = ReadOnlySemanticModelBuilder.Build(document, indexWithBrokenFile);

        Assert.Equal(SemanticModelReadiness.Partial, indexedModel.Readiness);
        Assert.Contains(indexedModel.ReadinessReasons,
            issue => issue.Reason == SemanticUnknownReason.ProjectManifestInvalid);
        Assert.Contains(indexedModel.ReadinessReasons,
            issue => issue.Reason == SemanticUnknownReason.WorkspaceIndexIncomplete);
        Assert.False(indexedModel.Project.IsValidManifest);
        Assert.NotNull(indexedModel.Project.ManifestError);
        Assert.NotNull(manifestPath);
    }

    [Fact]
    public void AmbiguityAndUnknown_ReportsCandidatesDiagnosticCodesAndDifferentialAlignment()
    {
        Write("o8package.json", """{ "projectName": "ambiguous", "old8lang": { "runtime": "interpreter" } }""");
        Write("a.old8", "func shared() -> int {\n    return 1\n}\n");
        Write("b.old8", "func shared() -> int {\n    return 2\n}\n");
        var source = "value <- shared()\nvalue <- missingName\n";
        var main = Write("main.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var store = new WorkspaceConfigurationStore();

        var model = ReadOnlySemanticModelBuilder.Build(document, index, store);

        Assert.Equal(SemanticModelReadiness.Ready, model.Readiness);
        var ambiguous = FindOccurrence(model, "shared", 0);
        Assert.Equal(SemanticBindingSource.None, ambiguous.BindingSource);
        Assert.False(ambiguous.HasBinding);
        Assert.Null(ambiguous.SymbolIdentity);
        Assert.Equal(SemanticUnknownReason.AmbiguousBinding, ambiguous.UnknownReason);
        Assert.Equal(DiagnosticCodes.UndefinedSymbol, ambiguous.DiagnosticCode);
        Assert.Contains("2", ambiguous.UnknownMessage);
        Assert.Contains("shared", ambiguous.UnknownMessage);
        Assert.Equal(2, ambiguous.Candidates.Count);
        Assert.All(ambiguous.Candidates, candidate =>
        {
            Assert.Equal(SemanticCandidateStatus.Ambiguous, candidate.Status);
            Assert.Equal(SemanticUnknownReason.AmbiguousBinding, candidate.UnknownReason);
            Assert.Equal("shared", candidate.Name);
        });
        Assert.Equal(2, ambiguous.RelatedLocations.Count);
        Assert.Contains(ambiguous.Candidates, candidate => candidate.Identity!.Contains("a.old8"));
        Assert.Contains(ambiguous.Candidates, candidate => candidate.Identity!.Contains("b.old8"));

        var missing = FindOccurrence(model, "missingName", 1);
        Assert.Equal(SemanticUnknownReason.NoBinding, missing.UnknownReason);
        Assert.Equal(DiagnosticCodes.UndefinedSymbol, missing.DiagnosticCode);
        Assert.Equal("未定义的符号 'missingName'", missing.UnknownMessage);
        Assert.Equal(SemanticUnknownReason.NoBinding, missing.TypeEvidence.UnknownReason);
        Assert.Empty(missing.Candidates);
        Assert.False(missing.HasBinding);

        Assert.Contains(model.UnknownReasons, issue =>
            issue.Reason == SemanticUnknownReason.AmbiguousBinding &&
            issue.DiagnosticCode == DiagnosticCodes.UndefinedSymbol);
        Assert.Contains(model.UnknownReasons, issue =>
            issue.Reason == SemanticUnknownReason.NoBinding &&
            issue.DiagnosticCode == DiagnosticCodes.UndefinedSymbol);

        var comparison = SemanticBindingDifferential.Compare(model, document, index);
        Assert.True(comparison.ComparedTokenCount > 0);
        Assert.True(comparison.IsExplainedAligned, DescribeDifferences(comparison));
    }

    [Fact]
    public void SpeculativeBinding_MatchesExistingBinding_AndExplainsBuiltInDifference()
    {
        Write("o8package.json", """{ "projectName": "speculative", "old8lang": { "runtime": "interpreter" } }""");
        var lib = Write("defs.old8", "func uniqueFn() -> string {\n    return \"ok\"\n}\n");
        var source = "out <- uniqueFn()\nPrintLine(out)\n";
        var main = Write("main.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var store = new WorkspaceConfigurationStore();

        var model = ReadOnlySemanticModelBuilder.Build(document, index, store);
        var speculative = FindOccurrence(model, "uniqueFn", 0);

        Assert.Equal(SemanticBindingSource.Speculative, speculative.BindingSource);
        Assert.True(speculative.IsSpeculative);
        Assert.True(speculative.HasBinding);
        Assert.StartsWith($"{UriOf(lib)}|0:", speculative.SymbolIdentity);
        Assert.Equal(speculative.SymbolIdentity, speculative.ReferenceIdentity);
        Assert.Equal(SemanticUnknownReason.SpeculativeBinding, speculative.UnknownReason);
        Assert.Equal(DiagnosticCodes.SpeculativeBinding, speculative.DiagnosticCode);
        Assert.Contains("推测", speculative.UnknownMessage);
        var candidate = Assert.Single(speculative.Candidates);
        Assert.Equal(SemanticCandidateStatus.Selected, candidate.Status);
        Assert.Equal(speculative.SymbolIdentity, candidate.Identity);
        Assert.Equal("string", candidate.ReturnType);
        Assert.Contains(model.UnknownReasons, issue =>
            issue.Reason == SemanticUnknownReason.SpeculativeBinding &&
            issue.DiagnosticCode == DiagnosticCodes.SpeculativeBinding);

        var printLine = FindOccurrence(model, "PrintLine", 1);
        Assert.Equal(SemanticBindingSource.BuiltIn, printLine.BindingSource);
        Assert.False(printLine.HasBinding);
        Assert.Null(printLine.DiagnosticCode);
        Assert.Equal(SemanticUnknownReason.None, printLine.UnknownReason);
        var builtinCandidate = Assert.Single(printLine.Candidates);
        Assert.Equal(SemanticCandidateStatus.Selected, builtinCandidate.Status);
        Assert.Null(builtinCandidate.Identity);
        Assert.Equal("BuiltIn", builtinCandidate.Kind);

        var comparison = SemanticBindingDifferential.Compare(model, document, index);
        Assert.False(comparison.HasUnexplainedDifferences, DescribeDifferences(comparison));
        var builtinDifference = Assert.Single(comparison.Differences,
            difference => difference.Name == "PrintLine");
        Assert.Equal(SemanticBindingDifferenceKind.MissingInExistingBinding, builtinDifference.Kind);
        Assert.True(builtinDifference.IsExplained);
        Assert.Contains("BuiltIn", builtinDifference.Explanation);
        Assert.Equal(1, builtinDifference.Location.Line);
    }

    [Fact]
    public void UnknownTypes_ReportDynamicTypeAndDisabledInferenceReasons()
    {
        Write("o8package.json", """{ "projectName": "types", "old8lang": { "runtime": "interpreter" } }""");
        var source = """
                     func takesDynamic(value) -> int {
                         return 1
                     }
                     result <- takesDynamic(1)
                     """;
        var main = Write("dynamic.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var store = new WorkspaceConfigurationStore();

        var dynamicModel = ReadOnlySemanticModelBuilder.Build(document, index, store);
        var parameter = FindOccurrence(dynamicModel, "value", 0);
        Assert.Equal(TypeEvidenceKind.Unknown, parameter.TypeEvidence.Kind);
        Assert.Equal(SemanticUnknownReason.DynamicType, parameter.TypeEvidence.UnknownReason);
        Assert.Equal(SemanticNullability.Unknown, parameter.TypeEvidence.Nullability);
        Assert.Contains(dynamicModel.UnknownReasons, issue => issue.Reason == SemanticUnknownReason.DynamicType);

        var previous = TypeInferenceConfig.Instance.EnableTypeInference;
        try
        {
            TypeInferenceConfig.Instance.EnableTypeInference = false;
            var disabledModel = ReadOnlySemanticModelBuilder.Build(document, index, store);
            Assert.False(disabledModel.Project.TypeInference.Enabled);
            Assert.NotEqual(dynamicModel.Project.CacheKey, disabledModel.Project.CacheKey);
            var disabledParameter = FindOccurrence(disabledModel, "value", 0);
            Assert.Equal(TypeEvidenceKind.Unknown, disabledParameter.TypeEvidence.Kind);
            Assert.Equal(SemanticUnknownReason.TypeInferenceDisabled, disabledParameter.TypeEvidence.UnknownReason);
            Assert.Contains(disabledModel.UnknownReasons,
                issue => issue.Reason == SemanticUnknownReason.TypeInferenceDisabled);
        }
        finally
        {
            TypeInferenceConfig.Instance.EnableTypeInference = previous;
        }
    }

    [Fact]
    public void NonCallableTarget_IsReportedWithoutChangingBindingIdentity()
    {
        Write("o8package.json", """{ "projectName": "non-callable", "old8lang": { "runtime": "interpreter" } }""");
        var source = "value <- 1\nvalue()\n";
        var main = Write("main.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var store = new WorkspaceConfigurationStore();

        var model = ReadOnlySemanticModelBuilder.Build(document, index, store);
        var call = FindOccurrence(model, "value", 1);

        Assert.True(call.HasBinding);
        Assert.Equal(SemanticUnknownReason.NonCallableTarget, call.UnknownReason);
        Assert.Null(call.DiagnosticCode);
        Assert.Contains("不是可调用目标", call.UnknownMessage);
        var candidate = Assert.Single(call.Candidates);
        Assert.Equal(SemanticCandidateStatus.Rejected, candidate.Status);
        Assert.Equal(SemanticUnknownReason.NonCallableTarget, candidate.UnknownReason);
        Assert.Equal(call.SymbolIdentity, candidate.Identity);
        Assert.Contains(model.UnknownReasons, issue => issue.Reason == SemanticUnknownReason.NonCallableTarget);

        var comparison = SemanticBindingDifferential.Compare(model, document, index);
        Assert.False(comparison.HasUnexplainedDifferences, DescribeDifferences(comparison));
    }

    [Fact]
    public void SpeculativeNonCallableTarget_RetainsSpeculativeDiagnosticCodeInAggregates()
    {
        Write("o8package.json", """{ "projectName": "speculative-non-callable", "old8lang": { "runtime": "interpreter" } }""");
        Write("defs.old8", "v <- 1\n");
        var source = "result <- v()\n";
        var main = Write("main.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var store = new WorkspaceConfigurationStore();

        var model = ReadOnlySemanticModelBuilder.Build(document, index, store);
        var call = FindOccurrence(model, "v", 0);

        Assert.Equal(SemanticBindingSource.Speculative, call.BindingSource);
        Assert.True(call.IsSpeculative);
        Assert.Equal(SemanticUnknownReason.NonCallableTarget, call.UnknownReason);
        Assert.Equal(DiagnosticCodes.SpeculativeBinding, call.DiagnosticCode);
        var candidate = Assert.Single(call.Candidates);
        Assert.Equal(SemanticCandidateStatus.Rejected, candidate.Status);
        Assert.Contains(model.UnknownReasons, issue =>
            issue.Reason == SemanticUnknownReason.NonCallableTarget &&
            issue.DiagnosticCode == DiagnosticCodes.SpeculativeBinding);

        var comparison = SemanticBindingDifferential.Compare(model, document, index);
        Assert.False(comparison.HasUnexplainedDifferences, DescribeDifferences(comparison));
    }

    [Fact]
    public void GuiModeSupport_AndProjectModeIsolation()
    {
        var rootA = Path.Combine(_root, "a");
        var rootB = Path.Combine(_root, "b");
        Directory.CreateDirectory(rootA);
        Directory.CreateDirectory(rootB);
        Write(Path.Combine("a", "o8package.json"), """{ "projectName": "a" }""");
        Write(Path.Combine("b", "o8package.json"), """{ "projectName": "b" }""");
        const string source = "import \"Gui\"\nPrintLine(1)\n";
        var fileA = Write(Path.Combine("a", "main.old8"), source);
        var fileB = Write(Path.Combine("b", "main.old8"), source);

        var manager = new DocumentManager();
        var store = new WorkspaceConfigurationStore();
        manager.AttachConfigurationStore(store);
        manager.UpdateDocument(UriOf(fileA), source, documentVersion: 1);
        manager.UpdateDocument(UriOf(fileB), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([rootA, rootB]);

        store.Apply(Settings($$"""
            {
              "projects": [
                { "rootUri": "{{UriOf(rootA)}}", "mode": "il", "configRevision": 3 },
                { "rootUri": "{{UriOf(rootB)}}", "mode": "vm", "configRevision": 4 }
              ]
            }
            """));
        manager.ReanalyzeOpenDocuments();
        var docA = manager.GetDocument(UriOf(fileA))!;
        var docB = manager.GetDocument(UriOf(fileB))!;
        Assert.DoesNotContain(docA.Diagnostics, d => d.Code == DiagnosticCodes.UnsupportedModeFeature);
        Assert.DoesNotContain(docB.Diagnostics, d => d.Code == DiagnosticCodes.UnsupportedModeFeature);
        var diagnosticsBeforeA = docA.Diagnostics
            .Select(d => $"{d.Code}|{d.Message}|{d.Line}|{d.Column}")
            .ToList();

        var modelA = ReadOnlySemanticModelBuilder.Build(docA, index, store);
        var modelB = ReadOnlySemanticModelBuilder.Build(docB, index, store);

        Assert.Equal(SemanticTargetMode.Il, modelA.Project.Mode);
        Assert.Equal("explicit", modelA.Project.ModeSource);
        Assert.Equal(3, modelA.Project.ConfigRevision);
        Assert.Equal("a", modelA.Project.ProjectName);
        Assert.Empty(modelA.ModeLimitations);
        Assert.Equal(SemanticTargetMode.Vm, modelB.Project.Mode);
        Assert.Equal(4, modelB.Project.ConfigRevision);
        Assert.Equal("b", modelB.Project.ProjectName);
        Assert.Empty(modelB.ModeLimitations);
        Assert.NotEqual(modelA.Project.CacheKey, modelB.Project.CacheKey);
        Assert.Equal(diagnosticsBeforeA, [.. docA.Diagnostics.Select(d => $"{d.Code}|{d.Message}|{d.Line}|{d.Column}")]);

        // 切换到解释模式后同样无模式限制；未知模式记录原因而非猜测限制。
        store.Apply(Settings($$"""
            { "projects": [
                { "rootUri": "{{UriOf(rootA)}}", "mode": "interpreter", "configRevision": 5 },
                { "rootUri": "{{UriOf(rootB)}}", "mode": "jit", "configRevision": 6 }
            ] }
            """));
        var interpreterModel = ReadOnlySemanticModelBuilder.Build(docA, index, store);
        Assert.Equal(SemanticTargetMode.Interpreter, interpreterModel.Project.Mode);
        Assert.Empty(interpreterModel.ModeLimitations);
        Assert.DoesNotContain(interpreterModel.UnknownReasons,
            issue => issue.Reason == SemanticUnknownReason.ModeNotConfigured);
        Assert.NotEqual(modelA.Project.CacheKey, interpreterModel.Project.CacheKey);

        var unknownModel = ReadOnlySemanticModelBuilder.Build(docB, index, store);
        Assert.Null(unknownModel.Project.Mode);
        Assert.Equal("explicit-invalid", unknownModel.Project.ModeSource);
        Assert.Empty(unknownModel.ModeLimitations);
        Assert.Contains(unknownModel.UnknownReasons,
            issue => issue.Reason == SemanticUnknownReason.ModeNotConfigured);
        Assert.NotNull(store.LastWarning);
    }

    [Fact]
    public void DifferentProjects_AreIsolatedInCandidatesIdentitiesConfigAndMode()
    {
        Write(Path.Combine("a", "o8package.json"), """{ "projectName": "a" }""");
        var libA = Write(Path.Combine("a", "lib.old8"), "func shared() -> int {\n    return 1\n}\n");
        var mainA = Write(Path.Combine("a", "main.old8"), "value <- shared()\n");
        Write(Path.Combine("b", "o8package.json"), """{ "projectName": "b" }""");
        var libB = Write(Path.Combine("b", "lib.old8"), "func shared() -> int {\n    return 2\n}\n");
        var mainB = Write(Path.Combine("b", "main.old8"), "value <- shared()\n");
        var rootA = Path.Combine(_root, "a");
        var rootB = Path.Combine(_root, "b");

        var manager = new DocumentManager();
        var docA = manager.UpdateDocument(UriOf(mainA), File.ReadAllText(mainA), documentVersion: 1);
        var docB = manager.UpdateDocument(UriOf(mainB), File.ReadAllText(mainB), documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([rootA, rootB]);
        var store = new WorkspaceConfigurationStore();
        store.Apply(Settings($$"""
            { "projects": [
                { "rootUri": "{{UriOf(rootA)}}", "mode": "il", "configRevision": 1 },
                { "rootUri": "{{UriOf(rootB)}}", "mode": "vm", "configRevision": 2 }
            ] }
            """));

        var modelA = ReadOnlySemanticModelBuilder.Build(docA, index, store);
        var modelB = ReadOnlySemanticModelBuilder.Build(docB, index, store);

        Assert.Equal(rootA, modelA.Project.ProjectKey);
        Assert.Equal(rootB, modelB.Project.ProjectKey);
        Assert.Equal("a", modelA.Project.ProjectName);
        Assert.Equal("b", modelB.Project.ProjectName);
        Assert.Equal(SemanticTargetMode.Il, modelA.Project.Mode);
        Assert.Equal(SemanticTargetMode.Vm, modelB.Project.Mode);
        Assert.NotEqual(modelA.Project.CacheKey, modelB.Project.CacheKey);
        Assert.NotEqual(modelA.Project.DependencyExportVersion, modelB.Project.DependencyExportVersion);

        var sharedA = FindOccurrence(modelA, "shared", 0);
        var sharedB = FindOccurrence(modelB, "shared", 0);
        Assert.StartsWith($"{UriOf(libA)}|0:", sharedA.SymbolIdentity);
        Assert.StartsWith($"{UriOf(libB)}|0:", sharedB.SymbolIdentity);
        Assert.Equal(UriOf(libA), Assert.Single(sharedA.Candidates).Definition!.Uri);
        Assert.Equal(UriOf(libB), Assert.Single(sharedB.Candidates).Definition!.Uri);
        Assert.DoesNotContain(sharedA.Candidates, candidate => candidate.Identity!.Contains("b/lib.old8"));
        Assert.DoesNotContain(sharedB.Candidates, candidate => candidate.Identity!.Contains("a/lib.old8"));

        var comparisonA = SemanticBindingDifferential.Compare(modelA, docA, index);
        var comparisonB = SemanticBindingDifferential.Compare(modelB, docB, index);
        Assert.False(comparisonA.HasUnexplainedDifferences, DescribeDifferences(comparisonA));
        Assert.False(comparisonB.HasUnexplainedDifferences, DescribeDifferences(comparisonB));
    }

    [Fact]
    public void Differential_AlignsFeatureRichCode_DetectsTamperingAndExplainsStaleModel()
    {
        Write("o8package.json", """{ "projectName": "differential", "old8lang": { "runtime": "interpreter" } }""");
        Write("lib.old8", "func compute(a: int) -> int {\n    return a\n}\n");
        var source = """
                     import { compute as calc } from "./lib.old8"
                     import "./lib.old8" as mod
                     func localAdd(x: int, y: int) -> int {
                         return x + y
                     }
                     total: int <- localAdd(1, 2)
                     aliasTotal <- calc(3)
                     moduleTotal <- mod.compute(4)
                     untyped <- total
                     PrintLine(total)
                     """;
        var main = Write("main.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var store = new WorkspaceConfigurationStore();
        var diagnosticsBefore = document.Diagnostics
            .Select(d => $"{d.Code}|{d.Message}|{d.Line}|{d.Column}")
            .ToList();

        var model = ReadOnlySemanticModelBuilder.Build(document, index, store);
        Assert.True(model.IsReady);
        Assert.Equal(diagnosticsBefore, [.. document.Diagnostics.Select(d => $"{d.Code}|{d.Message}|{d.Line}|{d.Column}")]);

        var calcCall = FindOccurrence(model, "calc", 6);
        Assert.Equal(SemanticBindingSource.ImportAlias, calcCall.BindingSource);
        Assert.Contains("main.old8", calcCall.SymbolIdentity);
        Assert.Contains("lib.old8", calcCall.ReferenceIdentity);
        Assert.NotEqual(calcCall.SymbolIdentity, calcCall.ReferenceIdentity);
        var calcCandidate = Assert.Single(calcCall.Candidates, candidate =>
            candidate.Status == SemanticCandidateStatus.Selected);
        Assert.Equal("calc", calcCandidate.Name);
        Assert.Equal(calcCall.SymbolIdentity, calcCandidate.Identity);
        Assert.Equal("int", calcCandidate.ReturnType);
        Assert.Equal([0], calcCandidate.ArgumentToParameter);
        Assert.Contains(calcCall.RelatedLocations, span => span.Uri == UriOf(Path.Combine(_root, "lib.old8")));

        var localCall = FindOccurrence(model, "localAdd", 5);
        Assert.Equal(SemanticBindingSource.TopLevel, localCall.BindingSource);
        var localCandidate = Assert.Single(localCall.Candidates, candidate =>
            candidate.Status == SemanticCandidateStatus.Selected);
        Assert.Equal(2, localCandidate.ParameterCount);
        Assert.Equal(2, localCandidate.RequiredParameterCount);
        Assert.Equal([0, 1], localCandidate.ArgumentToParameter);

        var moduleAlias = FindOccurrence(model, "mod", 7);
        Assert.Equal(SemanticBindingSource.ModuleAlias, moduleAlias.BindingSource);
        Assert.Equal("module", moduleAlias.TypeEvidence.TypeName);
        Assert.Equal(TypeEvidenceKind.Declaration, moduleAlias.TypeEvidence.Kind);
        var moduleMember = FindOccurrence(model, "compute", 7);
        Assert.Equal(SemanticBindingSource.ModuleAliasMember, moduleMember.BindingSource);
        Assert.Equal(calcCall.ReferenceIdentity, moduleMember.SymbolIdentity);
        var moduleCandidate = Assert.Single(moduleMember.Candidates, candidate =>
            candidate.Status == SemanticCandidateStatus.Selected);
        Assert.True(moduleCandidate.IsMember);
        Assert.Equal([0], moduleCandidate.ArgumentToParameter);

        var totalUsage = FindOccurrence(model, "total", 8);
        Assert.Equal("int", totalUsage.TypeEvidence.TypeName);
        Assert.Equal(TypeEvidenceKind.ExplicitAnnotation, totalUsage.TypeEvidence.Kind);
        Assert.Equal(SemanticNullability.NonNull, totalUsage.TypeEvidence.Nullability);

        var comparison = SemanticBindingDifferential.Compare(model, document, index);
        Assert.True(comparison.ComparedTokenCount > 0);
        Assert.False(comparison.HasUnexplainedDifferences, DescribeDifferences(comparison));
        Assert.NotEmpty(comparison.Differences);
        Assert.All(comparison.Differences, difference =>
        {
            Assert.True(difference.IsExplained);
            Assert.Equal(SemanticBindingDifferenceKind.MissingInExistingBinding, difference.Kind);
            Assert.Equal(SemanticBindingSource.BuiltIn, difference.ModelSource);
        });

        // 相同输入重复构建保持确定性且不改写文档诊断。
        var signatureBefore = string.Join("\n", model.Occurrences.Select(OccurrenceSignature));
        var rebuilt = ReadOnlySemanticModelBuilder.Build(document, index, store);
        Assert.Equal(model.Project.CacheKey, rebuilt.Project.CacheKey);
        Assert.Equal(signatureBefore, string.Join("\n", rebuilt.Occurrences.Select(OccurrenceSignature)));
        Assert.Equal(diagnosticsBefore, [.. document.Diagnostics.Select(d => $"{d.Code}|{d.Message}|{d.Line}|{d.Column}")]);

        // 篡改模型身份必须定位为未解释差异。
        var tamperedOccurrences = model.Occurrences
            .Select(occurrence => occurrence.Name == "calc" && occurrence.Location.Line == 6
                ? occurrence with { SymbolIdentity = "tampered-identity" }
                : occurrence)
            .ToList();
        var tamperedModel = model with { Occurrences = tamperedOccurrences };
        var tamperedComparison = SemanticBindingDifferential.Compare(tamperedModel, document, index);
        Assert.True(tamperedComparison.HasUnexplainedDifferences);
        var mismatch = Assert.Single(tamperedComparison.Differences, difference =>
            difference.Kind == SemanticBindingDifferenceKind.IdentityMismatch &&
            difference.Name == "calc" && difference.Location.Line == 6);
        Assert.False(mismatch.IsExplained);
        Assert.Equal("tampered-identity", mismatch.ModelSymbolIdentity);
        Assert.NotNull(mismatch.ExistingSymbolIdentity);
        Assert.Contains("tampered-identity", mismatch.Explanation);
        Assert.Contains(mismatch.ExistingSymbolIdentity, mismatch.Explanation);

        // 文档更新后旧模型差异都应标注为模型过期并定位到具体源码。
        var updatedSource = "// changed\n" + source.Replace("calc(3)", "calc(4)");
        var refreshed = manager.UpdateDocument(UriOf(main), updatedSource, documentVersion: 2);
        var staleComparison = SemanticBindingDifferential.Compare(model, refreshed, index);
        Assert.NotEmpty(staleComparison.Differences);
        Assert.False(staleComparison.HasUnexplainedDifferences, DescribeDifferences(staleComparison));
        Assert.Contains(staleComparison.Differences, difference =>
            difference.IsExplained && difference.Explanation.Contains("模型已过期"));
        Assert.All(staleComparison.Differences, difference =>
        {
            Assert.True(difference.IsExplained);
            Assert.NotEmpty(difference.Location.Uri);
            Assert.NotEmpty(difference.Name);
        });
    }

    [Fact]
    public void Readiness_BrokenFileInOtherProjectDoesNotContaminateReadyProject()
    {
        var rootA = Path.Combine(_root, "a");
        var rootB = Path.Combine(_root, "b");
        Write(Path.Combine("a", "o8package.json"), """{ "projectName": "a", "old8lang": { "runtime": "interpreter" } }""");
        Write(Path.Combine("b", "o8package.json"), """{ "projectName": "b", "old8lang": { "runtime": "interpreter" } }""");
        var sourceA = "func ok() -> int {\n    return 1\n}\nvalue <- ok()\n";
        var mainA = Write(Path.Combine("a", "main.old8"), sourceA);
        Write(Path.Combine("b", "main.old8"), "value <- 1\n");
        var brokenB = Write(Path.Combine("b", "broken.old8"), "func broken( {\n");

        var manager = new DocumentManager();
        var docA = manager.UpdateDocument(UriOf(mainA), sourceA, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([rootA, rootB]);
        var store = new WorkspaceConfigurationStore();

        var healthy = ReadOnlySemanticModelBuilder.Build(docA, index, store);

        Assert.Equal(SemanticModelReadiness.Ready, healthy.Readiness);
        Assert.Empty(healthy.ReadinessReasons);
        Assert.DoesNotContain(UriOf(brokenB), healthy.ReadinessReasons.Select(issue => issue.Message));
        Assert.DoesNotContain(healthy.ReadinessReasons,
            issue => issue.Reason == SemanticUnknownReason.WorkspaceIndexIncomplete);

        var brokenA = Write(Path.Combine("a", "other.old8"), "func broken( {\n");
        index.SetRoots([rootA, rootB]);
        var sameProjectBroken = ReadOnlySemanticModelBuilder.Build(docA, index, store);
        Assert.Equal(SemanticModelReadiness.Partial, sameProjectBroken.Readiness);
        var sameProjectIssue = Assert.Single(sameProjectBroken.ReadinessReasons,
            issue => issue.Reason == SemanticUnknownReason.WorkspaceIndexIncomplete);
        Assert.Contains(UriOf(brokenA), sameProjectIssue.Message);
        Assert.DoesNotContain(UriOf(brokenB), sameProjectIssue.Message);

        var rootC = Path.Combine(_root, "c");
        Write(Path.Combine("c", "o8package.json"), """{ "projectName": "c", "old8lang": { "runtime": "interpreter" } }""");
        var outsideBroken = Write(Path.Combine("outside", "lib.old8"), "func broken( {\n");
        var sourceC = "import \"../outside/lib.old8\"\nvalue <- 1\n";
        var mainC = Write(Path.Combine("c", "main.old8"), sourceC);
        var docC = manager.UpdateDocument(UriOf(mainC), sourceC, documentVersion: 1);
        var indexC = new WorkspaceIndex(manager);
        indexC.SetRoots([rootC]);
        var externalImportModel = ReadOnlySemanticModelBuilder.Build(docC, indexC, store);
        Assert.Equal(SemanticModelReadiness.Partial, externalImportModel.Readiness);
        var externalIssue = Assert.Single(externalImportModel.ReadinessReasons,
            issue => issue.Reason == SemanticUnknownReason.WorkspaceIndexIncomplete);
        Assert.Contains(UriOf(outsideBroken), externalIssue.Message);
    }

    [Fact]
    public void DependencyExportVersion_TracksSignatureChangesAndExternalImports()
    {
        var rootA = Path.Combine(_root, "a");
        var rootB = Path.Combine(_root, "b");
        Write(Path.Combine("a", "o8package.json"), """{ "projectName": "a", "old8lang": { "runtime": "interpreter" } }""");
        Write(Path.Combine("b", "o8package.json"), """{ "projectName": "b", "old8lang": { "runtime": "interpreter" } }""");
        var lib = Write(Path.Combine("a", "lib.old8"),
            "func compute(a: string) -> string {\n    return a\n}\n");
        var source = "value: string <- compute(\"x\")\n";
        var main = Write(Path.Combine("a", "main.old8"), source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([rootA]);
        var store = new WorkspaceConfigurationStore();

        var before = ReadOnlySemanticModelBuilder.Build(document, index, store);
        var beforeVersion = before.Project.DependencyExportVersion;
        var beforeCacheKey = before.Project.CacheKey;
        var beforeCall = FindOccurrence(before, "compute", 0);
        Assert.Equal("string", Assert.Single(beforeCall.Candidates).ReturnType);

        File.WriteAllText(lib, "func compute(a: double) -> double {\n    return a\n}\n");
        File.SetLastWriteTimeUtc(lib, DateTime.UtcNow.AddSeconds(2));
        index.SetRoots([rootA]);
        var after = ReadOnlySemanticModelBuilder.Build(document, index, store);

        Assert.NotEqual(beforeVersion, after.Project.DependencyExportVersion);
        Assert.NotEqual(beforeCacheKey, after.Project.CacheKey);
        var afterCall = FindOccurrence(after, "compute", 0);
        Assert.Equal("double", Assert.Single(afterCall.Candidates).ReturnType);
        var stale = SemanticBindingDifferential.Compare(before, document, index);
        Assert.True(stale.IsStale);
        Assert.NotNull(stale.StaleReason);
        Assert.Contains("依赖导出版本", stale.StaleReason);

        var shared = Write(Path.Combine("b", "shared.old8"),
            "func sharedFn() -> int {\n    return 1\n}\n");
        var crossSource = "import { sharedFn } from \"../b/shared.old8\"\nvalue: int <- sharedFn()\n";
        var crossMain = Write(Path.Combine("a", "cross.old8"), crossSource);
        var crossDocument = manager.UpdateDocument(UriOf(crossMain), crossSource, documentVersion: 1);
        var crossIndex = new WorkspaceIndex(manager);
        crossIndex.SetRoots([rootA, rootB]);
        var crossBefore = ReadOnlySemanticModelBuilder.Build(crossDocument, crossIndex, store);

        File.WriteAllText(shared, "func sharedFn() -> string {\n    return \"1\"\n}\n");
        File.SetLastWriteTimeUtc(shared, DateTime.UtcNow.AddSeconds(2));
        crossIndex.SetRoots([rootA, rootB]);
        var crossAfter = ReadOnlySemanticModelBuilder.Build(crossDocument, crossIndex, store);

        Assert.NotEqual(
            crossBefore.Project.DependencyExportVersion,
            crossAfter.Project.DependencyExportVersion);
        Assert.NotEqual(crossBefore.Project.CacheKey, crossAfter.Project.CacheKey);
    }

    [Fact]
    public void MemberAccess_ReportsCandidatesAndTypesForClassesSuperThisRecordAndDynamicTargets()
    {
        Write("o8package.json", """{ "projectName": "members", "old8lang": { "runtime": "interpreter" } }""");
        var source = """
                     class Base {
                         func speak() -> string {
                             return "base"
                         }
                     }
                     class Child extends Base {
                         func speak() -> string {
                             return super.speak()
                         }
                         func selfSpeak() -> string {
                             return this.speak()
                         }
                     }
                     record Point(x: int, y: int) {}
                     class Counter {
                         value: int
                         func init(value: int) {
                             this.value <- value
                         }
                         func get() -> int {
                             return this.value
                         }
                     }
                     func dynamicMember(x) -> int {
                         return x.foo()
                     }
                     child <- Child()
                     text <- child.speak()
                     counter <- Counter(2)
                     point <- Point(1, 2)
                     dynamicResult <- dynamicMember(1)
                     func greet(name: string) -> string {
                         return name
                     }
                     named <- greet(name: "Bob")
                     """;
        var main = Write("main.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var store = new WorkspaceConfigurationStore();

        var model = ReadOnlySemanticModelBuilder.Build(document, index, store);

        Assert.Equal(SemanticModelReadiness.Ready, model.Readiness);
        var speakDefinition = FindOccurrence(model, "speak", 1);
        Assert.Equal(TypeEvidenceKind.ExplicitAnnotation, speakDefinition.TypeEvidence.Kind);
        Assert.Equal("string", speakDefinition.TypeEvidence.TypeName);

        var superToken = Assert.Single(model.Occurrences,
            occurrence => occurrence.BindingSource == SemanticBindingSource.Member &&
                         occurrence.Location.Line == 7 && occurrence.Location.Column > 15 &&
                         occurrence.Name == "speak");
        var superMemberCall = FindOccurrence(model, "speak", 7);
        Assert.Equal(SemanticBindingSource.Member, superMemberCall.BindingSource);
        Assert.Equal("string", superMemberCall.TypeEvidence.TypeName);
        Assert.Equal("string", Assert.Single(superMemberCall.Candidates,
            candidate => candidate.Status == SemanticCandidateStatus.Selected).ReturnType);
        Assert.NotEmpty(superToken.Candidates);

        var thisToken = Assert.Single(model.Occurrences,
            occurrence => occurrence.Name == "this" && occurrence.Location.Line == 10);
        Assert.Equal(SemanticBindingSource.Member, thisToken.BindingSource);
        var thisCall = FindOccurrence(model, "speak", 10);
        Assert.Equal("string", thisCall.TypeEvidence.TypeName);

        var childCall = FindOccurrence(model, "speak", 27);
        Assert.Equal(SemanticBindingSource.Member, childCall.BindingSource);
        Assert.Equal("string", childCall.TypeEvidence.TypeName);
        var childCandidate = Assert.Single(childCall.Candidates,
            candidate => candidate.Status == SemanticCandidateStatus.Selected);
        Assert.True(childCandidate.IsMember);
        Assert.Equal("string", childCandidate.ReturnType);

        var recordCall = FindOccurrence(model, "Point", 29);
        Assert.True(recordCall.HasBinding);
        Assert.Equal(SymbolKind.Class.ToString(), Assert.Single(recordCall.Candidates).Kind);
        Assert.Equal("Point", recordCall.TypeEvidence.TypeName);

        var initClassCall = FindOccurrence(model, "Counter", 28);
        Assert.True(initClassCall.HasBinding);
        var initCandidate = Assert.Single(initClassCall.Candidates);
        Assert.Equal("Class", initCandidate.Kind);
        Assert.Equal("Counter", initCandidate.ReturnType);
        Assert.Equal(1, initCandidate.ParameterCount);
        Assert.Equal([0], initCandidate.ArgumentToParameter);

        var dynamicCall = FindOccurrence(model, "foo", 24);
        Assert.False(dynamicCall.HasBinding);
        Assert.Equal(SemanticUnknownReason.TargetTypeUnknown, dynamicCall.UnknownReason);
        Assert.Null(dynamicCall.DiagnosticCode);

        Assert.DoesNotContain(model.Occurrences,
            occurrence => occurrence.Name == "init" && occurrence.Location.Line == 16 && occurrence.UnknownReason == SemanticUnknownReason.NoBinding);

        var namedCall = FindOccurrence(model, "greet", 34);
        Assert.True(namedCall.HasBinding);
        Assert.DoesNotContain(model.Occurrences,
            occurrence => occurrence.Name == "name" && occurrence.Location.Line == 34);

        var comparison = SemanticBindingDifferential.Compare(model, document, index);
        Assert.False(comparison.HasUnexplainedDifferences, DescribeDifferences(comparison));
    }

    [Fact]
    public void StandardLibraryImport_IsBuiltInAndBlockedDocumentSkipsModeLimitations()
    {
        Write("o8package.json", """{ "projectName": "stdlib", "old8lang": { "runtime": "interpreter" } }""");
        var source = "import { Sin } from \"Math\"\nresult <- Sin(0)\n";
        var main = Write("main.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var store = new WorkspaceConfigurationStore();

        var model = ReadOnlySemanticModelBuilder.Build(document, index, store);

        Assert.Equal(SemanticModelReadiness.Ready, model.Readiness);
        var importedSin = FindOccurrence(model, "Sin", 0);
        Assert.Equal(SemanticBindingSource.BuiltIn, importedSin.BindingSource);
        Assert.Null(importedSin.DiagnosticCode);
        Assert.NotEqual(DiagnosticCodes.UndefinedSymbol, importedSin.DiagnosticCode);
        var usedSin = FindOccurrence(model, "Sin", 1);
        Assert.Null(usedSin.DiagnosticCode);
        var comparison = SemanticBindingDifferential.Compare(model, document, index);
        Assert.False(comparison.HasUnexplainedDifferences, DescribeDifferences(comparison));

        const string blockedSource = "import \"Gui\"\nfunc broken( {\n";
        var blocked = Write("blocked.old8", blockedSource);
        var blockedDoc = manager.UpdateDocument(UriOf(blocked), blockedSource, documentVersion: 1);
        Assert.Null(blockedDoc.Ast);
        store.Apply(Settings($$"""
            { "projects": [ { "rootUri": "{{UriOf(_root)}}", "mode": "il", "configRevision": 1 } ] }
            """));
        var blockedModel = ReadOnlySemanticModelBuilder.Build(blockedDoc, index, store);

        Assert.Equal(SemanticModelReadiness.Blocked, blockedModel.Readiness);
        Assert.Empty(blockedModel.ModeLimitations);
        Assert.Equal(SemanticTargetMode.Il, blockedModel.Project.Mode);
        Assert.Equal("explicit", blockedModel.Project.ModeSource);
    }

    [Fact]
    public void ModeSource_DistinguishesUnspecifiedExplicitManifestInvalidAndCacheKeys()
    {
        var root = Path.Combine(_root, "project");
        var manifest = Write(Path.Combine("project", "o8package.json"), """{ "projectName": "p" }""");
        var source = "value <- 1\n";
        var main = Write(Path.Combine("project", "main.old8"), source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([root]);
        var store = new WorkspaceConfigurationStore();
        store.Apply(Settings($$"""
            { "projects": [ { "rootUri": "{{UriOf(root)}}", "inlayHints": { "inferredTypes": true }, "configRevision": 2 } ] }
            """));

        var explicitUnspecified = ReadOnlySemanticModelBuilder.Build(document, index, store);
        Assert.Null(explicitUnspecified.Project.Mode);
        Assert.Equal("explicit-unspecified", explicitUnspecified.Project.ModeSource);
        Assert.Null(store.LastWarning);
        Assert.Contains(explicitUnspecified.UnknownReasons,
            issue => issue.Reason == SemanticUnknownReason.ModeNotConfigured);

        store.Apply(Settings($$"""
            { "projects": [ { "rootUri": "{{UriOf(root)}}", "mode": "jit", "configRevision": 3 } ] }
            """));
        var explicitInvalid = ReadOnlySemanticModelBuilder.Build(document, index, store);
        Assert.Null(explicitInvalid.Project.Mode);
        Assert.Equal("explicit-invalid", explicitInvalid.Project.ModeSource);
        Assert.NotNull(store.LastWarning);

        store.Apply(Settings($$"""
            { "projects": [ { "rootUri": "{{UriOf(root)}}", "configRevision": 4 } ] }
            """));
        File.WriteAllText(manifest, """{ "projectName": "p", "old8lang": { "runtime": "jit" } }""");
        var manifestStore = new WorkspaceConfigurationStore();
        var manifestInvalid = ReadOnlySemanticModelBuilder.Build(document, index, manifestStore);
        Assert.True(manifestInvalid.Project.IsValidManifest);
        Assert.Null(manifestInvalid.Project.Mode);
        Assert.Equal("manifest-invalid", manifestInvalid.Project.ModeSource);

        var cacheStore = new WorkspaceConfigurationStore();
        File.WriteAllText(manifest, """{ "projectName": "p" }""");
        var validManifest = ReadOnlySemanticModelBuilder.Build(document, index, cacheStore);
        Assert.True(validManifest.Project.IsValidManifest);
        File.WriteAllText(manifest, "{ invalid json");
        var invalidManifest = ReadOnlySemanticModelBuilder.Build(document, index, cacheStore);
        Assert.False(invalidManifest.Project.IsValidManifest);
        Assert.Equal(SemanticModelReadiness.Partial, invalidManifest.Readiness);
        Assert.NotEqual(validManifest.Project.CacheKey, invalidManifest.Project.CacheKey);

        File.WriteAllText(manifest, """{ "projectName": "p" }""");
        var noRuntime = ReadOnlySemanticModelBuilder.Build(document, index, cacheStore);
        File.WriteAllText(manifest, """{ "projectName": "p", "old8lang": { "runtime": "jit" } }""");
        var badRuntime = ReadOnlySemanticModelBuilder.Build(document, index, cacheStore);
        Assert.True(noRuntime.Project.IsValidManifest);
        Assert.True(badRuntime.Project.IsValidManifest);
        Assert.Equal("unspecified", noRuntime.Project.ModeSource);
        Assert.Equal("manifest-invalid", badRuntime.Project.ModeSource);
        Assert.NotEqual(noRuntime.Project.CacheKey, badRuntime.Project.CacheKey);
    }

    [Fact]
    public void Differential_CoversCrossUriEmptyDocumentDuplicatesMismatchesAndStaleTampering()
    {
        var source = "func f(a: int) -> int {\n    return a\n}\nvalue: int <- f(1)\n";
        var main = Write("main.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var store = new WorkspaceConfigurationStore();
        var model = ReadOnlySemanticModelBuilder.Build(document, index, store);
        var call = FindOccurrence(model, "f", 3);
        Assert.True(call.HasBinding);

        var foreignOccurrence = call with
        {
            Location = call.Location with { Uri = UriOf(Path.Combine(_root, "foreign.old8")) }
        };
        var crossUriModel = model with
        {
            Occurrences = [.. model.Occurrences.Select(occurrence => occurrence == call ? foreignOccurrence : occurrence)]
        };
        var crossUri = SemanticBindingDifferential.Compare(crossUriModel, document, index);
        Assert.True(crossUri.HasUnexplainedDifferences);
        Assert.Contains(crossUri.Differences, difference =>
            difference.Kind == SemanticBindingDifferenceKind.ModelOccurrenceNotInCurrentDocument &&
            !difference.IsExplained &&
            difference.Location.Uri == foreignOccurrence.Location.Uri);

        var emptyDocument = manager.UpdateDocument(UriOf(main), string.Empty, documentVersion: 2);
        var emptyComparison = SemanticBindingDifferential.Compare(model, emptyDocument, index);
        Assert.False(emptyComparison.IsFullyAligned);
        Assert.Contains(emptyComparison.Differences, difference =>
            difference.Kind == SemanticBindingDifferenceKind.ModelOccurrenceNotInCurrentDocument);

        var duplicateModel = model with { Occurrences = [.. model.Occurrences, call] };
        var duplicateComparison = SemanticBindingDifferential.Compare(duplicateModel, document, index);
        Assert.Contains(duplicateComparison.Differences, difference =>
            difference.Kind == SemanticBindingDifferenceKind.DuplicateModelOccurrence &&
            !difference.IsExplained);

        var referenceTampered = model.Occurrences
            .Select(occurrence => occurrence == call
                ? occurrence with { ReferenceIdentity = "tampered-reference" }
                : occurrence)
            .ToList();
        var referenceComparison = SemanticBindingDifferential.Compare(
            model with { Occurrences = referenceTampered },
            document,
            index);
        Assert.Contains(referenceComparison.Differences, difference =>
            difference.Kind == SemanticBindingDifferenceKind.ReferenceIdentityMismatch &&
            !difference.IsExplained);

        var sourceTampered = model.Occurrences
            .Select(occurrence => occurrence == call
                ? occurrence with { BindingSource = SemanticBindingSource.Local }
                : occurrence)
            .ToList();
        var sourceComparison = SemanticBindingDifferential.Compare(
            model with { Occurrences = sourceTampered },
            document,
            index);
        Assert.Contains(sourceComparison.Differences, difference =>
            difference.Kind == SemanticBindingDifferenceKind.BindingSourceMismatch &&
            !difference.IsExplained);

        var speculativeTampered = model.Occurrences
            .Select(occurrence => occurrence == call
                ? occurrence with { IsSpeculative = true }
                : occurrence)
            .ToList();
        var speculativeComparison = SemanticBindingDifferential.Compare(
            model with { Occurrences = speculativeTampered },
            document,
            index);
        Assert.Contains(speculativeComparison.Differences, difference =>
            difference.Kind == SemanticBindingDifferenceKind.SpeculativeMismatch &&
            !difference.IsExplained);

        var refreshed = manager.UpdateDocument(
            UriOf(main),
            "func f(a: int) -> int {\n    return a\n}\nvalue: int <- f(2)\n",
            documentVersion: 3);
        var staleTampered = model.Occurrences
            .Select(occurrence => occurrence == call
                ? occurrence with { SymbolIdentity = "tampered-identity" }
                : occurrence)
            .ToList();
        var staleComparison = SemanticBindingDifferential.Compare(
            model with { Occurrences = staleTampered },
            refreshed,
            index);
        Assert.True(staleComparison.IsStale);
        Assert.NotNull(staleComparison.StaleReason);
        Assert.True(staleComparison.HasUnexplainedDifferences);
        Assert.Contains(staleComparison.Differences, difference =>
            difference.Kind == SemanticBindingDifferenceKind.IdentityMismatch &&
            difference.Name == "f" &&
            !difference.IsExplained);
    }

    [Fact]
    public void BuiltInSnapshot_TracksRuntimeGlobalFunctionRegistrationWithoutPollutingRegistry()
    {
        Write("o8package.json", """{ "projectName": "runtime-registry", "old8lang": { "runtime": "interpreter" } }""");
        var probeName = "R2RuntimeProbe_" + Guid.NewGuid().ToString("N");
        var source = $"result <- {probeName}()\n";
        var main = Write("main.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(UriOf(main), source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var store = new WorkspaceConfigurationStore();

        var analyzer = new SemanticAnalyzer(document);
        Assert.Contains(
            analyzer.Analyze(),
            diagnostic => diagnostic.Code == DiagnosticCodes.UndefinedSymbol && diagnostic.Message.Contains(probeName));
        var beforeModel = ReadOnlySemanticModelBuilder.Build(document, index, store);
        var beforeOccurrence = FindOccurrence(beforeModel, probeName, 0);
        Assert.Equal(SemanticBindingSource.None, beforeOccurrence.BindingSource);
        Assert.Equal(SemanticUnknownReason.NoBinding, beforeOccurrence.UnknownReason);
        Assert.Equal(DiagnosticCodes.UndefinedSymbol, beforeOccurrence.DiagnosticCode);

        var registry = GlobalFunctionRegistry.Instance;
        try
        {
            registry.Register(new RuntimeProbeGlobalFunction(probeName));

            var afterRegisterDiagnostics = analyzer.Analyze();
            Assert.DoesNotContain(
                afterRegisterDiagnostics,
                diagnostic => diagnostic.Code == DiagnosticCodes.UndefinedSymbol && diagnostic.Message.Contains(probeName));
            var afterRegisterModel = ReadOnlySemanticModelBuilder.Build(document, index, store);
            var afterRegisterOccurrence = FindOccurrence(afterRegisterModel, probeName, 0);
            Assert.Equal(SemanticBindingSource.BuiltIn, afterRegisterOccurrence.BindingSource);
            Assert.Equal(SemanticUnknownReason.None, afterRegisterOccurrence.UnknownReason);
            Assert.Null(afterRegisterOccurrence.DiagnosticCode);
        }
        finally
        {
            registry.Unregister(probeName);
        }

        Assert.Contains(
            new SemanticAnalyzer(document).Analyze(),
            diagnostic => diagnostic.Code == DiagnosticCodes.UndefinedSymbol && diagnostic.Message.Contains(probeName));
        var afterUnregisterModel = ReadOnlySemanticModelBuilder.Build(document, index, store);
        var afterUnregisterOccurrence = FindOccurrence(afterUnregisterModel, probeName, 0);
        Assert.Equal(SemanticBindingSource.None, afterUnregisterOccurrence.BindingSource);
        Assert.Equal(SemanticUnknownReason.NoBinding, afterUnregisterOccurrence.UnknownReason);
        Assert.Equal(DiagnosticCodes.UndefinedSymbol, afterUnregisterOccurrence.DiagnosticCode);
    }

    [Fact]
    public void SharedStaticFrontend_AndLanguageServerDocumentParse_AgreeOnTokensAndStatements()
    {
        const string source = """
            func add(a:int, b:int) -> int { return a + b }
            result <- add(1, 2)
            """;
        var uri = "file:///shared-frontend.old8";
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(uri, source, documentVersion: 1);
        var parsed = StaticSemanticFrontend.Parse(source, uri, null);

        Assert.Null(parsed.Error);
        Assert.NotEmpty(parsed.Tokens);
        Assert.NotNull(document.Tokens); Assert.NotNull(parsed.Ast); Assert.NotNull(document.Ast);
        Assert.Equal(parsed.Tokens.ToArray(), document.Tokens!.ToArray());
        Assert.Equal(parsed.Ast!.OtherStatements.Count, document.Ast!.OtherStatements.Count);
    }

    [Fact]
    public void DocumentManager_SyntaxErrorRecovery_PreservesTokensAndRecoversAstAndScope()
    {
        const string source = """
            class User {
                public func greet() -> int { return 1 }
            }
            u <- User()
            x <- u.
            """;
        var uri = "file:///shared-frontend-recovery.old8";
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(uri, source, documentVersion: 1);

        Assert.NotEmpty(document.Tokens!);
        Assert.Contains(document.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.NotNull(document.Ast);
        Assert.NotEmpty(document.Ast!.OtherStatements);
        Assert.NotNull(document.RootScope);
        Assert.Contains(document.RootScope!.Symbols.Values, symbol => symbol.Name == "User");
    }

    [Fact]
    public void SharedStaticSemanticAnalysis_AndLanguageServerBindingResolver_AgreeOnDeclarationIdentity()
    {
        const string source = """
            class Greeter {
                public prefix: string <- "hi"
                public func greet(name: string) -> string { return name }
            }
            g <- Greeter()
            msg <- g.greet("x")
            """;
        var uri = "file:///shared-binding-identity.old8";
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(uri, source, documentVersion: 1);
        var resolver = BindingResolver.ForDocument(document, null);
        var file = resolver.FindFileByUri(uri);
        Assert.NotNull(file);

        var classUsage = resolver.ResolveAt(file, 4, 8);
        var variableUsage = resolver.ResolveAt(file, 5, 7);
        Assert.NotNull(classUsage);
        Assert.NotNull(variableUsage);
        Assert.Equal("Greeter", classUsage.Symbol.Name);
        Assert.Equal("g", variableUsage.Symbol.Name);

        var analysis = StaticSemanticAnalysis.AnalyzeText(source, uri);
        Assert.Contains(analysis.Evidence,
            evidence => evidence.Kind == "call" && evidence.Name == "Greeter" &&
                        evidence.SymbolIdentity == classUsage.Identity);
        Assert.Contains(analysis.Evidence,
            evidence => evidence.Kind == "identifier" && evidence.Name == "g" &&
                        evidence.SymbolIdentity == variableUsage.Identity);
    }

    private sealed class RuntimeProbeGlobalFunction(string name) : IGlobalFunction
    {
        public string[] Names { get; } = [name];
        public string[]? ParameterNames => null;
        public int MinParameterCount => 0;
        public int MaxParameterCount => 0;
        public Type?[]? ParameterTypes => null;
        public Type? DeclaredReturnType => null;
        public string? Documentation => null;
        public bool CanAccept(List<LangExpression> parameters, LocalManager? local) => parameters.Count == 0;
        public int CalculateMatchScore(List<LangExpression> parameters, LocalManager? local) => parameters.Count == 0 ? 1 : -1;
        public LangValueType Execute(List<LangExpression> parameters, VariateManager manager, SourcePosition position) => null!;
        public void GenerateIl(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position) { }
        public Type GetReturnType(List<LangExpression> parameters, LocalManager local) => typeof(void);
        public object? ExecuteInVM(object?[] arguments) => null;
    }

    private static string DescribeDifferences(SemanticBindingComparison comparison)
    {
        return string.Join("\n", comparison.Differences.Select(difference =>
            $"{difference.Kind}@{difference.Location.Uri}:{difference.Location.Line}:{difference.Location.Column} " +
            $"{difference.Name} explained={difference.IsExplained} {difference.Explanation}"));
    }
}
