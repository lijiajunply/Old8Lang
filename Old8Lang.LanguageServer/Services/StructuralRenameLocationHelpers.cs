using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LangParser;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>结构化重命名的位置收集、元组/record 形状解析与文本替换辅助。</summary>
internal static class StructuralRenameLocationHelpers
{
    internal static void AddCallStructuralLocations(
        IReadOnlyList<NamedArgument>? namedArgs,
        IReadOnlyList<ObjectInitializerMember>? initializers,
        string? callClassKey,
        string targetClassKey,
        string oldName,
        string fileUri,
        Dictionary<string, List<SourceLocation>> grouped)
    {
        if (string.IsNullOrEmpty(callClassKey) ||
            !string.Equals(callClassKey, targetClassKey, StringComparison.Ordinal))
        {
            return;
        }

        if (namedArgs != null)
        {
            foreach (var named in namedArgs)
            {
                if (string.Equals(named.Name, oldName, StringComparison.Ordinal))
                {
                    AddPosition(grouped, fileUri, named.Position, oldName);
                }
            }
        }

        if (initializers != null)
        {
            foreach (var init in initializers)
            {
                if (string.Equals(init.Name, oldName, StringComparison.Ordinal))
                {
                    AddPosition(grouped, fileUri, init.Position, oldName);
                }
            }
        }
    }

    internal static bool FinalizeGrouped(
        Dictionary<string, List<SourceLocation>> grouped,
        DocumentParseResult currentDocument,
        string currentUri,
        WorkspaceIndex? workspaceIndex,
        string newName,
        out string reason)
    {
        _ = currentUri;
        reason = string.Empty;
        if (grouped.Count == 0 || grouped.Values.All(list => list.Count == 0))
        {
            reason = "没有找到可安全重命名的位置";
            return false;
        }

        // 只读文件或版本已变化时拒绝
        foreach (var (fileUri, locations) in grouped)
        {
            if (locations.Count == 0)
            {
                continue;
            }

            if (TryGetFilePath(fileUri) is { } path)
            {
                try
                {
                    if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
                    {
                        reason = $"文件只读，无法应用重命名：{path}";
                        return false;
                    }
                }
                catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                    // 忽略路径/属性访问失败，后续编辑协调器会再次校验
                }
            }

            // 编辑协调器会在应用时再次校验文件版本；只读文件已在上方拒绝。
        }

        // 临时快照语法回检：应用编辑后不能引入解析错误
        foreach (var (fileUri, locations) in grouped)
        {
            var text = GetDocumentText(fileUri, currentDocument, workspaceIndex);
            if (text == null)
            {
                continue;
            }

            var edited = ApplyReplacements(text, locations, newName);
            if (edited == null)
            {
                reason = "重命名编辑范围无效";
                return false;
            }

            var parsed = Semantic.StaticSemanticFrontend.Parse(edited, fileUri, TryGetFilePath(fileUri));
            if (parsed.Error != null)
            {
                reason = $"重命名后会引入语法错误：{parsed.Error.Code} {parsed.Error.Message}";
                return false;
            }
        }

        foreach (var key in grouped.Keys.ToList())
        {
            grouped[key] = [.. grouped[key]
                .GroupBy(l => $"{l.Line}:{l.Column}")
                .Select(g => g.First())
                .OrderBy(l => l.Line)
                .ThenBy(l => l.Column)];
            if (grouped[key].Count == 0)
            {
                grouped.Remove(key);
            }
        }

        if (grouped.Count == 0)
        {
            reason = "没有找到可安全重命名的位置";
            return false;
        }

