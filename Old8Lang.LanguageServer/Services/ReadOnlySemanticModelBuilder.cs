using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;
using Old8Lang.TypeSystem;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 只读语义模型的旁路构建器：复用现有绑定身份、项目快照与诊断编号，
/// 不接管执行、不改写文档诊断，也不调用 BindingResolver.ResolveToken。
/// </summary>
public static class ReadOnlySemanticModelBuilder
{
    public static SemanticAnalysisSnapshot Build(
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex = null,
        WorkspaceConfigurationStore? configurationStore = null,
        TypeInferenceConfig? typeInferenceConfig = null)
    {
        var inference = SnapshotInference(typeInferenceConfig ?? TypeInferenceConfig.Instance);
        var roots = workspaceIndex?.Roots;
        var projectContext = ProjectContextResolver.ResolveForUri(document.Uri, roots);
        var configuration = configurationStore?.GetForUri(document.Uri, roots);
        var normalizedMode = WorkspaceConfigurationStore.NormalizeMode(configuration?.Mode);
        var mode = MapMode(normalizedMode);
        var modeSource = ResolveModeSource(configurationStore, configuration, normalizedMode, projectContext);

        var resolver = BindingResolver.ForDocument(document, workspaceIndex);
        var currentFile = resolver.FindFileByUri(document.Uri);
        var dependencyVersion = ComputeDependencyExportVersion(resolver, currentFile, projectContext);
        var cacheKey = SemanticModelBuilderHelpers.BuildCacheKey(
            projectContext,
            document,
            configuration?.ConfigRevision ?? 0,
            mode,
            modeSource,
            dependencyVersion,
            inference);

        var projectSnapshot = new SemanticProjectSnapshot(
            projectContext.Key,
            projectContext.RootDirectory,
            projectContext.ConfigPath,
            projectContext.ProjectName,
            projectContext.IsValidManifest,
            projectContext.ManifestError,
            document.Uri,
            document.Version,
            document.DocumentVersion,
            configuration?.ConfigRevision ?? 0,
            mode,
            modeSource,
            dependencyVersion,
            inference,
            cacheKey);

        var readiness = SemanticModelReadiness.Ready;
        var readinessReasons = new List<SemanticIssue>();

        if (document.Ast == null)
        {
            readiness = SemanticModelReadiness.Blocked;
            readinessReasons.Add(new SemanticIssue(
                SemanticUnknownReason.ParseFailed,
                "文档解析失败，无法建立只读语义模型。",
                FindParseDiagnosticCode(document)));
        }
        else if (!projectContext.IsValidManifest)
        {
            readiness = SemanticModelReadiness.Partial;
            readinessReasons.Add(new SemanticIssue(
                SemanticUnknownReason.ProjectManifestInvalid,
                projectContext.ManifestError ?? "项目清单无法解析。"));
        }

        if (workspaceIndex != null &&
            !TryGetProjectCompleteness(
                workspaceIndex,
                resolver,
                currentFile,
                projectContext,
                out var incompletenessReason,
                out var incompletenessMessage))
        {
            if (readiness != SemanticModelReadiness.Blocked)
            {
                readiness = SemanticModelReadiness.Partial;
            }

            readinessReasons.Add(new SemanticIssue(
                incompletenessReason,
                incompletenessMessage ?? "项目快照不完整，跨文件证据可能缺失。"));
        }

        var occurrences = new List<SemanticOccurrence>();
        var unknownReasons = new List<SemanticIssue>();

        if (readiness != SemanticModelReadiness.Blocked &&
            currentFile != null &&
            document.Tokens is { Count: > 0 } tokens)
        {
            var builtInSymbolNames = SemanticAnalyzer.ExtractBuiltInSymbolNames();
            var state = new SidecarState(document, workspaceIndex, resolver, currentFile, inference, builtInSymbolNames);
            var tokenList = tokens;
            for (var i = 0; i < tokenList.Count; i++)
            {
                if (!IsCandidateSymbolToken(currentFile, tokenList, i))
                {
                    continue;
                }

                var labelOccurrence = NamedArgumentShorthandBindings.LabelOccurrence(document, workspaceIndex, currentFile, i);
                if (labelOccurrence is not null)
                    occurrences.Add(labelOccurrence);
                var occurrence = state.BuildOccurrence(i);
                if (occurrence != null)
                {
                    occurrences.Add(occurrence);
                }
            }

            occurrences.Sort((left, right) =>
            {
                var uriCompare = string.CompareOrdinal(left.Location.Uri, right.Location.Uri);
                if (uriCompare != 0)
                {
                    return uriCompare;
                }

                var lineCompare = left.Location.Line.CompareTo(right.Location.Line);
                return lineCompare != 0
                    ? lineCompare
                    : left.Location.Column.CompareTo(right.Location.Column);
            });
        }

        var limitations = readiness == SemanticModelReadiness.Blocked
            ? new List<SemanticModeLimitation>()
            : SemanticModelBuilderHelpers.BuildModeLimitations(document, mode);
        if (mode == null)
        {
            SemanticModelBuilderHelpers.AddUnknown(
                unknownReasons,
                SemanticUnknownReason.ModeNotConfigured,
                "项目目标执行模式未配置或无法识别，未计算模式限制；请显式配置 interpreter/il/vm。");
        }

        foreach (var occurrence in occurrences)
        {
            SemanticModelBuilderHelpers.AddUnknown(unknownReasons, occurrence.UnknownReason, occurrence.UnknownMessage, occurrence.DiagnosticCode);
            if (occurrence.TypeEvidence.UnknownReason != SemanticUnknownReason.None)
            {
                SemanticModelBuilderHelpers.AddUnknown(
                    unknownReasons,
                    occurrence.TypeEvidence.UnknownReason,
                    occurrence.TypeEvidence.Reason);
            }
        }

        unknownReasons.Sort((left, right) => left.Reason.CompareTo(right.Reason));

        return new SemanticAnalysisSnapshot(
            projectSnapshot,
            readiness,
            readinessReasons,
            occurrences,
            limitations,
            unknownReasons);
    }

