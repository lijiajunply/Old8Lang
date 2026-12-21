using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;
using Old8Lang.TypeSystem;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>Partial implementation split from ReadOnlySemanticModelBuilder.</summary>
public static partial class ReadOnlySemanticModelBuilder
{

    private static string BuildCacheKey(
        ProjectContext project,
        DocumentParseResult document,
        int configRevision,
        SemanticTargetMode? mode,
        string modeSource,
        string dependencyExportVersion,
        SemanticTypeInferenceSnapshot inference)
    {
        return string.Join('|',
            "semantic-model-v1",
            project.Key,
            document.Uri,
            document.Version.ToString(CultureInfo.InvariantCulture),
            document.DocumentVersion?.ToString(CultureInfo.InvariantCulture) ?? "-",
            configRevision.ToString(CultureInfo.InvariantCulture),
            project.IsValidManifest ? "1" : "0",
            modeSource,
            mode?.ToString() ?? "none",
            dependencyExportVersion,
            inference.Enabled ? "1" : "0",
            inference.InferParameterTypesFromCalls ? "1" : "0",
            inference.InferReturnTypesFromBody ? "1" : "0",
            inference.FallbackToDynamic ? "1" : "0",
            inference.MinimumConfidence.ToString("R", CultureInfo.InvariantCulture));
    }

    private static List<SemanticModeLimitation> BuildModeLimitations(
        DocumentParseResult document,
        SemanticTargetMode? mode)
    {
        var limitations = new List<SemanticModeLimitation>();
        if (mode is null || document.Ast is null)
        {
            return limitations;
        }

        foreach (var restriction in StaticModeCompatibility.FindImportRestrictions(document.Ast, mode))
        {
            var line = Math.Max(0, restriction.Line - 1);
            var column = Math.Max(0, restriction.Column);
            var span = SemanticSourceSpan.At(document.Uri, line, column, restriction.Length);
            limitations.Add(new SemanticModeLimitation(
                mode.Value,
                restriction.Feature,
                false,
                restriction.DiagnosticCode,
                restriction.Reason,
                span));
        }

        return limitations;
    }

    private static void AddUnknown(
        List<SemanticIssue> reasons,
        SemanticUnknownReason reason,
        string? message,
        string? diagnosticCode = null)
    {
        if (reason == SemanticUnknownReason.None)
        {
            return;
        }

        var existingIndex = reasons.FindIndex(existing => existing.Reason == reason);
        if (existingIndex >= 0)
        {
            var existing = reasons[existingIndex];
            if (existing.DiagnosticCode == null && diagnosticCode != null)
            {
                reasons[existingIndex] = existing with { DiagnosticCode = diagnosticCode };
            }

            return;
        }

        reasons.Add(new SemanticIssue(reason, message ?? reason.ToString(), diagnosticCode));
    }

    internal static SemanticSourceSpan ToSpan(SourceLocation location, int fallbackLength)
    {
        var endLine = location.EndLine > 0 || location.EndColumn > 0 ? location.EndLine : location.Line;
        var endColumn = location.EndColumn > 0
            ? location.EndColumn
            : location.Column + Math.Max(0, fallbackLength);
        return new SemanticSourceSpan(
            location.Uri,
            location.Line,
            location.Column,
            endLine,
            endColumn);
    }

    private sealed class SidecarResolution
    {
        public SymbolInfo? Symbol { get; init; }
        public SemanticBindingSource Source { get; init; }
        public string? SymbolIdentity { get; init; }
        public string? ReferenceIdentity { get; init; }
        public bool IsSpeculative { get; init; }
        public bool IsBuiltIn { get; init; }
        public bool IsNonReference { get; init; }
        public ModuleImportInfo? Import { get; init; }
        public string? Reason { get; init; }
        public SemanticUnknownReason UnknownReason { get; init; }
        public string? DiagnosticCode { get; init; }
        public List<SymbolInfo> Candidates { get; } = [];
        public List<SymbolInfo> RelatedSymbols { get; } = [];
    }
}