        return true;
    }

    internal static string? GetDocumentText(string fileUri, DocumentParseResult currentDocument, WorkspaceIndex? workspaceIndex)
    {
        if (string.Equals(fileUri, currentDocument.Uri, StringComparison.Ordinal))
        {
            return currentDocument.Text;
        }

        if (workspaceIndex == null)
        {
            return null;
        }

        return workspaceIndex.GetFiles().FirstOrDefault(f => f.Uri == fileUri)?.Text;
    }

    internal static string? ApplyReplacements(string text, List<SourceLocation> locations, string newName)
    {
        var lineStarts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') lineStarts.Add(i + 1);
        }

        var spans = new List<(int Start, int End)>();
        foreach (var location in locations)
        {
            if (location.Line < 0 || location.Line >= lineStarts.Count || location.Column < 0)
            {
                return null;
            }

            var start = lineStarts[location.Line] + location.Column;
            var end = start + Math.Max(0, location.EndColumn - location.Column);
            if (start < 0 || end > text.Length || start > end)
            {
                return null;
            }

            spans.Add((start, end));
        }

        spans.Sort((a, b) => b.Start.CompareTo(a.Start));
        var result = text;
        foreach (var (start, end) in spans)
        {
            result = result[..start] + newName + result[end..];
        }

        return result;
    }

    internal static List<(string Uri, DocumentParseResult Document)> GetRelevantDocuments(
        DocumentParseResult currentDocument,
        string currentUri,
        WorkspaceIndex? workspaceIndex)
    {
        var result = new List<(string Uri, DocumentParseResult Document)>();
        if (workspaceIndex == null)
        {
            result.Add((currentUri, currentDocument));
            return result;
        }

        var files = workspaceIndex.GetFiles();
        var currentFile = files.FirstOrDefault(f => f.Uri == currentUri);
        var currentProject = currentFile == null ? null : ProjectContextResolver.Resolve(currentFile.FilePath, workspaceIndex.Roots);

        foreach (var file in files)
        {
            var relevant = file.Uri == currentUri;
            if (!relevant && currentFile != null)
            {
                var project = ProjectContextResolver.Resolve(file.FilePath, workspaceIndex.Roots);
                if (!string.IsNullOrEmpty(currentProject?.Key) &&
                    string.Equals(project.Key, currentProject.Key, StringComparison.OrdinalIgnoreCase))
                {
                    relevant = true;
                }
                else if (string.IsNullOrEmpty(currentProject?.Key) &&
                         !string.IsNullOrEmpty(currentFile.FilePath) &&
                         !string.IsNullOrEmpty(file.FilePath) &&
                         string.Equals(Path.GetDirectoryName(file.FilePath), Path.GetDirectoryName(currentFile.FilePath), StringComparison.OrdinalIgnoreCase))
                {
                    relevant = true;
                }
            }

            if (!relevant)
            {
                continue;
            }

            var document = file.Uri == currentUri
                ? currentDocument
                : new DocumentParseResult
                {
                    Uri = file.Uri,
                    Text = file.Text,
                    Version = file.Version,
                    DocumentVersion = file.DocumentVersion,
                    Tokens = file.Tokens,
                    Ast = file.Ast,
                    SymbolTable = file.Symbols,
                    RootScope = file.RootScope,
                    Diagnostics = []
                };
            result.Add((file.Uri, document));
        }

        if (!result.Any(r => r.Uri == currentUri))
        {
            result.Insert(0, (currentUri, currentDocument));
        }

        return result;
    }

    internal static string? ResolveClassKey(
        string? typeName,
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex,
        string fileUri)
    {
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return null;
        }

        var symbol = TypeResolver.ResolveTypeSymbol(typeName, document.SymbolTable, workspaceIndex, fileUri);
        if (symbol == null || symbol.IsSynthetic || symbol.Kind != SymbolKind.Class)
        {
            return null;
        }

        return ClassIdentity(symbol);
    }

    internal static string? ResolveConstructedClassKey(
        string calleeName,
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex,
        string fileUri)
    {
        var symbol = TypeResolver.ResolveTypeSymbol(calleeName, document.SymbolTable, workspaceIndex, fileUri);
        if (symbol is { Kind: SymbolKind.Class, IsSynthetic: false })
        {
            return ClassIdentity(symbol);
        }

        if (document.SymbolTable != null &&
            document.SymbolTable.TryGetValue(calleeName, out var direct) &&
            direct is { Kind: SymbolKind.Class })
        {
            return ClassIdentity(direct);
        }

        return null;
    }

    internal static string ClassIdentity(SymbolInfo symbol) =>
        $"{symbol.Location.Uri}|{symbol.Location.Line}:{symbol.Location.Column}|{symbol.Name}";

    internal static int FindNamedTupleFieldIndex(string canonicalShape, string fieldName)
    {
        // canonicalShape 形如 tuple(x:int,y:string)
        var inner = canonicalShape["tuple(".Length..^1];
        var parts = SplitTopLevel(inner);
        for (var i = 0; i < parts.Count; i++)
        {
            var colon = parts[i].IndexOf(':');
            if (colon > 0 && string.Equals(parts[i][..colon].Trim(), fieldName, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    internal static List<string> SplitTopLevel(string inner)
    {
        var result = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < inner.Length; i++)
        {
            var c = inner[i];
            if (c is '(' or '<' or '[' or '{') depth++;
            else if (c is ')' or '>' or ']' or '}') depth--;
            else if (c == ',' && depth == 0)
            {
                result.Add(inner[start..i]);
                start = i + 1;
            }
        }

        result.Add(inner[start..]);
        return result;
    }

    internal static string CanonicalTupleShape(string raw)
    {
        var text = raw.Trim();
        while (text.EndsWith('?'))
        {
            text = text[..^1].Trim();
        }

        if (text.StartsWith("static ", StringComparison.Ordinal))
        {
            text = text["static ".Length..].Trim();
        }

        if (!text.StartsWith("tuple(", StringComparison.OrdinalIgnoreCase) || !text.EndsWith(')'))
        {
            return text.Replace(" ", string.Empty);
        }

        var inner = text["tuple(".Length..^1];
        var parts = SplitTopLevel(inner)
            .Select(p =>
            {
                var colon = p.IndexOf(':');
                if (colon > 0)
                {
                    return p[..colon].Trim() + ":" + p[(colon + 1)..].Trim();
                }

                return p.Trim();
            });
        return "tuple(" + string.Join(",", parts) + ")";
    }

    internal static bool IsNamedArgumentKey(List<LangToken> tokens, int index)
    {
        if (index + 1 >= tokens.Count || tokens[index + 1].Type != LangTokenType.Colon || index == 0)
        {
            return false;
        }

        return tokens[index - 1].Type is LangTokenType.LeftParen or LangTokenType.LeftBrace or LangTokenType.Comma;
    }

    internal static bool IsWithUpdateKey(List<LangToken> tokens, int index)
    {
        if (index + 1 >= tokens.Count || tokens[index + 1].Type != LangTokenType.Assignment)
        {
            return false;
        }

        for (var i = index - 1; i >= 0 && i >= index - 8; i--)
        {
            if (tokens[i].Type == LangTokenType.With)
            {
                return true;
            }

            if (tokens[i].Type is LangTokenType.Dot or LangTokenType.Identifier or LangTokenType.RightParen)
            {
            }
        }

        return false;
    }

    internal static void AddPosition(
        Dictionary<string, List<SourceLocation>> grouped,
        string uri,
        SourcePosition position,
        string name)
    {
        if (position.Line <= 0)
        {
            return;
        }

        var line = position.Line - 1;
        var column = Math.Max(0, position.Column);
        AddLocation(grouped, new SourceLocation
        {
            Uri = uri,
            Line = line,
            Column = column,
            EndLine = line,
            EndColumn = column + name.Length
        });
    }

    internal static void AddLocation(
        Dictionary<string, List<SourceLocation>> grouped,
        SourceLocation location)
    {
        if (!grouped.TryGetValue(location.Uri, out var list))
        {
            list = [];
            grouped[location.Uri] = list;
        }

        if (!list.Any(existing => existing.Line == location.Line && existing.Column == location.Column))
        {
            list.Add(location);
        }
    }

    internal static int GetNodeLine(object node)
    {
        var position = GetPosition(node);
        return position.Line;
    }

    internal static int GetNodeColumn(object node)
    {
        var position = GetPosition(node);
        return position.Column;
    }

    internal static SourcePosition GetPosition(object node)
    {
        if (node is LangExpression expr)
        {
            return expr.Position;
        }

        if (node is OldStatement statement)
        {
            return statement.Position;
        }

        if (node is ClassSyntax cls)
        {
            return cls.Position;
        }

        return default;
    }

    internal static string? TryGetFilePath(string uri)
    {
        if (!uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            return DocumentUriPaths.ToFilePath(uri);
        }
        catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
            return null;
        }
    }

    internal static IEnumerable<object> WalkAst(object root)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (!visited.Add(current))
            {
                continue;
            }

            if (!StructuralRenameAstTraversal.IsAstContainer(current))
            {
                continue;
            }

            yield return current;

            foreach (var child in StructuralRenameAstTraversal.EnumerateChildren(current))
            {
                if (child != null && StructuralRenameAstTraversal.IsAstContainer(child))
                {
                    stack.Push(child);
                }
            }
        }
    }
}