    internal static bool IsCandidateSymbolToken(IndexedFile file, List<LangToken> tokens, int index)
    {
        if (index < 0 || index >= tokens.Count)
        {
            return false;
        }

        var token = tokens[index];
        if (token.Type is LangTokenType.This or LangTokenType.Super)
        {
            return true;
        }

        if (token.Type != LangTokenType.Identifier)
        {
            return false;
        }

        var line = Math.Max(0, token.Line - 1);
        var column = token.Column;
        if (NamedArgumentShorthandBindings.Find(file, index) is not null)
            return true;
        if (IsNamedArgumentKey(tokens, index) &&
            !IsDeclarationAt(file, token.Value, line, column))
        {
            return false;
        }

        return !IsModuleNameToken(file, index);
    }

    internal static bool IsNamedArgumentKey(List<LangToken> tokens, int index)
    {
        if (index + 1 >= tokens.Count ||
            tokens[index + 1].Type != LangTokenType.Colon ||
            index == 0)
        {
            return false;
        }

        return tokens[index - 1].Type is LangTokenType.LeftParen or LangTokenType.LeftBrace or LangTokenType.Comma;
    }

    internal static bool IsModuleNameToken(IndexedFile file, int tokenIndex)
    {
        var token = file.Tokens[tokenIndex];
        var line = Math.Max(0, token.Line - 1);
        var column = token.Column;
        return file.Imports.Any(import =>
            import.ContainsPosition(line, column) &&
            import.ModuleNameLocation.Line == line &&
            import.ModuleNameLocation.Column == column);
    }

