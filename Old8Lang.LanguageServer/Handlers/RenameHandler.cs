using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.LangParser;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 重命名处理器 - 顶层符号在索引完整且目标唯一时跨文件重命名；局部符号保持作用域内精确重命名。
/// </summary>
public class RenameHandler(DocumentManager documentManager, WorkspaceIndex? workspaceIndex = null) : IRenameHandler
{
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
        var document = _documentManager.GetDocument(uri);

        if (document?.SymbolTable == null || document.Tokens == null)
        {
            return Task.FromResult<WorkspaceEdit?>(null);
        }

        if (!IsValidIdentifier(request.NewName))
        {
            return Task.FromResult<WorkspaceEdit?>(null);
        }

        var line = (int)request.Position.Line;
        var column = (int)request.Position.Character;
        var effectiveWorkspace = workspaceIndex ?? _documentManager.WorkspaceIndex;

        var symbol = SymbolFinder.FindSymbolAtPosition(document, line, column, effectiveWorkspace);
        var symbolName = symbol?.Name ?? SymbolFinder.FindIdentifierNameAtPosition(document, line, column);

        if (symbolName == null)
        {
            return Task.FromResult<WorkspaceEdit?>(null);
        }

        // 顶层符号跨文件重命名：要求索引完整、目标声明唯一且所有引用可证明绑定到同一目标。
        if (effectiveWorkspace != null && (symbol == null || symbol.IsTopLevel))
        {
            var crossFileEdit = BuildCrossFileRename(
                document, symbol, symbolName, request.NewName, effectiveWorkspace);
            return Task.FromResult(crossFileEdit);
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
            grouped, request.NewName, document, uri));
    }

    private WorkspaceEdit? BuildCrossFileRename(
        DocumentParseResult document,
        SymbolInfo? symbol,
        string symbolName,
        string newName,
        WorkspaceIndex workspace)
    {
        if (!workspace.TryGetIndexCompleteness(out _))
        {
            return null;
        }

        var files = workspace.GetFiles();

        // 目标声明必须全局唯一；同名导出/后导入覆盖/别名都会造成多个声明或歧义。
        var declarations = new List<(IndexedFile File, SymbolInfo Symbol)>();
        foreach (var file in files)
        {
            if (file.TryGetSymbol(symbolName, out var declaration) && declaration != null)
            {
                declarations.Add((file, declaration));
            }
        }

        if (declarations.Count != 1)
        {
            return null;
        }

        var targetSymbol = declarations[0].Symbol;
        if (symbol != null && !ReferencesHandler.IsSameDefinition(symbol, targetSymbol))
        {
            return null;
        }

        var grouped = new Dictionary<string, List<SourceLocation>>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            if (!TryCollectGlobalRenameLocations(file, symbolName, targetSymbol.Location, out var locations))
            {
                return null;
            }

            if (locations.Count > 0)
            {
                grouped[file.Uri] = locations
                    .OrderBy(location => location.Line)
                    .ThenBy(location => location.Column)
                    .ToList();
            }
        }

        if (grouped.Count == 0)
        {
            return null;
        }

        if (!string.Equals(symbolName, newName, StringComparison.Ordinal) &&
            HasGlobalNameConflict(files, targetSymbol, newName, grouped))
        {
            return null;
        }

        return BuildVersionedWorkspaceEdit(grouped, newName, document, document.Uri);
    }

    private static bool HasGlobalNameConflict(
        IReadOnlyList<IndexedFile> files,
        SymbolInfo targetSymbol,
        string newName,
        Dictionary<string, List<SourceLocation>> grouped)
    {
        foreach (var file in files)
        {
            if (file.TryGetSymbol(newName, out var existing) &&
                existing != null &&
                !SymbolFinder.IsSameSymbol(existing, targetSymbol))
            {
                return true;
            }
        }

        var filesByUri = files
            .GroupBy(file => file.Uri, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        foreach (var (fileUri, locations) in grouped)
        {
            if (!filesByUri.TryGetValue(fileUri, out var file) || file.RootScope == null)
            {
                return true;
            }

            foreach (var location in locations)
            {
                var scope = file.RootScope.FindInnermostScope(location.Line, location.Column);
                var resolved = scope.Resolve(newName, location.Line, location.Column);
                if (resolved != null && !SymbolFinder.IsSameSymbol(resolved, targetSymbol))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 收集单文件中绑定到唯一顶层目标的名称出现位置。
    /// 若遇到成员访问、导入语句、无法解析的绑定或与局部符号的歧义，返回 false 让整个跨文件改写作废。
    /// </summary>
    private static bool TryCollectGlobalRenameLocations(
        IndexedFile file,
        string symbolName,
        SourceLocation definition,
        out List<SourceLocation> locations)
    {
        locations = [];
        if (file.Tokens.Count == 0)
        {
            return true;
        }

        if (file.RootScope == null)
        {
            return false;
        }

        var tokens = file.Tokens;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Type != LangTokenType.Identifier || token.Value != symbolName)
            {
                continue;
            }

            var line = token.Line - 1;
            var column = token.Column;
            var tokenLocation = new SourceLocation
            {
                Uri = file.Uri,
                Line = line,
                Column = column,
                EndLine = line,
                EndColumn = column + token.Value.Length
            };

            if (IsSameLocation(tokenLocation, definition))
            {
                locations.Add(tokenLocation);
                continue;
            }

            // 成员访问同名无法证明指向目标顶层符号，按未解析引用处理并拒绝跨文件改写。
            if (i > 0 && tokens[i - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot)
            {
                return false;
            }

            // 命名参数键 / 参数声明的名称位置不是对目标的引用。
            if (IsNamedArgumentKey(tokens, i))
            {
                continue;
            }

            // 导入语句中的同名项可能来自其他模块或别名绑定，不能按文本级同名改写。
            if (LineContainsImportKeyword(tokens, i))
            {
                return false;
            }

            var innermost = file.RootScope.FindInnermostScope(line, column);
            var resolved = innermost.Resolve(symbolName, line, column);
            if (resolved != null)
            {
                if (IsSameLocation(resolved.Location, definition))
                {
                    locations.Add(tokenLocation);
                }

                // 已解析到局部变量/参数/成员等其它符号：属于确有绑定的局部遮蔽，保持不动。
                continue;
            }

            if (IsLocalDeclarationAt(innermost, symbolName, line, column))
            {
                continue;
            }

            locations.Add(tokenLocation);
        }

        return true;
    }

    private static bool LineContainsImportKeyword(List<LangToken> tokens, int index)
    {
        var targetLine = tokens[index].Line;
        for (var i = index - 1; i >= 0 && tokens[i].Line == targetLine; i--)
        {
            if (tokens[i].Type is LangTokenType.Import or LangTokenType.From)
            {
                return true;
            }
        }

        for (var i = index + 1; i < tokens.Count && tokens[i].Line == targetLine; i++)
        {
            if (tokens[i].Type is LangTokenType.Import or LangTokenType.From)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNamedArgumentKey(List<LangToken> tokens, int index)
    {
        if (index + 1 >= tokens.Count || tokens[index + 1].Type != LangTokenType.Colon || index == 0)
        {
            return false;
        }

        return tokens[index - 1].Type is LangTokenType.LeftParen or LangTokenType.LeftBrace or LangTokenType.Comma;
    }

    private static bool IsLocalDeclarationAt(SymbolScope innermost, string name, int line, int column)
    {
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

    private WorkspaceEdit BuildVersionedWorkspaceEdit(
        Dictionary<string, List<SourceLocation>> grouped,
        string newName,
        DocumentParseResult currentDocument,
        string currentUri)
    {
        var changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>();
        var documentChanges = new List<TextDocumentEdit>();

        foreach (var (fileUri, locations) in grouped)
        {
            var edits = locations.Select(location => new TextEdit
            {
                Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range
                {
                    Start = new Position(location.Line, location.Column),
                    End = new Position(location.EndLine, location.EndColumn)
                },
                NewText = newName
            }).ToList();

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

        if (name!.Length == 0 || !(char.IsLetter(name[0]) || name[0] == '_'))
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
