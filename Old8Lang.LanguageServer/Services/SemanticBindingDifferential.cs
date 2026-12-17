using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

public enum SemanticBindingDifferenceKind
{
    MissingInModel,
    MissingInExistingBinding,
    IdentityMismatch,
    ReferenceIdentityMismatch,
    BindingSourceMismatch,
    SpeculativeMismatch,
    ModelOccurrenceNotInCurrentDocument,
    DuplicateModelOccurrence
}

public sealed record SemanticBindingDifference(
    SemanticSourceSpan Location,
    string Name,
    string? ModelSymbolIdentity,
    string? ModelReferenceIdentity,
    string? ExistingSymbolIdentity,
    string? ExistingReferenceIdentity,
    SemanticBindingSource ModelSource,
    string? ExistingBindingKind,
    SemanticBindingDifferenceKind Kind,
    bool IsExplained,
    string Explanation);

public sealed record SemanticBindingComparison(
    int ComparedTokenCount,
    IReadOnlyList<SemanticBindingDifference> Differences,
    bool IsStale = false,
    string? StaleReason = null)
{
    public bool HasUnexplainedDifferences => Differences.Any(difference => !difference.IsExplained);

    public bool IsFullyAligned => Differences.Count == 0;

    public bool IsExplainedAligned => !HasUnexplainedDifferences;
}

/// <summary>
/// 将只读语义模型与既有的真实绑定结果逐 token 对照；差异必须能定位到源码位置并解释原因。
/// </summary>
public static class SemanticBindingDifferential
{
    public static SemanticBindingComparison Compare(
        SemanticAnalysisSnapshot model,
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex = null)
    {
        var resolver = BindingResolver.ForDocument(document, workspaceIndex);
        var file = resolver.FindFileByUri(document.Uri);
        var staleReason = DescribeStaleReason(model, document, workspaceIndex, resolver, file);
        var tokens = document.Tokens ?? [];
        var allOccurrences = model.Occurrences ?? [];

        var occurrencesByLocation = new Dictionary<string, List<SemanticOccurrence>>(StringComparer.Ordinal);
        foreach (var occurrence in allOccurrences)
        {
            var key = LocationKey(occurrence.Location);
            if (!occurrencesByLocation.TryGetValue(key, out var list))
            {
                list = [];
                occurrencesByLocation[key] = list;
            }

            list.Add(occurrence);
        }

        var differences = new List<SemanticBindingDifference>();
        var comparedTokens = 0;
        var matchedLocations = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Type is not (LangTokenType.Identifier or LangTokenType.This or LangTokenType.Super))
            {
                continue;
            }

            comparedTokens++;
            var location = SemanticSourceSpan.At(
                document.Uri,
                Math.Max(0, token.Line - 1),
                token.Column,
                token.Value?.Length ?? 0);
            var key = LocationKey(location);
            occurrencesByLocation.TryGetValue(key, out var occurrencesAtLocation);
            if (occurrencesAtLocation != null)
            {
                matchedLocations.Add(key);
                for (var duplicateIndex = 1; duplicateIndex < occurrencesAtLocation.Count; duplicateIndex++)
                {
                    var duplicate = occurrencesAtLocation[duplicateIndex];
                    differences.Add(new SemanticBindingDifference(
                        duplicate.Location,
                        duplicate.Name,
                        duplicate.SymbolIdentity,
                        duplicate.ReferenceIdentity,
                        null,
                        null,
                        duplicate.BindingSource,
                        null,
                        SemanticBindingDifferenceKind.DuplicateModelOccurrence,
                        false,
                        $"同一源码位置存在重复的模型 occurrence（'{duplicate.Name}'），无法唯一对照。"));
                }
            }

