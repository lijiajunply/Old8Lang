using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>Partial implementation split from ChangeSignatureAnalyzer.</summary>
public static partial class ChangeSignatureAnalyzer
{

    private static SourceLocation? FindFunctionScopeRange(IndexedFile file, SymbolInfo function)
    {
        if (file.RootScope == null)
        {
            return null;
        }

        foreach (var scope in file.RootScope.EnumerateAllScopes())
        {
            if (scope.Kind is ScopeKind.Function or ScopeKind.Method &&
                scope.OwnerSymbol != null &&
                SymbolFinder.IsSameSymbol(scope.OwnerSymbol, function))
            {
                return scope.Range;
            }
        }

        return null;
    }

    private static int FindTokenIndexByStart(List<LangToken> tokens, int line, int column)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Line - 1 == line && token.Column == column)
            {
                return i;
            }
        }

        return -1;
    }

    private static SourceLocation TokenLocation(string uri, LangToken token) => new()
    {
        Uri = uri,
        Line = Math.Max(0, token.Line - 1),
        Column = token.Column,
        EndLine = Math.Max(0, token.Line - 1),
        EndColumn = token.Column + token.Value.Length
    };

    private static SourceLocation CloneLocation(SourceLocation location) => new()
    {
        Uri = location.Uri,
        Line = location.Line,
        Column = location.Column,
        EndLine = location.EndLine,
        EndColumn = location.EndColumn
    };

    private static string? BuildSnippet(IndexedFile file, SourceLocation location)
    {
        try
        {
            var lines = SafeEditText.SplitLinesWithoutCr(file.Text);
            if (location.Line < 0 || location.Line >= lines.Length)
            {
                return null;
            }

            var line = lines[location.Line].Trim();
            return line.Length <= 160 ? line : line[..160] + "...";
        }
        catch
        {
            return null;
        }
    }

    private static string? BuildSnippet(IndexedFile file, LangToken token)
    {
        return BuildSnippet(file, TokenLocation(file.Uri, token));
    }
}
