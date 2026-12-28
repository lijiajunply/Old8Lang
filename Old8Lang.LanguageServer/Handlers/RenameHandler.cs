using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.LangParser;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 重命名处理器 - 顶层符号在索引完整且目标唯一时跨文件重命名；局部符号保持作用域内精确重命名。
/// </summary>
public class RenameHandler(DocumentManager documentManager, WorkspaceIndex? workspaceIndex = null) : IRenameHandler
{
    // 只有全局保留关键字禁止作为改名目标；get/set/init/nameof/dsl 等上下文词仍可作标识符
    private static readonly HashSet<string> KeywordNames = Enum.GetNames<KeywordType>()
        .Select(name => name.ToLowerInvariant())
        .ToHashSet(StringComparer.Ordinal);

    private readonly DocumentManager _documentManager = documentManager;

    public RenameRegistrationOptions GetRegistrationOptions(
        RenameCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new RenameRegistrationOptions
        {
            DocumentSelector = TextDocumentSelector.ForLanguage("old8lang"),
            PrepareProvider = false
        };
    }

    public Task<WorkspaceEdit?> Handle(RenameParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri.ToString();
        var pendingUris = _documentManager.GetPendingUpdateUris();
        var document = _documentManager.GetDocument(uri);

        if (document?.SymbolTable == null || document.Tokens == null)
        {
            return Task.FromResult<WorkspaceEdit?>(null);
        }

        if (!IsValidIdentifier(request.NewName))
        {
            return Task.FromResult<WorkspaceEdit?>(null);
        }

        var line = request.Position.Line;
        var column = request.Position.Character;
        var effectiveWorkspace = workspaceIndex ?? _documentManager.WorkspaceIndex;

        var shorthandResolver = BindingResolver.ForDocument(document, effectiveWorkspace);
        var shorthandFile = shorthandResolver.FindFileByUri(uri);
        var shorthandIndex = document.Tokens.FindIndex(token => token.Line - 1 == line &&
            column >= token.Column && column < token.Column + token.Value.Length);
        if (shorthandFile is not null && NamedArgumentShorthandBindings.Find(shorthandFile, shorthandIndex) is not null)
        {
            var value = NamedArgumentShorthandBindings.ResolveValue(shorthandResolver, shorthandFile, shorthandIndex);
            var label = NamedArgumentShorthandBindings.ResolveLabel(document, effectiveWorkspace, shorthandIndex);
            // 两个独立身份共享光标位置时先展开；同一合法绑定可同时改名并保留简写。
            if (value is null || value.IsSpeculative || label is null || value.Identity != BindingResult.BuildIdentity(label))
                return Task.FromResult<WorkspaceEdit?>(null);
        }

        // 第三阶段新增符号位置：record 字段（含 with/对象初始化器/命名参数）与具名元组字段
        var structuralStatus = StructuralRenameService.TryPlan(
            document, line, column, uri, request.NewName, effectiveWorkspace,
            out var structuralLocations, out _);
        if (structuralStatus == StructuralRenameService.PlanStatus.Rejected)
        {
            return Task.FromResult<WorkspaceEdit?>(null);
        }

        if (structuralStatus == StructuralRenameService.PlanStatus.Planned)
        {
            if (document.DocumentVersion is { } currentVersion &&
                document.Version > 0 &&
                _documentManager.GetLatestDocumentVersion(uri) is { } latestVersion &&
                latestVersion != currentVersion)
            {
                return Task.FromResult<WorkspaceEdit?>(null);
            }

            return Task.FromResult<WorkspaceEdit?>(BuildVersionedWorkspaceEdit(
                structuralLocations, request.NewName, document, uri, renameLabel: true, pendingUris: pendingUris));
        }

        // 受限参数改名：仅当目标为非导出、无逃逸的顶层函数参数时允许；
        // 任一不确定/未解析绑定或冲突整组拒绝并保持零编辑，不回退到宽泛重命名。
        var parameterPlan = ChangeSignatureAnalyzer.PlanParameterRenameAtCursor(
            document, line, column, request.NewName, effectiveWorkspace);
        if (parameterPlan.IsApplicable)
        {
            if (!parameterPlan.IsAllowed || parameterPlan.Locations.Count == 0)
            {
                return Task.FromResult<WorkspaceEdit?>(null);
            }

            var parameterLocations = parameterPlan.Locations
                .GroupBy(location => location.Uri, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group.OrderBy(location => location.Line)
                        .ThenBy(location => location.Column)
                        .ToList(),
                    StringComparer.Ordinal);
            return Task.FromResult<WorkspaceEdit?>(BuildVersionedWorkspaceEdit(
                parameterLocations, request.NewName, document, uri, renameLabel: true, target: parameterPlan.Parameter,
                pendingUris: pendingUris));
        }

        var symbol = SymbolFinder.FindSymbolAtPosition(document, line, column, effectiveWorkspace);
        var symbolName = symbol?.Name ?? SymbolFinder.FindIdentifierNameAtPosition(document, line, column);

        if (symbolName == null)
        {
            return Task.FromResult<WorkspaceEdit?>(null);
        }

        var resolver = BindingResolver.ForDocument(document, effectiveWorkspace);
        var currentFile = resolver.FindFileByUri(uri);
        var binding = currentFile == null ? null : resolver.ResolveAt(currentFile, line, column);

        // import 别名 / 模块别名：仅在本文件内重命名本地绑定
        if (binding is { Kind: BindingKind.ImportAlias or BindingKind.ModuleAlias })
        {
            return Task.FromResult(BuildAliasRename(resolver, currentFile!, binding, document, uri, request.NewName, pendingUris));
        }

        // 顶层符号（本文件声明或经导入绑定到其他模块）：要求索引完整且所有引用可证明绑定到同一目标。
        if (binding != null && binding.Kind is BindingKind.TopLevel or BindingKind.ImportedExport
            or BindingKind.ModuleAliasMember or BindingKind.Speculative)
        {
            return Task.FromResult(BuildBindingRename(resolver, binding, document, uri, request.NewName, pendingUris));
        }

        if (symbol == null)
        {
            return Task.FromResult<WorkspaceEdit?>(null);
        }

        var references = SymbolFinder.FindScopedReferences(document, symbol, effectiveWorkspace);
        if (references.Count == 0 || HasNameConflict(document, symbol, request.NewName, references))
        {
            return Task.FromResult<WorkspaceEdit?>(null);
        }

        var grouped = new Dictionary<string, List<SourceLocation>>(StringComparer.Ordinal)
        {
            [uri] = references
        };
        return Task.FromResult<WorkspaceEdit?>(BuildVersionedWorkspaceEdit(
            grouped, request.NewName, document, uri, target: symbol, pendingUris: pendingUris));
    }