            var occurrence = occurrencesAtLocation is { Count: > 0 } ? occurrencesAtLocation[0] : null;
            var existing = file != null ? resolver.ResolveToken(file, i) : null;
            CompareToken(token.Value ?? string.Empty, location, occurrence, existing, staleReason, differences);
        }

        foreach (var occurrence in allOccurrences)
        {
            var key = LocationKey(occurrence.Location);
            if (matchedLocations.Contains(key))
            {
                continue;
            }

            var isForeignUri = !string.Equals(occurrence.Location.Uri, document.Uri, StringComparison.Ordinal);
            var explanation = isForeignUri
                ? $"模型 occurrence 的 URI '{occurrence.Location.Uri}' 不属于当前文档 '{document.Uri}'。"
                : staleReason ??
                  "模型 occurrence 在当前文档的 Identifier/This/Super token 中不存在，说明不适用于当前文档版本。";
            differences.Add(new SemanticBindingDifference(
                occurrence.Location,
                occurrence.Name,
                occurrence.SymbolIdentity,
                occurrence.ReferenceIdentity,
                null,
                null,
                occurrence.BindingSource,
                null,
                SemanticBindingDifferenceKind.ModelOccurrenceNotInCurrentDocument,
                !isForeignUri && staleReason != null,
                explanation));
        }

        differences.Sort((left, right) =>
        {
            var uriCompare = string.CompareOrdinal(left.Location.Uri, right.Location.Uri);
            if (uriCompare != 0)
            {
                return uriCompare;
            }

            var lineCompare = left.Location.Line.CompareTo(right.Location.Line);
            if (lineCompare != 0)
            {
                return lineCompare;
            }

            var columnCompare = left.Location.Column.CompareTo(right.Location.Column);
            return columnCompare != 0
                ? columnCompare
                : left.Kind.CompareTo(right.Kind);
        });

        return new SemanticBindingComparison(comparedTokens, differences, staleReason != null, staleReason);
    }

    private static void CompareToken(
        string name,
        SemanticSourceSpan location,
        SemanticOccurrence? occurrence,
        BindingResult? existing,
        string? staleReason,
        List<SemanticBindingDifference> differences)
    {
        if (occurrence == null && existing == null)
        {
            return;
        }

        if (occurrence == null)
        {
            differences.Add(new SemanticBindingDifference(
                location,
                name,
                null,
                null,
                existing!.Identity,
                existing.ReferenceIdentity,
                SemanticBindingSource.None,
                existing.Kind.ToString(),
                SemanticBindingDifferenceKind.MissingInModel,
                staleReason != null,
                staleReason ??
                $"当前 token '{name}' 在现有 BindingResolver 中解析为 {existing.Kind}，但只读语义模型缺少对应 occurrence。"));
            return;
        }

        var staleLocationDrift = IsStaleLocationDrift(staleReason, name, occurrence);

        if (existing == null)
        {
            if (occurrence.BindingSource == SemanticBindingSource.BuiltIn && !occurrence.HasBinding)
            {
                differences.Add(new SemanticBindingDifference(
                    location,
                    occurrence.Name,
                    occurrence.SymbolIdentity,
                    occurrence.ReferenceIdentity,
                    null,
                    null,
                    occurrence.BindingSource,
                    null,
                    SemanticBindingDifferenceKind.MissingInExistingBinding,
                    true,
                    "只读语义模型将内置/运行时名称标记为 BuiltIn，既有 BindingResolver 有意不生成用户绑定。"));
                return;
            }

            if (!occurrence.HasBinding)
            {
                return;
            }

            differences.Add(new SemanticBindingDifference(
                location,
                occurrence.Name,
                occurrence.SymbolIdentity,
                occurrence.ReferenceIdentity,
                null,
                null,
                occurrence.BindingSource,
                null,
                SemanticBindingDifferenceKind.MissingInExistingBinding,
                staleLocationDrift,
                staleLocationDrift
                    ? staleReason!
                    : $"只读语义模型为 '{occurrence.Name}' 给出了 {occurrence.BindingSource} 绑定，但现有 BindingResolver 未解析出绑定。"));
            return;
        }

        if (!occurrence.HasBinding)
        {
            differences.Add(new SemanticBindingDifference(
                location,
                occurrence.Name,
                occurrence.SymbolIdentity,
                occurrence.ReferenceIdentity,
                existing.Identity,
                existing.ReferenceIdentity,
                occurrence.BindingSource,
                existing.Kind.ToString(),
                SemanticBindingDifferenceKind.MissingInModel,
                staleLocationDrift,
                staleLocationDrift
                    ? staleReason!
                    : $"现有 BindingResolver 将 '{occurrence.Name}' 解析为 {existing.Kind}（{existing.Identity}），但只读语义模型未给出绑定。"));
            return;
        }

        if (!string.Equals(occurrence.SymbolIdentity, existing.Identity, StringComparison.Ordinal))
        {
            differences.Add(new SemanticBindingDifference(
                location,
                occurrence.Name,
                occurrence.SymbolIdentity,
                occurrence.ReferenceIdentity,
                existing.Identity,
                existing.ReferenceIdentity,
                occurrence.BindingSource,
                existing.Kind.ToString(),
                SemanticBindingDifferenceKind.IdentityMismatch,
                staleLocationDrift,
                staleLocationDrift
                    ? staleReason!
                    : $"绑定身份不一致：模型为 '{occurrence.SymbolIdentity}'，现有 BindingResolver 为 '{existing.Identity}'。"));
        }

        if (!string.Equals(occurrence.ReferenceIdentity, existing.ReferenceIdentity, StringComparison.Ordinal))
        {
            differences.Add(new SemanticBindingDifference(
                location,
                occurrence.Name,
                occurrence.SymbolIdentity,
                occurrence.ReferenceIdentity,
                existing.Identity,
                existing.ReferenceIdentity,
                occurrence.BindingSource,
                existing.Kind.ToString(),
                SemanticBindingDifferenceKind.ReferenceIdentityMismatch,
                staleLocationDrift,
                staleLocationDrift
                    ? staleReason!
                    : $"引用目标身份不一致：模型为 '{occurrence.ReferenceIdentity}'，现有 BindingResolver 为 '{existing.ReferenceIdentity}'。"));
        }

        if (!MatchesBindingKind(occurrence.BindingSource, existing.Kind))
        {
            differences.Add(new SemanticBindingDifference(
                location,
                occurrence.Name,
                occurrence.SymbolIdentity,
                occurrence.ReferenceIdentity,
                existing.Identity,
                existing.ReferenceIdentity,
                occurrence.BindingSource,
                existing.Kind.ToString(),
                SemanticBindingDifferenceKind.BindingSourceMismatch,
                staleLocationDrift,
                staleLocationDrift
                    ? staleReason!
                    : $"绑定来源不一致：模型为 {occurrence.BindingSource}，现有 BindingResolver 为 {existing.Kind}。"));
        }

        if (occurrence.IsSpeculative != existing.IsSpeculative)
        {
            differences.Add(new SemanticBindingDifference(
                location,
                occurrence.Name,
                occurrence.SymbolIdentity,
                occurrence.ReferenceIdentity,
                existing.Identity,
                existing.ReferenceIdentity,
                occurrence.BindingSource,
                existing.Kind.ToString(),
                SemanticBindingDifferenceKind.SpeculativeMismatch,
                staleLocationDrift,
                staleLocationDrift
                    ? staleReason!
                    : $"推测绑定标记不一致：模型为 {occurrence.IsSpeculative}，现有 BindingResolver 为 {existing.IsSpeculative}。"));
        }
    }

    private static bool IsStaleLocationDrift(
        string? staleReason,
        string tokenName,
        SemanticOccurrence occurrence)
    {
        return staleReason != null &&
               !string.Equals(occurrence.Name, tokenName, StringComparison.Ordinal);
    }

    private static bool MatchesBindingKind(SemanticBindingSource source, BindingKind kind)
    {
        return source switch
        {
            SemanticBindingSource.Local => kind == BindingKind.Local,
            SemanticBindingSource.TopLevel => kind == BindingKind.TopLevel,
            SemanticBindingSource.ImportedExport => kind == BindingKind.ImportedExport,
            SemanticBindingSource.ImportAlias => kind == BindingKind.ImportAlias,
            SemanticBindingSource.ModuleAlias => kind == BindingKind.ModuleAlias,
            SemanticBindingSource.ModuleAliasMember => kind == BindingKind.ModuleAliasMember,
            SemanticBindingSource.Member => kind == BindingKind.Member,
            SemanticBindingSource.Speculative => kind == BindingKind.Speculative,
            _ => false
        };
    }

    private static string? DescribeStaleReason(
        SemanticAnalysisSnapshot model,
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex,
        BindingResolver resolver,
        IndexedFile? file)
    {
        var reasons = new List<string>();
        if (!string.Equals(model.Project.DocumentUri, document.Uri, StringComparison.Ordinal))
        {
            reasons.Add($"模型文档 URI 为 '{model.Project.DocumentUri}'，当前为 '{document.Uri}'");
        }

        if (model.Project.InternalDocumentVersion != document.Version)
        {
            reasons.Add($"模型文档版本为 v{model.Project.InternalDocumentVersion}，当前为 v{document.Version}");
        }

        if (model.Project.ClientDocumentVersion != document.DocumentVersion)
        {
            reasons.Add(
                $"模型客户端版本为 {FormatClientVersion(model.Project.ClientDocumentVersion)}，当前为 {FormatClientVersion(document.DocumentVersion)}");
        }

        var currentProjectKey = ProjectContextResolver.ResolveForUri(document.Uri, workspaceIndex?.Roots).Key;
        if (!string.Equals(model.Project.ProjectKey, currentProjectKey, StringComparison.OrdinalIgnoreCase))
        {
            reasons.Add($"模型项目快照为 '{model.Project.ProjectKey}'，当前为 '{currentProjectKey}'");
        }

        if (file != null)
        {
            var currentProject = resolver.GetProject(file);
            var currentDependencyVersion =
                ReadOnlySemanticModelBuilder.ComputeDependencyExportVersion(resolver, file, currentProject);
            if (!string.Equals(
                    model.Project.DependencyExportVersion,
                    currentDependencyVersion,
                    StringComparison.Ordinal))
            {
                reasons.Add("模型记录的同项目依赖导出版本与当前不一致");
            }
        }

        return reasons.Count == 0
            ? null
            : $"模型已过期：{string.Join("；", reasons)}。";
    }

    private static string FormatClientVersion(int? version)
    {
        return version?.ToString() ?? "未提供";
    }

    private static string LocationKey(SemanticSourceSpan span)
    {
        return $"{span.Uri}|{span.Line}:{span.Column}";
    }
}
