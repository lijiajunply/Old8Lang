using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>只读语义模型的侧车状态：为单个打开文档建立 token 级语义出现与绑定解析。</summary>
internal sealed class SidecarState(
    DocumentParseResult document,
    WorkspaceIndex? workspaceIndex,
    BindingResolver resolver,
    IndexedFile file,
    SemanticTypeInferenceSnapshot inference,
    HashSet<string> builtInSymbolNames)
{
    private readonly List<LangToken> _tokens = document.Tokens ?? [];

    internal List<LangToken> Tokens => _tokens;
    internal IndexedFile File => file;
    internal WorkspaceIndex? WorkspaceIndex => workspaceIndex;
    internal BindingResolver Resolver => resolver;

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
        var isCall = this.IsCallToken(tokenIndex);

        var relatedLocations = new List<SemanticSourceSpan>();
        var candidates = new List<SemanticCallCandidate>();

        if (resolution.Source == SemanticBindingSource.BuiltIn)
        {
            if (isCall)
            {
                var arguments = this.GetCallArguments(tokenIndex);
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
                    [.. arguments.Select(_ => (int?)null)]));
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
            var typeEvidence = this.BuildTypeEvidence(symbol, resolution.Source, inference);
            this.AddRelated(relatedLocations, symbol.Location, symbol.Name.Length, location);
            foreach (var related in resolution.RelatedSymbols)
            {
                this.AddRelated(relatedLocations, related.Location, related.Name.Length, location);
            }

            var unknownReason = resolution.UnknownReason;
            var unknownMessage = resolution.Reason;
            var diagnosticCode = resolution.DiagnosticCode;
            var isMemberCall = CallResolutionService.IsMemberCallToken(_tokens, tokenIndex);

            if (isCall)
            {
                var arguments = this.GetCallArguments(tokenIndex);
                var targetSymbol = this.ResolveCallTarget(symbol, resolution.Source);
                if (targetSymbol == null)
                {
                    unknownReason = SemanticUnknownReason.NonCallableTarget;
                    unknownMessage = $"符号 '{name}' 不是可调用目标（实际为 {symbol.Kind}）。";
                    candidates.Add(this.BuildSymbolCandidate(
                        symbol,
                        isMemberCall,
                        arguments,
                        SemanticCandidateStatus.Rejected,
                        SemanticUnknownReason.NonCallableTarget,
                        "同名绑定不是可调用目标"));
                }
                else if (targetSymbol.Kind == SymbolKind.Class && !isMemberCall)
                {
                    candidates.Add(this.BuildClassCandidate(targetSymbol, arguments));
                    this.AddSameProjectRejectedCandidates(
                        candidates,
                        name,
                        resolution.ReferenceIdentity,
                        false,
                        arguments);
                }
                else
                {
                    candidates.Add(this.BuildSymbolCandidate(
                        targetSymbol,
                        isMemberCall || resolution.Source is SemanticBindingSource.Member or SemanticBindingSource.ModuleAliasMember,
                        arguments,
                        SemanticCandidateStatus.Selected,
                        unknownReason,
                        unknownReason == SemanticUnknownReason.SpeculativeBinding
                            ? resolution.Reason ?? "按同项目唯一同名顶层声明推测"
                            : "当前绑定目标"));
                    this.AddSameProjectRejectedCandidates(
                        candidates,
                        name,
                        resolution.ReferenceIdentity,
                        isMemberCall,
                        arguments);
                }
            }
            else if (resolution.Source == SemanticBindingSource.Speculative)
            {
                candidates.Add(this.BuildSymbolCandidate(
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
                this.SortAndDeduplicate(relatedLocations));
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
            var arguments = isCall ? this.GetCallArguments(tokenIndex) : [];
            foreach (var candidateSymbol in resolution.Candidates)
            {
                candidates.Add(this.BuildSymbolCandidate(
                    candidateSymbol,
                    false,
                    arguments,
                    semanticCandidateStatus: SemanticCandidateStatus.Ambiguous,
                    unknownReason: SemanticUnknownReason.AmbiguousBinding,
                    reason: "同项目同名候选，无法唯一确定"));
                this.AddRelated(relatedLocations, candidateSymbol.Location, candidateSymbol.Name.Length, location);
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
            this.SortAndDeduplicate(relatedLocations));
    }

    internal SidecarResolution ResolveToken(int tokenIndex)
    {
        var token = _tokens[tokenIndex];
        var line = Math.Max(0, token.Line - 1);
        var column = token.Column;

        if (token.Type is LangTokenType.This or LangTokenType.Super)
        {
            var special = SymbolFinder.FindSymbolAtPosition(document, line, column, workspaceIndex);
            return special == null
                ? this.Unresolved(
                    SemanticUnknownReason.NoBinding,
                    $"未找到 {token.Value} 对应的类符号。",
                    DiagnosticCodes.UndefinedSymbol)
                : this.Bound(special, SemanticBindingSource.Member);
        }

        if (token.Type != LangTokenType.Identifier)
        {
            return this.NonReference();
        }

        if (ReadOnlySemanticModelBuilder.IsNamedArgumentKey(_tokens, tokenIndex) &&
            NamedArgumentShorthandBindings.Find(file, tokenIndex) is null &&
            !ReadOnlySemanticModelBuilder.IsDeclarationAt(file, token.Value, line, column))
        {
            return this.NonReference();
        }

        var import = SemanticImportLocationHelpers.FindImportAt(file, line, column);
        if (import != null)
        {
            return ResolveImportToken(import, tokenIndex);
        }

        if (tokenIndex > 0 &&
            _tokens[tokenIndex - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot)
        {
            var aliasMember = this.ResolveModuleAliasMember(tokenIndex);
            if (aliasMember != null)
            {
                return aliasMember;
            }

            var importedMember = this.ResolveImportedMember(tokenIndex);
            if (importedMember != null)
            {
                return importedMember;
            }

            var member = SymbolFinder.FindSymbolAtPosition(document, line, column, workspaceIndex);
            if (member != null)
            {
                return this.Bound(member, SemanticBindingSource.Member);
            }

            var analyzer = new MemberChainAnalyzer(
                document,
                new Position(line, column),
                workspaceIndex);
            var chain = analyzer.AnalyzeChainAtDotIndex(tokenIndex - 1);
            var isUnknownDynamicTarget = chain is not null &&
                chain.TargetType.IsSynthetic &&
                chain.TargetType.Name == "any" &&
                chain.TargetType.Location.Uri == BuiltInTypeMemberCompletionProvider.SyntheticUri;
            return chain == null || isUnknownDynamicTarget
                ? this.Unresolved(
                    SemanticUnknownReason.TargetTypeUnknown,
                    $"接收者类型未知，无法解析成员 '{token.Value}'。",
                    null)
                : this.Unresolved(
                    SemanticUnknownReason.NoBinding,
                    $"类型 '{chain.TargetType.Name}' 上没有成员 '{token.Value}'。",
                    DiagnosticCodes.UndefinedSymbol);
        }

        var local = SymbolFinder.FindSymbolAtPosition(document, line, column, workspaceIndex);
        if (local != null)
        {
            if (SemanticImportLocationHelpers.IsModuleAliasDeclaration(file, local.Location))
            {
                var importForAlias = file.Imports.FirstOrDefault(candidate =>
                    !string.IsNullOrEmpty(candidate.ModuleAlias) &&
                    SemanticImportLocationHelpers.SameLocation(candidate.ModuleAliasLocation, local.Location));
                return this.Bound(
                    local,
                    SemanticBindingSource.ModuleAlias,
                    import: importForAlias,
                    reason: $"模块别名 '{local.Name}'");
            }

            var source = local.IsTopLevel &&
                         string.Equals(local.Location.Uri, file.Uri, StringComparison.Ordinal)
                ? SemanticBindingSource.TopLevel
                : SemanticBindingSource.Local;
            return this.Bound(local, source);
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
            return this.Bound(
                candidates[0],
                SemanticBindingSource.Speculative,
                isSpeculative: true,
                reason: "未找到显式 import；按同项目唯一同名顶层声明推测。",
                unknownReason: SemanticUnknownReason.SpeculativeBinding,
                diagnosticCode: DiagnosticCodes.SpeculativeBinding);
        }

        if (candidates.Count > 1)
        {
            var resolution = this.Unresolved(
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

        return this.Unresolved(
            SemanticUnknownReason.NoBinding,
            $"未定义的符号 '{name}'",
            DiagnosticCodes.UndefinedSymbol);
    }

    private SidecarResolution ResolveImportToken(ModuleImportInfo import, int tokenIndex)
    {
        var token = _tokens[tokenIndex];
        foreach (var specifier in import.Specifiers)
        {
            if (SemanticImportLocationHelpers.IsTokenAt(_tokens, tokenIndex, specifier.NameLocation))
            {
                var target = resolver.ResolveImport(file, import);
                if (target.TargetFile != null &&
                    target.TargetFile.Symbols.TryGetValue(specifier.Name, out var export) &&
                    export != null)
                {
                    return this.Bound(export, SemanticBindingSource.ImportedExport, import: import);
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

                return this.Unresolved(
                    SemanticUnknownReason.NoBinding,
                    $"导入模块 '{import.ModuleName}' 未解析或缺少导出 '{specifier.Name}'。",
                    DiagnosticCodes.UndefinedSymbol);
            }

            if (SemanticImportLocationHelpers.IsTokenAt(_tokens, tokenIndex, specifier.AliasLocation))
            {
                if (!specifier.HasExplicitAlias)
                {
                    var target = resolver.ResolveImport(file, import);
                    if (target.TargetFile != null &&
                        target.TargetFile.Symbols.TryGetValue(specifier.Name, out var export) &&
                        export != null)
                    {
                        return this.Bound(export, SemanticBindingSource.ImportedExport, import: import);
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

                    return this.Unresolved(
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

                var aliasSymbol = SemanticImportLocationHelpers.CreateAliasSymbol(import, specifier, aliasExport);
                var resolution = this.Bound(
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

        if (import.ModuleAlias != null && SemanticImportLocationHelpers.IsTokenAt(_tokens, tokenIndex, import.ModuleAliasLocation))
        {
            return this.Bound(
                SemanticImportLocationHelpers.CreateModuleAliasSymbol(import),
                SemanticBindingSource.ModuleAlias,
                import: import,
                reason: $"模块别名 '{token.Value}'，模块 '{import.ModuleName}'。");
        }

        return this.NonReference();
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
                    var aliasSymbol = SemanticImportLocationHelpers.CreateAliasSymbol(import, specifier, export);
                    var aliasResolution = this.Bound(
                        aliasSymbol,
                        SemanticBindingSource.ImportAlias,
                        import: import,
                        referenceIdentity: BindingResult.BuildIdentity(export),
                        reason: $"导入别名 '{specifier.Alias}'，目标为 {BindingResult.BuildIdentity(export)}。");
                    aliasResolution.RelatedSymbols.Add(export);
                    return aliasResolution;
                }

                return this.Bound(export, SemanticBindingSource.ImportedExport, import: import);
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
                return this.Bound(plainExport, SemanticBindingSource.ImportedExport, import: import);
            }
        }

        return null;
    }
}