    private WorkspaceEdit? BuildAliasRename(
        BindingResolver resolver,
        IndexedFile currentFile,
        BindingResult binding,
        DocumentParseResult document,
        string uri,
        string newName,
        IReadOnlySet<string> pendingUris)
    {
        if (string.Equals(binding.Symbol.Name, newName, StringComparison.Ordinal))
        {
            return null;
        }

        var references = resolver.FindReferences(binding, includeDeclaration: true, restrictTo: currentFile);
        if (references.Count == 0)
        {
            return null;
        }

        foreach (var reference in references)
        {
            var resolvedNewName = resolver.ResolveNameAt(currentFile, reference.Line, reference.Column, newName);
            if (resolvedNewName != null && !resolvedNewName.HasSameIdentity(binding))
            {
                return null;
            }
        }

        var grouped = new Dictionary<string, List<SourceLocation>>(StringComparer.Ordinal)
        {
            [uri] = references
        };
        return BuildVersionedWorkspaceEdit(grouped, newName, document, uri, target: binding.Symbol, pendingUris: pendingUris);
    }

    private WorkspaceEdit? BuildBindingRename(
        BindingResolver resolver,
        BindingResult target,
        DocumentParseResult document,
        string uri,
        string newName,
        IReadOnlySet<string> pendingUris)
    {
        if (target.IsSpeculative || !target.AllowsCrossFileRewrite)
        {
            return null;
        }

        if (!resolver.TryCollectRenameLocations(target, out var grouped, out _))
        {
            return null;
        }

        if (!string.Equals(target.Symbol.Name, newName, StringComparison.Ordinal) &&
            HasBindingRenameConflict(resolver, target, grouped, newName))
        {
            return null;
        }

        return BuildVersionedWorkspaceEdit(grouped, newName, document, uri, target: target.Symbol, pendingUris: pendingUris);
    }

