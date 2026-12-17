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
        var cacheKey = BuildCacheKey(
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
            : BuildModeLimitations(document, mode);
        if (mode == null)
        {
            AddUnknown(
                unknownReasons,
                SemanticUnknownReason.ModeNotConfigured,
                "项目目标执行模式未配置或无法识别，未计算模式限制；请显式配置 interpreter/il/vm。");
        }

        foreach (var occurrence in occurrences)
        {
            AddUnknown(unknownReasons, occurrence.UnknownReason, occurrence.UnknownMessage, occurrence.DiagnosticCode);
            if (occurrence.TypeEvidence.UnknownReason != SemanticUnknownReason.None)
            {
                AddUnknown(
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
            .Where(diagnostic => diagnostic.Code == DiagnosticCodes.SyntaxError ||
                                 diagnostic.Code == DiagnosticCodes.ParseError)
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
        if (mode is not (SemanticTargetMode.Il or SemanticTargetMode.Vm))
        {
            return limitations;
        }

        if (!TryFindGuiImport(document.Tokens, out var guiToken))
        {
            return limitations;
        }

        var modeLabel = mode == SemanticTargetMode.Il ? "IL" : "VM";
        var line = Math.Max(0, guiToken.Line - 1);
        var span = SemanticSourceSpan.At(document.Uri, line, guiToken.Column, guiToken.Value?.Length ?? 0);
        limitations.Add(new SemanticModeLimitation(
            mode.Value,
            "Gui",
            false,
            DiagnosticCodes.UnsupportedModeFeature,
            $"{modeLabel} 模式不支持 Gui 模块（仅解释模式可用）；请显式切换到解释模式（-f）。",
            span));
        return limitations;
    }

    private static bool TryFindGuiImport(List<LangToken>? tokens, out LangToken guiToken)
    {
        guiToken = default;
        if (tokens == null)
        {
            return false;
        }

        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i].Type == LangTokenType.Import &&
                tokens[i + 1].Type == LangTokenType.String &&
                string.Equals(tokens[i + 1].Value, "Gui", StringComparison.Ordinal))
            {
                guiToken = tokens[i + 1];
                return true;
            }

            if (tokens[i].Type == LangTokenType.From &&
                tokens[i + 1].Type == LangTokenType.String &&
                string.Equals(tokens[i + 1].Value, "Gui", StringComparison.Ordinal))
            {
                guiToken = tokens[i + 1];
                return true;
            }
        }

        return false;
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

    private sealed class SidecarState(
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex,
        BindingResolver resolver,
        IndexedFile file,
        SemanticTypeInferenceSnapshot inference,
        HashSet<string> builtInSymbolNames)
    {
        private readonly List<LangToken> _tokens = document.Tokens ?? [];

        public SemanticOccurrence? BuildOccurrence(int tokenIndex)
        {
            var token = _tokens[tokenIndex];
            var name = token.Value ?? string.Empty;
            var resolution = ResolveToken(tokenIndex);
            if (resolution.IsNonReference)
            {
                return null;
            }

            var location = SemanticSourceSpan.At(
                document.Uri,
                Math.Max(0, token.Line - 1),
                token.Column,
                token.Value?.Length ?? 0);
            var isCall = IsCallToken(tokenIndex);

            var relatedLocations = new List<SemanticSourceSpan>();
            var candidates = new List<SemanticCallCandidate>();

            if (resolution.Source == SemanticBindingSource.BuiltIn)
            {
                if (isCall)
                {
                    var arguments = GetCallArguments(tokenIndex);
                    candidates.Add(new SemanticCallCandidate(
                        name,
                        null,
                        null,
                        "BuiltIn",
                        null,
                        0,
                        0,
                        CallResolutionService.IsMemberCallToken(_tokens, tokenIndex),
                        SemanticCandidateStatus.Selected,
                        SemanticUnknownReason.None,
                        "内置/运行时名称作为调用目标，无用户声明绑定。",
                        arguments.Select(_ => (int?)null).ToList()));
                }

                return new SemanticOccurrence(
                    location,
                    name,
                    null,
                    null,
                    SemanticBindingSource.BuiltIn,
                    false,
                    SemanticTypeEvidence.Unknown(
                        SemanticUnknownReason.None,
                        "内置/运行时名称，没有用户声明的类型证据。"),
                    candidates,
                    SemanticUnknownReason.None,
                    null,
                    null,
                    relatedLocations);
            }

            if (resolution.Symbol != null)
            {
                var symbol = resolution.Symbol;
                var typeEvidence = BuildTypeEvidence(symbol, resolution.Source, inference);
                AddRelated(relatedLocations, symbol.Location, symbol.Name.Length, location);
                foreach (var related in resolution.RelatedSymbols)
                {
                    AddRelated(relatedLocations, related.Location, related.Name.Length, location);
                }

                var unknownReason = resolution.UnknownReason;
                var unknownMessage = resolution.Reason;
                var diagnosticCode = resolution.DiagnosticCode;
                var isMemberCall = CallResolutionService.IsMemberCallToken(_tokens, tokenIndex);

                if (isCall)
                {
                    var arguments = GetCallArguments(tokenIndex);
                    var targetSymbol = ResolveCallTarget(symbol, resolution.Source);
                    if (targetSymbol == null)
                    {
                        unknownReason = SemanticUnknownReason.NonCallableTarget;
                        unknownMessage = $"符号 '{name}' 不是可调用目标（实际为 {symbol.Kind}）。";
                        candidates.Add(BuildSymbolCandidate(
                            symbol,
                            isMemberCall,
                            arguments,
                            SemanticCandidateStatus.Rejected,
                            SemanticUnknownReason.NonCallableTarget,
                            "同名绑定不是可调用目标"));
                    }
                    else if (targetSymbol.Kind == SymbolKind.Class && !isMemberCall)
                    {
                        candidates.Add(BuildClassCandidate(targetSymbol, arguments));
                        AddSameProjectRejectedCandidates(
                            candidates,
                            name,
                            resolution.ReferenceIdentity,
                            false,
                            arguments);
                    }
                    else
                    {
                        candidates.Add(BuildSymbolCandidate(
                            targetSymbol,
                            isMemberCall || resolution.Source is SemanticBindingSource.Member or SemanticBindingSource.ModuleAliasMember,
                            arguments,
                            SemanticCandidateStatus.Selected,
                            unknownReason,
                            unknownReason == SemanticUnknownReason.SpeculativeBinding
                                ? resolution.Reason ?? "按同项目唯一同名顶层声明推测"
                                : "当前绑定目标"));
                        AddSameProjectRejectedCandidates(
                            candidates,
                            name,
                            resolution.ReferenceIdentity,
                            isMemberCall,
                            arguments);
                    }
                }
                else if (resolution.Source == SemanticBindingSource.Speculative)
                {
                    candidates.Add(BuildSymbolCandidate(
                        symbol,
                        false,
                        [],
                        SemanticCandidateStatus.Selected,
                        SemanticUnknownReason.SpeculativeBinding,
                        resolution.Reason ?? "按同项目唯一同名顶层声明推测"));
                }

                return new SemanticOccurrence(
                    location,
                    name,
                    resolution.SymbolIdentity,
                    resolution.ReferenceIdentity,
                    resolution.Source,
                    resolution.IsSpeculative,
                    typeEvidence,
                    candidates,
                    unknownReason,
                    unknownReason == SemanticUnknownReason.None ? null : unknownMessage,
                    diagnosticCode,
                    SortAndDeduplicate(relatedLocations));
            }

            // 未解析：保留歧义/未知原因与候选，不伪造绑定身份。
            var unresolvedReason = resolution.UnknownReason == SemanticUnknownReason.None
                ? SemanticUnknownReason.NoBinding
                : resolution.UnknownReason;
            var unresolvedMessage = resolution.Reason ?? $"未定义的符号 '{token.Value}'";
            var unresolvedCode = resolution.DiagnosticCode ??
                                 (unresolvedReason is SemanticUnknownReason.AmbiguousBinding or
                                     SemanticUnknownReason.NoBinding
                                     ? DiagnosticCodes.UndefinedSymbol
                                     : null);

            if (resolution.Candidates.Count > 0)
            {
                var arguments = isCall ? GetCallArguments(tokenIndex) : [];
                foreach (var candidateSymbol in resolution.Candidates)
                {
                    candidates.Add(BuildSymbolCandidate(
                        candidateSymbol,
                        false,
                        arguments,
                        semanticCandidateStatus: SemanticCandidateStatus.Ambiguous,
                        unknownReason: SemanticUnknownReason.AmbiguousBinding,
                        reason: "同项目同名候选，无法唯一确定"));
                    AddRelated(relatedLocations, candidateSymbol.Location, candidateSymbol.Name.Length, location);
                }
            }

            return new SemanticOccurrence(
                location,
                name,
                null,
                null,
                SemanticBindingSource.None,
                false,
                SemanticTypeEvidence.Unknown(unresolvedReason, unresolvedMessage),
                candidates,
                unresolvedReason,
                unresolvedMessage,
                unresolvedCode,
                SortAndDeduplicate(relatedLocations));
        }

        private SidecarResolution ResolveToken(int tokenIndex)
        {
            var token = _tokens[tokenIndex];
            var line = Math.Max(0, token.Line - 1);
            var column = token.Column;

            if (token.Type is LangTokenType.This or LangTokenType.Super)
            {
                var special = SymbolFinder.FindSymbolAtPosition(document, line, column, workspaceIndex);
                return special == null
                    ? Unresolved(
                        SemanticUnknownReason.NoBinding,
                        $"未找到 {token.Value} 对应的类符号。",
                        DiagnosticCodes.UndefinedSymbol)
                    : Bound(special, SemanticBindingSource.Member);
            }

            if (token.Type != LangTokenType.Identifier)
            {
                return NonReference();
            }

            if (IsNamedArgumentKey(_tokens, tokenIndex) &&
                !IsDeclarationAt(file, token.Value, line, column))
            {
                return NonReference();
            }

            var import = FindImportAt(line, column);
            if (import != null)
            {
                return ResolveImportToken(import, tokenIndex);
            }

            if (tokenIndex > 0 &&
                _tokens[tokenIndex - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot)
            {
                var aliasMember = ResolveModuleAliasMember(tokenIndex);
                if (aliasMember != null)
                {
                    return aliasMember;
                }

                var importedMember = ResolveImportedMember(tokenIndex);
                if (importedMember != null)
                {
                    return importedMember;
                }

                var member = SymbolFinder.FindSymbolAtPosition(document, line, column, workspaceIndex);
                if (member != null)
                {
                    return Bound(member, SemanticBindingSource.Member);
                }

                var analyzer = new MemberChainAnalyzer(
                    document,
                    new Position(line, column),
                    workspaceIndex);
                var chain = analyzer.AnalyzeChainAtDotIndex(tokenIndex - 1);
                return chain == null
                    ? Unresolved(
                        SemanticUnknownReason.TargetTypeUnknown,
                        $"接收者类型未知，无法解析成员 '{token.Value}'。",
                        null)
                    : Unresolved(
                        SemanticUnknownReason.NoBinding,
                        $"类型 '{chain.TargetType.Name}' 上没有成员 '{token.Value}'。",
                        DiagnosticCodes.UndefinedSymbol);
            }

            var local = SymbolFinder.FindSymbolAtPosition(document, line, column, workspaceIndex);
            if (local != null)
            {
                if (IsModuleAliasDeclaration(local.Location))
                {
                    var importForAlias = file.Imports.FirstOrDefault(candidate =>
                        !string.IsNullOrEmpty(candidate.ModuleAlias) &&
                        SameLocation(candidate.ModuleAliasLocation, local.Location));
                    return Bound(
                        local,
                        SemanticBindingSource.ModuleAlias,
                        import: importForAlias,
                        reason: $"模块别名 '{local.Name}'");
                }

                var source = local.IsTopLevel &&
                             string.Equals(local.Location.Uri, file.Uri, StringComparison.Ordinal)
                    ? SemanticBindingSource.TopLevel
                    : SemanticBindingSource.Local;
                return Bound(local, source);
            }

            var imported = ResolveImportedName(token.Value);
            if (imported != null)
            {
                return imported;
            }

            return ResolveSpeculativeOrBuiltIn(token.Value);
        }

        private SidecarResolution ResolveSpeculativeOrBuiltIn(string name)
        {
            var exportCandidates = resolver.GetExportCandidates(file, name);
            var candidates = new List<SymbolInfo>();
            foreach (var entries in exportCandidates.Values)
            {
                foreach (var (_, symbol) in entries)
                {
                    if (symbol != null)
                    {
                        candidates.Add(symbol);
                    }
                }
            }

            if (candidates.Count == 1)
            {
                return Bound(
                    candidates[0],
                    SemanticBindingSource.Speculative,
                    isSpeculative: true,
                    reason: "未找到显式 import；按同项目唯一同名顶层声明推测。",
                    unknownReason: SemanticUnknownReason.SpeculativeBinding,
                    diagnosticCode: DiagnosticCodes.SpeculativeBinding);
            }

            if (candidates.Count > 1)
            {
                var resolution = Unresolved(
                    SemanticUnknownReason.AmbiguousBinding,
                    $"同名符号 '{name}' 在同项目存在 {candidates.Count} 个候选，无法唯一确定。",
                    DiagnosticCodes.UndefinedSymbol);
                resolution.Candidates.AddRange(candidates);
                return resolution;
            }

            if (builtInSymbolNames.Contains(name))
            {
                return new SidecarResolution
                {
                    Source = SemanticBindingSource.BuiltIn,
                    IsBuiltIn = true,
                    Reason = $"内置/运行时名称 '{name}'"
                };
            }

            return Unresolved(
                SemanticUnknownReason.NoBinding,
                $"未定义的符号 '{name}'",
                DiagnosticCodes.UndefinedSymbol);
        }

        private SidecarResolution ResolveImportToken(ModuleImportInfo import, int tokenIndex)
        {
            var token = _tokens[tokenIndex];
            foreach (var specifier in import.Specifiers)
            {
                if (IsTokenAt(tokenIndex, specifier.NameLocation))
                {
                    var target = resolver.ResolveImport(file, import);
                    if (target.TargetFile != null &&
                        target.TargetFile.Symbols.TryGetValue(specifier.Name, out var export) &&
                        export != null)
                    {
                        return Bound(export, SemanticBindingSource.ImportedExport, import: import);
                    }

                    if (SemanticAnalyzer.IsStandardOrBuiltinModule(import.ModuleName))
                    {
                        return new SidecarResolution
                        {
                            Source = SemanticBindingSource.BuiltIn,
                            IsBuiltIn = true,
                            Import = import,
                            Reason = $"标准库/内置模块 '{import.ModuleName}' 的导入项 '{specifier.Name}'"
                        };
                    }

                    return Unresolved(
                        SemanticUnknownReason.NoBinding,
                        $"导入模块 '{import.ModuleName}' 未解析或缺少导出 '{specifier.Name}'。",
                        DiagnosticCodes.UndefinedSymbol);
                }

                if (IsTokenAt(tokenIndex, specifier.AliasLocation))
                {
                    if (!specifier.HasExplicitAlias)
                    {
                        var target = resolver.ResolveImport(file, import);
                        if (target.TargetFile != null &&
                            target.TargetFile.Symbols.TryGetValue(specifier.Name, out var export) &&
                            export != null)
                        {
                            return Bound(export, SemanticBindingSource.ImportedExport, import: import);
                        }

                        if (SemanticAnalyzer.IsStandardOrBuiltinModule(import.ModuleName))
                        {
                            return new SidecarResolution
                            {
                                Source = SemanticBindingSource.BuiltIn,
                                IsBuiltIn = true,
                                Import = import,
                                Reason = $"标准库/内置模块 '{import.ModuleName}' 的导入项 '{specifier.Name}'"
                            };
                        }

                        return Unresolved(
                            SemanticUnknownReason.NoBinding,
                            $"导入模块 '{import.ModuleName}' 未解析或缺少导出 '{specifier.Name}'。",
                            DiagnosticCodes.UndefinedSymbol);
                    }

                    var aliasTarget = resolver.ResolveImport(file, import);
                    SymbolInfo? aliasExport = null;
                    if (aliasTarget.TargetFile != null)
                    {
                        aliasTarget.TargetFile.Symbols.TryGetValue(specifier.Name, out aliasExport);
                    }

                    var aliasSymbol = CreateAliasSymbol(import, specifier, aliasExport);
                    var resolution = Bound(
                        aliasSymbol,
                        SemanticBindingSource.ImportAlias,
                        import: import,
                        referenceIdentity: aliasExport == null
                            ? null
                            : BindingResult.BuildIdentity(aliasExport),
                        reason: aliasExport == null
                            ? $"导入别名 '{specifier.Alias}' 指向的导出未解析。"
                            : $"导入别名 '{specifier.Alias}'，目标为 {BindingResult.BuildIdentity(aliasExport)}。");
                    if (aliasExport != null)
                    {
                        resolution.RelatedSymbols.Add(aliasExport);
                    }

                    return resolution;
                }
            }

            if (import.ModuleAlias != null && IsTokenAt(tokenIndex, import.ModuleAliasLocation))
            {
                return Bound(
                    CreateModuleAliasSymbol(import),
                    SemanticBindingSource.ModuleAlias,
                    import: import,
                    reason: $"模块别名 '{token.Value}'，模块 '{import.ModuleName}'。");
            }

            return NonReference();
        }

        private SidecarResolution? ResolveImportedName(string name)
        {
            for (var i = file.Imports.Count - 1; i >= 0; i--)
            {
                var import = file.Imports[i];
                if (import.IsDynamic)
                {
                    continue;
                }

                if (import.IsSelective)
                {
                    var specifier = import.Specifiers.FirstOrDefault(candidate =>
                        string.Equals(candidate.LocalName, name, StringComparison.Ordinal));
                    if (specifier == null)
                    {
                        continue;
                    }

                    var target = resolver.ResolveImport(file, import);
                    if (target.TargetFile == null ||
                        !target.TargetFile.Symbols.TryGetValue(specifier.Name, out var export) ||
                        export == null)
                    {
                        if (SemanticAnalyzer.IsStandardOrBuiltinModule(import.ModuleName))
                        {
                            return new SidecarResolution
                            {
                                Source = SemanticBindingSource.BuiltIn,
                                IsBuiltIn = true,
                                Import = import,
                                Reason = $"标准库/内置模块 '{import.ModuleName}' 的导入项 '{specifier.Name}'"
                            };
                        }

                        return null;
                    }

                    if (specifier.HasExplicitAlias)
                    {
                        var aliasSymbol = CreateAliasSymbol(import, specifier, export);
                        var aliasResolution = Bound(
                            aliasSymbol,
                            SemanticBindingSource.ImportAlias,
                            import: import,
                            referenceIdentity: BindingResult.BuildIdentity(export),
                            reason: $"导入别名 '{specifier.Alias}'，目标为 {BindingResult.BuildIdentity(export)}。");
                        aliasResolution.RelatedSymbols.Add(export);
                        return aliasResolution;
                    }

                    return Bound(export, SemanticBindingSource.ImportedExport, import: import);
                }

                if (!string.IsNullOrEmpty(import.ModuleAlias))
                {
                    continue;
                }

                var plainTarget = resolver.ResolveImport(file, import);
                if (plainTarget.TargetFile == null)
                {
                    continue;
                }

                if (plainTarget.TargetFile.Symbols.TryGetValue(name, out var plainExport) &&
                    plainExport != null)
                {
                    return Bound(plainExport, SemanticBindingSource.ImportedExport, import: import);
                }
            }

            return null;
        }

        private SidecarResolution? ResolveModuleAliasMember(int tokenIndex)
        {
            if (tokenIndex < 2 ||
                _tokens[tokenIndex - 1].Type is not (LangTokenType.Dot or LangTokenType.QuestionDot))
            {
                return null;
            }

            var receiverIndex = tokenIndex - 2;
            var receiverToken = _tokens[receiverIndex];
            if (receiverToken.Type != LangTokenType.Identifier)
            {
                return null;
            }

            var receiver = ResolveToken(receiverIndex);
            if (receiver.Source != SemanticBindingSource.ModuleAlias)
            {
                return null;
            }

            var import = receiver.Import ?? file.Imports.LastOrDefault(candidate =>
                !string.IsNullOrEmpty(candidate.ModuleAlias) &&
                string.Equals(candidate.ModuleAlias, receiverToken.Value, StringComparison.Ordinal));
            if (import == null)
            {
                return null;
            }

            var target = resolver.ResolveImport(file, import);
            if (target.TargetFile == null ||
                !target.TargetFile.Symbols.TryGetValue(_tokens[tokenIndex].Value, out var export) ||
                export == null)
            {
                return null;
            }

            return Bound(
                export,
                SemanticBindingSource.ModuleAliasMember,
                import: import,
                reason: $"模块 '{import.ModuleName}' 的导出。");
        }

        private SidecarResolution? ResolveImportedMember(int tokenIndex)
        {
            if (tokenIndex < 2 ||
                _tokens[tokenIndex - 1].Type is not (LangTokenType.Dot or LangTokenType.QuestionDot))
            {
                return null;
            }

            var receiverIndex = tokenIndex - 2;
            if (_tokens[receiverIndex].Type != LangTokenType.Identifier)
            {
                return null;
            }

            var receiver = ResolveToken(receiverIndex);
            if (receiver.Symbol == null || !TypeResolver.IsTypeDeclaration(receiver.Symbol))
            {
                return null;
            }

            var found = TypeResolver.FindMember(
                receiver.Symbol,
                _tokens[tokenIndex].Value,
                file.Symbols,
                workspaceIndex,
                file.Uri);
            if (found == null)
            {
                return null;
            }

            return Bound(found.Value.Member, SemanticBindingSource.Member);
        }

        private SidecarResolution Bound(
            SymbolInfo symbol,
            SemanticBindingSource source,
            ModuleImportInfo? import = null,
            string? referenceIdentity = null,
            bool isSpeculative = false,
            string? reason = null,
            SemanticUnknownReason unknownReason = SemanticUnknownReason.None,
            string? diagnosticCode = null)
        {
            var identity = BindingResult.BuildIdentity(symbol);
            return new SidecarResolution
            {
                Symbol = symbol,
                Source = source,
                SymbolIdentity = identity,
                ReferenceIdentity = referenceIdentity ?? identity,
                IsSpeculative = isSpeculative,
                Import = import,
                Reason = reason,
                UnknownReason = unknownReason,
                DiagnosticCode = diagnosticCode
            };
        }

        private static SidecarResolution NonReference()
        {
            return new SidecarResolution
            {
                Source = SemanticBindingSource.None,
                IsNonReference = true
            };
        }

        private static SidecarResolution Unresolved(
            SemanticUnknownReason reason,
            string message,
            string? diagnosticCode)
        {
            return new SidecarResolution
            {
                Source = SemanticBindingSource.None,
                Reason = message,
                UnknownReason = reason,
                DiagnosticCode = diagnosticCode
            };
        }

        private SymbolInfo? ResolveCallTarget(SymbolInfo symbol, SemanticBindingSource source)
        {
            var isMember = source is SemanticBindingSource.Member or SemanticBindingSource.ModuleAliasMember;
            if (isMember)
            {
                return symbol.Kind is SymbolKind.Function or SymbolKind.Method ? symbol : null;
            }

            return symbol.Kind is SymbolKind.Function or SymbolKind.Method or SymbolKind.Class
                ? symbol
                : null;
        }

        private bool IsCallToken(int tokenIndex)
        {
            if (tokenIndex + 1 >= _tokens.Count ||
                _tokens[tokenIndex + 1].Type != LangTokenType.LeftParen)
            {
                return false;
            }

            if (CallResolutionService.IsDeclarationParen(_tokens, tokenIndex))
            {
                return false;
            }

            var token = _tokens[tokenIndex];
            return !IsDeclarationAt(file, token.Value, Math.Max(0, token.Line - 1), token.Column);
        }

        private IReadOnlyList<CallArgumentInfo> GetCallArguments(int tokenIndex)
        {
            var openIndex = tokenIndex + 1;
            var closeIndex = CallResolutionService.FindMatchingParen(_tokens, openIndex);
            return CallResolutionService.SplitArguments(_tokens, openIndex, closeIndex);
        }

        private SemanticCallCandidate BuildSymbolCandidate(
            SymbolInfo symbol,
            bool isMember,
            IReadOnlyList<CallArgumentInfo> arguments,
            SemanticCandidateStatus semanticCandidateStatus,
            SemanticUnknownReason unknownReason,
            string reason)
        {
            var parameters = symbol.Parameters;
            var (mapping, uncertain) = CallResolutionService.MapArguments(arguments, parameters);
            var finalReason = uncertain
                ? string.IsNullOrEmpty(reason)
                    ? "实参到形参映射不确定"
                    : $"{reason}；实参到形参映射不确定"
                : reason;
            return new SemanticCallCandidate(
                symbol.Name,
                BindingResult.BuildIdentity(symbol),
                ToSpan(symbol.Location, symbol.Name.Length),
                symbol.Kind.ToString(),
                GetReturnTypeName(symbol),
                parameters.Count,
                parameters.Count(parameter => !parameter.HasDefaultValue && !parameter.IsParams),
                isMember,
                semanticCandidateStatus,
                unknownReason,
                finalReason,
                mapping);
        }

        private SemanticCallCandidate BuildClassCandidate(
            SymbolInfo classSymbol,
            IReadOnlyList<CallArgumentInfo> arguments)
        {
            var init = TypeResolver.FindMember(
                classSymbol,
                "init",
                file.Symbols,
                workspaceIndex,
                file.Uri);
            var parameters = init?.Member.Parameters ?? [];
            var (mapping, uncertain) = CallResolutionService.MapArguments(arguments, parameters);
            var reason = init == null ? "类构造调用（默认空构造）" : "类构造调用（init 签名）";
            if (uncertain)
            {
                reason += "；实参到形参映射不确定";
            }

            return new SemanticCallCandidate(
                classSymbol.Name,
                BindingResult.BuildIdentity(classSymbol),
                ToSpan(classSymbol.Location, classSymbol.Name.Length),
                "Class",
                classSymbol.Name,
                parameters.Count,
                parameters.Count(parameter => !parameter.HasDefaultValue && !parameter.IsParams),
                false,
                SemanticCandidateStatus.Selected,
                SemanticUnknownReason.None,
                reason,
                mapping);
        }

        private void AddSameProjectRejectedCandidates(
            List<SemanticCallCandidate> candidates,
            string name,
            string? selectedReferenceIdentity,
            bool isMemberCall,
            IReadOnlyList<CallArgumentInfo> arguments)
        {
            if (isMemberCall)
            {
                return;
            }

            var exports = resolver.GetExportCandidates(file, name);
            foreach (var entries in exports.Values)
            {
                foreach (var (_, symbol) in entries)
                {
                    if (symbol == null)
                    {
                        continue;
                    }

                    var identity = BindingResult.BuildIdentity(symbol);
                    if (selectedReferenceIdentity != null &&
                        string.Equals(identity, selectedReferenceIdentity, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (candidates.Any(candidate =>
                            string.Equals(candidate.Identity, identity, StringComparison.Ordinal) &&
                            candidate.Status != SemanticCandidateStatus.Rejected))
                    {
                        continue;
                    }

                    candidates.Add(BuildSymbolCandidate(
                        symbol,
                        false,
                        arguments,
                        SemanticCandidateStatus.Rejected,
                        SemanticUnknownReason.None,
                        "同项目同名声明，但当前文件未显式 import 或被当前绑定遮蔽"));
                }
            }
        }

        private SemanticTypeEvidence BuildTypeEvidence(
            SymbolInfo symbol,
            SemanticBindingSource source,
            SemanticTypeInferenceSnapshot inferenceSnapshot)
        {
            var declaredAt = ToSpan(symbol.Location, symbol.Name.Length);
            if (source == SemanticBindingSource.ModuleAlias)
            {
                return new SemanticTypeEvidence(
                    "module",
                    TypeEvidenceKind.Declaration,
                    SemanticNullability.NonNull,
                    $"模块别名指向模块 '{symbol.Type}'",
                    SemanticUnknownReason.None,
                    declaredAt);
            }

            if (TypeResolver.IsTypeDeclaration(symbol))
            {
                return new SemanticTypeEvidence(
                    symbol.Name,
                    TypeEvidenceKind.Declaration,
                    SemanticNullability.NonNull,
                    $"类型声明 '{symbol.Name}'",
                    SemanticUnknownReason.None,
                    declaredAt);
            }

            if (symbol.Kind is SymbolKind.Function or SymbolKind.Method)
            {
                if (!symbol.HasExplicitTypeAnnotation &&
                    (!inferenceSnapshot.Enabled || !inferenceSnapshot.InferReturnTypesFromBody))
                {
                    return SemanticTypeEvidence.Unknown(
                        SemanticUnknownReason.TypeInferenceDisabled,
                        "函数返回类型未显式注解，且类型推断或返回类型推断已关闭。",
                        declaredAt);
                }

                var rawReturn = TypeResolver.ExtractRawReturnType(symbol.Type)?.Trim();
                if (string.IsNullOrWhiteSpace(rawReturn))
                {
                    rawReturn = symbol.Type?.Trim();
                }

                return FromRawType(
                    rawReturn,
                    symbol,
                    inferenceSnapshot,
                    declaredAt,
                    "函数返回类型来自显式类型注解",
                    "函数返回类型由声明签名或函数体推断");
            }

            if (!symbol.HasExplicitTypeAnnotation)
            {
                if (!inferenceSnapshot.Enabled)
                {
                    return SemanticTypeEvidence.Unknown(
                        SemanticUnknownReason.TypeInferenceDisabled,
                        "声明没有显式类型注解，且类型推断已禁用。",
                        declaredAt);
                }

                if (symbol.Kind == SymbolKind.Parameter && !inferenceSnapshot.InferParameterTypesFromCalls)
                {
                    return SemanticTypeEvidence.Unknown(
                        SemanticUnknownReason.TypeInferenceDisabled,
                        "参数没有显式类型注解，且调用点参数推断已关闭。",
                        declaredAt);
                }
            }

            var rawType = symbol.Type?.Trim();
            if (rawType != null && rawType.StartsWith("static ", StringComparison.Ordinal))
            {
                rawType = rawType.Substring("static ".Length).Trim();
            }

            return FromRawType(
                rawType,
                symbol,
                inferenceSnapshot,
                declaredAt,
                "声明类型来自显式类型注解",
                "声明类型由初始化或赋值推断");
        }

        private static SemanticTypeEvidence FromRawType(
            string? rawType,
            SymbolInfo symbol,
            SemanticTypeInferenceSnapshot inferenceSnapshot,
            SemanticSourceSpan declaredAt,
            string explicitReason,
            string inferredReason)
        {
            if (string.IsNullOrWhiteSpace(rawType))
            {
                return SemanticTypeEvidence.Unknown(
                    SemanticUnknownReason.MissingTypeAnnotation,
                    "声明缺少显式类型注解，且没有可用的推断结果。",
                    declaredAt);
            }

            if (TypeResolver.IsDynamicType(rawType))
            {
                var message = symbol.HasExplicitTypeAnnotation
                    ? $"显式类型为动态类型 '{rawType}'，静态类型证据不足。"
                    : $"推断结果为动态类型 '{rawType}'，静态类型证据不足。";
                if (!symbol.HasExplicitTypeAnnotation && !inferenceSnapshot.FallbackToDynamic)
                {
                    message += " 动态类型回退已关闭。";
                }

                return new SemanticTypeEvidence(
                    rawType,
                    TypeEvidenceKind.Unknown,
                    SemanticNullability.Unknown,
                    message,
                    SemanticUnknownReason.DynamicType,
                    declaredAt);
            }

            var kind = symbol.HasExplicitTypeAnnotation
                ? TypeEvidenceKind.ExplicitAnnotation
                : TypeEvidenceKind.Inferred;
            var reason = symbol.HasExplicitTypeAnnotation ? explicitReason : inferredReason;
            return new SemanticTypeEvidence(
                rawType,
                kind,
                InferNullability(rawType),
                $"{reason}：'{rawType}'",
                SemanticUnknownReason.None,
                declaredAt);
        }

        private static SemanticNullability InferNullability(string rawType)
        {
            var trimmed = rawType.Trim();
            if (trimmed.StartsWith("static ", StringComparison.Ordinal))
            {
                trimmed = trimmed.Substring("static ".Length).Trim();
            }

            if (TypeResolver.IsDynamicType(trimmed))
            {
                return SemanticNullability.Unknown;
            }

            if (string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
            {
                return SemanticNullability.Nullable;
            }

            if (trimmed.EndsWith("?", StringComparison.Ordinal))
            {
                return SemanticNullability.Nullable;
            }

            if (trimmed.Split('|').Any(part =>
                    string.Equals(part.Trim(), "null", StringComparison.OrdinalIgnoreCase)))
            {
                return SemanticNullability.Nullable;
            }

            return SemanticNullability.NonNull;
        }

        private static string? GetReturnTypeName(SymbolInfo symbol)
        {
            if (symbol.Kind == SymbolKind.Class)
            {
                return symbol.Name;
            }

            if (symbol.Kind is SymbolKind.Function or SymbolKind.Method)
            {
                var raw = TypeResolver.ExtractRawReturnType(symbol.Type)?.Trim();
                if (string.IsNullOrEmpty(raw))
                {
                    raw = symbol.Type?.Trim();
                }

                return raw;
            }

            return symbol.Type?.Trim();
        }

        private static void AddRelated(
            List<SemanticSourceSpan> related,
            SourceLocation location,
            int fallbackLength,
            SemanticSourceSpan occurrenceLocation)
        {
            if (string.Equals(location.Uri, occurrenceLocation.Uri, StringComparison.Ordinal) &&
                location.Line == occurrenceLocation.Line &&
                location.Column == occurrenceLocation.Column)
            {
                return;
            }

            related.Add(ToSpan(location, fallbackLength));
        }

        private static IReadOnlyList<SemanticSourceSpan> SortAndDeduplicate(
            IEnumerable<SemanticSourceSpan> spans)
        {
            var result = new List<SemanticSourceSpan>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var span in spans)
            {
                var key = $"{span.Uri}|{span.Line}:{span.Column}:{span.EndLine}:{span.EndColumn}";
                if (seen.Add(key))
                {
                    result.Add(span);
                }
            }

            result.Sort((left, right) =>
            {
                var uriCompare = string.CompareOrdinal(left.Uri, right.Uri);
                if (uriCompare != 0)
                {
                    return uriCompare;
                }

                var lineCompare = left.Line.CompareTo(right.Line);
                return lineCompare != 0
                    ? lineCompare
                    : left.Column.CompareTo(right.Column);
            });
            return result;
        }

        private ModuleImportInfo? FindImportAt(int line, int column)
        {
            foreach (var import in file.Imports)
            {
                if (!import.IsDynamic && import.ContainsPosition(line, column))
                {
                    return import;
                }
            }

            return null;
        }

        private bool IsTokenAt(int tokenIndex, SourceLocation location)
        {
            var token = _tokens[tokenIndex];
            return token.Line - 1 == location.Line && token.Column == location.Column;
        }

        private bool IsModuleAliasDeclaration(SourceLocation location)
        {
            return file.Imports.Any(import =>
                !string.IsNullOrEmpty(import.ModuleAlias) &&
                SameLocation(import.ModuleAliasLocation, location));
        }

        private static bool SameLocation(SourceLocation left, SourceLocation right)
        {
            return left.Uri == right.Uri &&
                   left.Line == right.Line &&
                   left.Column == right.Column;
        }

        private static SymbolInfo CreateAliasSymbol(
            ModuleImportInfo import,
            ImportSpecifierInfo specifier,
            SymbolInfo? export)
        {
            return new SymbolInfo
            {
                Name = specifier.Alias,
                Kind = export?.Kind ?? SymbolKind.Variable,
                Type = export?.Type,
                Location = specifier.AliasLocation,
                Documentation = export?.Documentation ?? $"Imported from {import.ModuleName}",
                Parent = export?.Parent,
                AccessModifier = export?.AccessModifier ?? AccessModifier.Public,
                IsStatic = export?.IsStatic ?? false,
                BaseClassName = export?.BaseClassName,
                InterfaceNames = export?.InterfaceNames.ToList() ?? [],
                MixinNames = export?.MixinNames.ToList() ?? [],
                IsInterface = export?.IsInterface ?? false,
                IsAbstract = export?.IsAbstract ?? false,
                IsMixin = export?.IsMixin ?? false,
                HasExplicitTypeAnnotation = export?.HasExplicitTypeAnnotation ?? false,
                GenericParameters = export?.GenericParameters.ToList() ?? [],
                Parameters = export?.Parameters.ToList() ?? [],
                Members = export?.Members ?? new Dictionary<string, SymbolInfo>()
            };
        }

        private static SymbolInfo CreateModuleAliasSymbol(ModuleImportInfo import)
        {
            return new SymbolInfo
            {
                Name = import.ModuleAlias ?? string.Empty,
                Kind = SymbolKind.Variable,
                Type = "module",
                Location = import.ModuleAliasLocation,
                Documentation = $"Imported module: {import.ModuleName}"
            };
        }
    }
}