    internal static bool IsDeclarationAt(IndexedFile file, string name, int line, int column)
    {
        if (file.RootScope == null)
        {
            return false;
        }

        var innermost = file.RootScope.FindInnermostScope(line, column);
        for (var scope = innermost; scope != null; scope = scope.Parent)
        {
            foreach (var declaration in scope.AllDeclarations)
            {
                if (declaration.Name == name &&
                    declaration.Location.Line == line &&
                    declaration.Location.Column == column)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string FindParseDiagnosticCode(DocumentParseResult document)
    {
        var code = document.Diagnostics
            .Where(diagnostic => diagnostic.Code is DiagnosticCodes.SyntaxError or
                                 DiagnosticCodes.ParseError)
            .Select(diagnostic => diagnostic.Code)
            .FirstOrDefault();
        return code ?? DiagnosticCodes.ParseError;
    }

    private static SemanticTypeInferenceSnapshot SnapshotInference(TypeInferenceConfig config)
    {
        return new SemanticTypeInferenceSnapshot(
            config.EnableTypeInference,
            config.InferParameterTypesFromCalls,
            config.InferReturnTypesFromBody,
            config.FallbackToDynamic,
            config.MinimumConfidence);
    }

    private static SemanticTargetMode? MapMode(string? mode)
    {
        return mode switch
        {
            "interpreter" => SemanticTargetMode.Interpreter,
            "il" => SemanticTargetMode.Il,
            "vm" => SemanticTargetMode.Vm,
            _ => null
        };
    }

    private static bool TryGetProjectCompleteness(
        WorkspaceIndex workspaceIndex,
        BindingResolver resolver,
        IndexedFile? currentFile,
        ProjectContext projectContext,
        out SemanticUnknownReason reason,
        out string? message)
    {
        var status = workspaceIndex.GetStatus();
        if (status.Roots.Count == 0)
        {
            reason = SemanticUnknownReason.ProjectSnapshotIncomplete;
            message = "未配置工作区根目录，无法确认相关文件是否已全部索引。";
            return false;
        }

        if (status.IsTruncated)
        {
            reason = SemanticUnknownReason.WorkspaceIndexIncomplete;
            message = $"工作区文件数量超过索引上限 {status.FileBudget}，索引不完整，无法安全跨文件改写。";
            return false;
        }

        if (status.HasScanErrors)
        {
            reason = SemanticUnknownReason.WorkspaceIndexIncomplete;
            message = "工作区扫描或读取存在错误，索引不完整，无法安全跨文件改写。";
            return false;
        }

        var relevantFiles = new Dictionary<string, IndexedFile>(StringComparer.Ordinal);
        if (currentFile != null)
        {
            relevantFiles[currentFile.Uri] = currentFile;
        }

        foreach (var file in resolver.Files)
        {
            if (string.Equals(
                    resolver.GetProject(file).Key,
                    projectContext.Key,
                    StringComparison.OrdinalIgnoreCase))
            {
                relevantFiles[file.Uri] = file;
            }
        }

        if (currentFile != null)
        {
            foreach (var import in currentFile.Imports)
            {
                if (import.IsDynamic)
                {
                    continue;
                }

                var target = resolver.ResolveImport(currentFile, import);
                if (target.TargetFile != null)
                {
                    relevantFiles[target.TargetFile.Uri] = target.TargetFile;
                }
            }
        }

        var broken = relevantFiles.Values.FirstOrDefault(file => file.HasError);
        if (broken != null)
        {
            reason = SemanticUnknownReason.WorkspaceIndexIncomplete;
            message = $"索引中的文件无法完整解析：{broken.Uri}，无法确认引用是否完整。";
            return false;
        }

        reason = SemanticUnknownReason.None;
        message = null;
        return true;
    }

    private static string ResolveModeSource(
        WorkspaceConfigurationStore? store,
        WorkspaceProjectConfiguration? configuration,
        string? normalizedMode,
        ProjectContext context)
    {
        if (configuration == null)
        {
            return "unspecified";
        }

        var rootKey = context.RootDirectory ?? context.Key;
        var explicitConfig = store?.GetExplicit(rootKey);
        if (explicitConfig != null)
        {
            if (normalizedMode != null)
            {
                return "explicit";
            }

            return string.IsNullOrWhiteSpace(explicitConfig.RawMode)
                ? "explicit-unspecified"
                : "explicit-invalid";
        }

        if (normalizedMode != null)
        {
            return "manifest";
        }

        return string.IsNullOrWhiteSpace(configuration.RawMode)
            ? "unspecified"
            : "manifest-invalid";
    }

    internal static string ComputeDependencyExportVersion(
        BindingResolver resolver,
        IndexedFile? currentFile,
        ProjectContext project)
    {
        var entries = new List<string>();
        var seenFiles = new HashSet<string>(StringComparer.Ordinal);
        if (currentFile != null)
        {
            foreach (var file in resolver.Files)
            {
                if (string.Equals(file.Uri, currentFile.Uri, StringComparison.Ordinal))
                {
                    continue;
                }

                var candidateProject = resolver.GetProject(file);
                if (!string.Equals(project.Key, candidateProject.Key, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (seenFiles.Add(file.Uri))
                {
                    AppendFileDependency(entries, file);
                }
            }

            foreach (var import in currentFile.Imports)
            {
                if (import.IsDynamic)
                {
                    continue;
                }

                var target = resolver.ResolveImport(currentFile, import);
                if (target.TargetFile == null ||
                    string.Equals(target.TargetFile.Uri, currentFile.Uri, StringComparison.Ordinal))
                {
                    continue;
                }

                if (seenFiles.Add(target.TargetFile.Uri))
                {
                    AppendFileDependency(entries, target.TargetFile);
                }
            }
        }

        entries.Sort(StringComparer.Ordinal);
        var payload = string.Join('\n', entries);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash);
    }

    private static void AppendFileDependency(List<string> entries, IndexedFile file)
    {
        entries.Add(
            $"file:{file.Uri}|v{file.Version}|d{file.DocumentVersion?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        if (!file.IsOpen && !string.IsNullOrEmpty(file.FilePath))
        {
            entries.Add(
                $"disk:{file.Uri}|{file.LastWriteUtc.Ticks.ToString(CultureInfo.InvariantCulture)}|{file.Length.ToString(CultureInfo.InvariantCulture)}");
        }

        foreach (var symbol in file.Symbols.Values)
        {
            if (symbol == null)
            {
                continue;
            }

            AppendSymbolSignature(entries, symbol, 0, new HashSet<SymbolInfo>(ReferenceEqualityComparer.Instance));
        }
    }

    private static void AppendSymbolSignature(
        List<string> entries,
        SymbolInfo symbol,
        int depth,
        HashSet<SymbolInfo> visited)
    {
        if (depth > 4 || !visited.Add(symbol))
        {
            return;
        }

        var signature = new StringBuilder();
        signature.Append("sym:");
        signature.Append(BindingResult.BuildIdentity(symbol));
        signature.Append("|type:");
        signature.Append(symbol.Type ?? string.Empty);
        signature.Append("|explicit:");
        signature.Append(symbol.HasExplicitTypeAnnotation ? '1' : '0');
        signature.Append("|params:");
        foreach (var parameter in symbol.Parameters)
        {
            signature.Append(parameter.Name);
            signature.Append(':');
            signature.Append(parameter.Type ?? string.Empty);
            signature.Append(':');
            signature.Append(parameter.HasExplicitTypeAnnotation ? '1' : '0');
            signature.Append(parameter.HasDefaultValue ? '1' : '0');
            signature.Append(parameter.IsParams ? '1' : '0');
            signature.Append(';');
        }

        signature.Append("|generics:");
        signature.Append(string.Join(',', symbol.GenericParameters));
        signature.Append("|base:");
        signature.Append(symbol.BaseClassName ?? string.Empty);
        signature.Append("|ifaces:");
        signature.Append(string.Join(',', symbol.InterfaceNames));
        signature.Append("|mixins:");
        signature.Append(string.Join(',', symbol.MixinNames));
        signature.Append("|flags:");
        signature.Append(symbol.IsInterface ? '1' : '0');
        signature.Append(symbol.IsAbstract ? '1' : '0');
        signature.Append(symbol.IsMixin ? '1' : '0');
        signature.Append(symbol.IsStatic ? '1' : '0');
        signature.Append('|');
        signature.Append(symbol.AccessModifier);
        entries.Add(signature.ToString());

        foreach (var member in symbol.Members.Values
                     .Where(member => member != null)
                     .OrderBy(member => member.Name, StringComparer.Ordinal)
                     .ThenBy(member => BindingResult.BuildIdentity(member), StringComparer.Ordinal))
        {
            AppendSymbolSignature(entries, member, depth + 1, visited);
        }
    }
}