    private static bool HasBindingRenameConflict(
        BindingResolver resolver,
        BindingResult target,
        Dictionary<string, List<SourceLocation>> grouped,
        string newName)
    {
        foreach (var (fileUri, locations) in grouped)
        {
            var file = resolver.FindFileByUri(fileUri);
            if (file == null)
            {
                return true;
            }

            foreach (var location in locations)
            {
                var resolvedNewName = resolver.ResolveNameAt(file, location.Line, location.Column, newName);
                if (resolvedNewName != null && !resolvedNewName.HasSameIdentity(target))
                {
                    return true;
                }
            }
        }

        var targetProject = target.DefinitionFile != null ? resolver.GetProject(target.DefinitionFile) : null;
        foreach (var file in resolver.Files)
        {
            var project = resolver.GetProject(file);
            var relevant = grouped.ContainsKey(file.Uri) ||
                           file.Uri == target.Symbol.Location.Uri ||
                           (targetProject is { Key.Length: > 0 } &&
                            string.Equals(project.Key, targetProject.Key, StringComparison.OrdinalIgnoreCase));
            if (!relevant)
            {
                continue;
            }

            if (file.TryGetSymbol(newName, out var existing) &&
                existing != null &&
                !HasSameIdentity(existing, target))
            {
                return true;
            }

            foreach (var imported in resolver.GetVisibleImportedSymbols(file))
            {
                if (string.Equals(imported.Name, newName, StringComparison.Ordinal) &&
                    !HasSameIdentity(imported, target))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasSameIdentity(SymbolInfo symbol, BindingResult target)
    {
        return string.Equals(symbol.Location.Uri, target.Symbol.Location.Uri, StringComparison.Ordinal) &&
               symbol.Location.Line == target.Symbol.Location.Line &&
               symbol.Location.Column == target.Symbol.Location.Column &&
               symbol.Kind == target.Symbol.Kind &&
               string.Equals(symbol.Name, target.Symbol.Name, StringComparison.Ordinal);
    }

    private static bool HasNameConflict(
        DocumentParseResult document,
        SymbolInfo symbol,
        string newName,
        List<SourceLocation> references)
    {
        if (string.Equals(symbol.Name, newName, StringComparison.Ordinal))
        {
            return false;
        }

        if (symbol.Parent?.Members.TryGetValue(newName, out var existingMember) == true &&
            existingMember != null &&
            !SymbolFinder.IsSameSymbol(existingMember, symbol))
        {
            return true;
        }

        if (document.RootScope != null)
        {
            foreach (var reference in references)
            {
                var scope = document.RootScope.FindInnermostScope(reference.Line, reference.Column);
                var resolvedNewName = scope.Resolve(newName, reference.Line, reference.Column);
                if (resolvedNewName != null && !SymbolFinder.IsSameSymbol(resolvedNewName, symbol))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private WorkspaceEdit? BuildVersionedWorkspaceEdit(
        Dictionary<string, List<SourceLocation>> grouped,
        string newName,
        DocumentParseResult currentDocument,
        string currentUri,
        bool renameLabel = false,
        SymbolInfo? target = null,
        IReadOnlySet<string>? pendingUris = null)
    {
        var changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>();
        var documentChanges = new List<TextDocumentEdit>();
        var resolver = BindingResolver.ForDocument(currentDocument, workspaceIndex ?? _documentManager.WorkspaceIndex);

        foreach (var (fileUri, locations) in grouped)
        {
            var edits = locations.Select(location => new TextEdit
            {
                Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                    new Position(location.Line, location.Column), new Position(location.EndLine, location.EndColumn)),
                NewText = newName
            }).ToList();
            var file = resolver.FindFileByUri(fileUri);
            var hasShorthand = file is not null && locations.Any(location =>
                NamedArgumentShorthandBindings.Find(file, file.Tokens.FindIndex(token =>
                    token.Line - 1 == location.Line && token.Column == location.Column)) is not null);
            if (hasShorthand && file is not null)
            {
                if (file.HasError ||
                    pendingUris?.Contains(fileUri) == true ||
                    _documentManager.HasPendingUpdate(fileUri) ||
                    file.DocumentVersion is { } snapshotVersion &&
                    _documentManager.GetLatestDocumentVersion(fileUri) is { } latestVersion && snapshotVersion != latestVersion ||
                    file.FilePath is { } path && File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
                    return null;
                var parsed = _documentManager.GetDocument(fileUri) ?? new DocumentParseResult
                {
                    Uri = file.Uri, Text = file.Text, Tokens = file.Tokens,
                    Ast = file.Ast, SymbolTable = file.Symbols, RootScope = file.RootScope,
                    Diagnostics = []
                };
                for (var i = 0; i < locations.Count; i++)
                {
                    if (!NamedArgumentShorthandBindings.TryExpandEdit(file, parsed,
                            workspaceIndex ?? _documentManager.WorkspaceIndex, resolver, locations[i], newName,
                            renameLabel, target, out var expanded))
                        return null;
                    if (expanded is not null)
                        edits[i] = expanded;
                }
            }

            var documentUri = DocumentUri.From(fileUri);
            changes[documentUri] = edits;

            var version = fileUri == currentUri
                ? currentDocument.DocumentVersion
                : _documentManager.GetLatestDocumentVersion(fileUri);

            documentChanges.Add(new TextDocumentEdit
            {
                TextDocument = new OptionalVersionedTextDocumentIdentifier
                {
                    Uri = documentUri,
                    Version = version
                },
                Edits = new TextEditContainer(edits)
            });
        }

        return new WorkspaceEdit
        {
            Changes = changes,
            DocumentChanges = new Container<WorkspaceEditDocumentChange>(
                documentChanges.Select(change => new WorkspaceEditDocumentChange(change)))
        };
    }

    private static bool IsSameLocation(SourceLocation left, SourceLocation right)
        => left.Uri == right.Uri && left.Line == right.Line && left.Column == right.Column;

    private static bool IsValidIdentifier(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        if (name.Length == 0 || !(char.IsLetter(name[0]) || name[0] == '_'))
        {
            return false;
        }

        for (var i = 1; i < name.Length; i++)
        {
            if (!(char.IsLetterOrDigit(name[i]) || name[i] == '_'))
            {
                return false;
            }
        }

        return !KeywordNames.Contains(name);
    }
}
