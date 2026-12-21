using Newtonsoft.Json.Linq;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using LspRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;
using LspSymbolKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.SymbolKind;
using ModelSymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>Partial implementation split from CallHierarchyHandler.</summary>
public partial class CallHierarchyHandler
{

    private static IEnumerable<SymbolInfo> EnumerateCallableSymbols(IndexedFile file)
    {
        var yielded = new HashSet<SymbolInfo>(ReferenceEqualityComparer.Instance);

        if (file.RootScope != null)
        {
            foreach (var scope in file.RootScope.EnumerateAllScopes())
            {
                if (scope.OwnerSymbol is { Kind: ModelSymbolKind.Function or ModelSymbolKind.Method } owner &&
                    yielded.Add(owner))
                {
                    yield return owner;
                }
            }
        }

        foreach (var sym in file.Symbols.Values)
        {
            if (sym.Kind == ModelSymbolKind.Function && yielded.Add(sym))
            {
                yield return sym;
            }
            else if (TypeResolver.IsTypeDeclaration(sym))
            {
                foreach (var member in sym.Members.Values)
                {
                    if (member.Kind == ModelSymbolKind.Method && yielded.Add(member))
                    {
                        yield return member;
                    }
                }
            }
        }
    }

    private SymbolScope? FindScopeForSymbol(string uri, SymbolInfo symbol)
    {
        var openDoc = documentManager.GetDocument(uri);
        if (openDoc?.RootScope != null)
        {
            return FindScopeInTree(openDoc.RootScope, symbol);
        }

        var indexed = EffectiveWorkspace?.GetFiles().FirstOrDefault(f => f.Uri == uri);
        return indexed?.RootScope != null ? FindScopeInTree(indexed.RootScope, symbol) : null;
    }

    private static SymbolScope? FindScopeInTree(SymbolScope? root, SymbolInfo symbol)
    {
        if (root == null) return null;

        foreach (var scope in root.EnumerateAllScopes())
        {
            if (scope.OwnerSymbol != null && SymbolFinder.IsSameSymbol(scope.OwnerSymbol, symbol))
            {
                return scope;
            }
        }

        return null;
    }

    private static CallHierarchyItem CreateCallHierarchyItem(SymbolInfo symbol, SourceLocation? fullRange)
    {
        var selection = ToLspRange(symbol.Location);
        var range = fullRange is { EndLine: < int.MaxValue }
            ? ToLspRange(fullRange)
            : selection;

        var detail = symbol.Parent != null
            ? $"{symbol.Parent.Name}.{symbol.Name}"
            : symbol.Type;

        return new CallHierarchyItem
        {
            Name = symbol.Name,
            Kind = ConvertKind(symbol.Kind),
            Detail = detail,
            Uri = DocumentUri.From(symbol.Location.Uri),
            Range = range,
            SelectionRange = selection,
            Data = new JObject
            {
                ["name"] = symbol.Name,
                ["kind"] = symbol.Kind.ToString(),
                ["uri"] = symbol.Location.Uri,
                ["parentClass"] = symbol.Parent?.Name,
                ["line"] = symbol.Location.Line,
                ["column"] = symbol.Location.Column
            }
        };
    }

    private static LspSymbolKind ConvertKind(ModelSymbolKind kind) => kind switch
    {
        ModelSymbolKind.Method => LspSymbolKind.Method,
        ModelSymbolKind.Class => LspSymbolKind.Class,
        _ => LspSymbolKind.Function
    };

    private static LspRange ToLspRange(SourceLocation loc) => new(
        new Position(Math.Max(0, loc.Line), Math.Max(0, loc.Column)),
        new Position(Math.Max(0, loc.EndLine >= loc.Line ? loc.EndLine : loc.Line), Math.Max(0, loc.EndColumn)));

    private static string ExtractFileDisplayName(string uri)
    {
        try
        {
            var path = DocumentUri.From(uri).GetFileSystemPath();
            if (!string.IsNullOrEmpty(path))
            {
                return Path.GetFileName(path);
            }
        }
        catch
        {
            // 忽略解析异常，回退原始 URI 末段
        }

        var idx = uri.LastIndexOf('/');
        return idx >= 0 && idx < uri.Length - 1 ? uri[(idx + 1)..] : uri;
    }
}
