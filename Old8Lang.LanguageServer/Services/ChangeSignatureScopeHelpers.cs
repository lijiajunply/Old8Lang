using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;

namespace Old8Lang.LanguageServer.Services;

/// <summary>变更签名分析的作用域/令牌位置辅助：查找函数范围、定位令牌、构造位置与代码片段。</summary>
internal static class ChangeSignatureScopeHelpers
{
    internal static SourceLocation? FindFunctionScopeRange(IndexedFile file, SymbolInfo function)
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

    internal static int FindTokenIndexByStart(List<LangToken> tokens, int line, int column)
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

    internal static SourceLocation TokenLocation(string uri, LangToken token) => new()
    {
        Uri = uri,
        Line = Math.Max(0, token.Line - 1),
        Column = token.Column,
        EndLine = Math.Max(0, token.Line - 1),
        EndColumn = token.Column + token.Value.Length
    };

    internal static SourceLocation CloneLocation(SourceLocation location) => new()
    {
        Uri = location.Uri,
        Line = location.Line,
        Column = location.Column,
        EndLine = location.EndLine,
        EndColumn = location.EndColumn
    };

    internal static string? BuildSnippet(IndexedFile file, SourceLocation location)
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
        catch (Exception caughtException) when (caughtException is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    internal static string? BuildSnippet(IndexedFile file, LangToken token)
    {
        return BuildSnippet(file, TokenLocation(file.Uri, token));
    }
}
