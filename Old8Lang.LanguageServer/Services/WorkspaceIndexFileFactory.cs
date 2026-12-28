using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;
using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Old8Lang.LanguageServer.Services;

/// <summary>工作区索引文件快照构建、磁盘按需解析、打开文档快照与标识符位置收集辅助。</summary>
internal static class WorkspaceIndexFileFactory
{
    internal static List<SourceLocation> CollectIdentifierOccurrences(
        IndexedFile file,
        string symbolName,
        List<SourceLocation>? into = null,
        bool includeMemberAccess = false)
    {
        var result = into ?? [];

        for (var i = 0; i < file.Tokens.Count; i++)
        {
            var token = file.Tokens[i];
            if (token.Type != LangTokenType.Identifier || token.Value != symbolName)
            {
                continue;
            }

            if (NamedArgumentShorthandBindings.Find(file, i) is null &&
                !IsReferenceLikeToken(file.Tokens, i, includeMemberAccess))
            {
                continue;
            }

            result.Add(new SourceLocation
            {
                Uri = file.Uri,
                Line = token.Line - 1,
                Column = token.Column,
                EndLine = token.Line - 1,
                EndColumn = token.Column + token.Value.Length
            });
        }

        return result;
    }

    internal static List<SourceLocation> FindLocalOccurrences(IndexedFile file, string symbolName)
    {
        return CollectIdentifierOccurrences(file, symbolName);
    }

    internal static IndexedFile BuildIndexedFile(
        string uri,
        string? filePath,
        string text,
        DateTime lastWriteUtc = default,
        long length = 0)
    {
        List<LangToken> tokens = [];
        Dictionary<string, SymbolInfo> symbols = new();
        SymbolScope? rootScope = null;
        List<CallSite> topLevelCalls = [];
        BlockStatement? ast = null;
        List<ModuleImportInfo> imports = [];
        var parsed = false;
        var hasError = false;

        try
        {
            (tokens, _) = StaticSemanticFrontend.Tokenize(text);
        }
        catch (Exception caughtException) when (caughtException is Error.Old8Exception or InvalidOperationException or ArgumentException)
        {
            // 词法分析失败时仍保留文件条目（没有 token），不影响其他文件
            hasError = !string.IsNullOrWhiteSpace(text);
        }

        if (tokens.Count > 0)
        {
            try
            {
                ast = StaticSemanticFrontend.ParseOrThrow(tokens, [], text, uri, null).Ast!;
                var builder = new SymbolTableBuilder(uri, tokens);
                rootScope = builder.BuildWithScope(ast);
                symbols = rootScope.Symbols;
                topLevelCalls = builder.TopLevelCalls;
                imports = ModuleImportExtractor.Extract(ast, tokens, uri);
                parsed = true;
            }
            catch (Exception caughtException) when (caughtException is Error.Old8Exception or InvalidOperationException or ArgumentException)
            {
                // 语法错误文件不提供符号，但 token 仍可用于文本级引用
                hasError = true;
            }
        }

        return new IndexedFile
        {
            Uri = uri,
            FilePath = filePath,
            Text = text,
            Tokens = tokens,
            Symbols = symbols,
            RootScope = rootScope,
            TopLevelCalls = topLevelCalls,
            Ast = ast,
            Imports = imports,
            Parsed = parsed,
            HasError = hasError,
            LastWriteUtc = lastWriteUtc,
            Length = length
        };
    }

    internal static IndexedFile? TryParseFile(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return null;
            }

            var info = new FileInfo(path);
            var text = File.ReadAllText(path);
            return BuildIndexedFile(
                DocumentUri.FromFileSystemPath(path).ToString(),
                path,
                text,
                info.LastWriteTimeUtc,
                info.Length);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return null;
        }
    }

    internal static IndexedFile FromOpenDocument(string uri, DocumentParseResult? document)
    {
        if (document == null)
        {
            return new IndexedFile
            {
                Uri = uri,
                Text = string.Empty,
                Tokens = [],
                Symbols = new Dictionary<string, SymbolInfo>(),
                IsOpen = true
            };
        }

        return new IndexedFile
        {
            Uri = uri,
            FilePath = TryGetFilePath(uri),
            Text = document.Text,
            Tokens = document.Tokens ?? [],
            Symbols = document.SymbolTable ?? new Dictionary<string, SymbolInfo>(),
            RootScope = document.RootScope,
            TopLevelCalls = document.TopLevelCalls,
            Ast = document.Ast,
            Imports = ModuleImportExtractor.Extract(document.Ast, document.Tokens ?? [], uri),
            IsOpen = true,
            Version = document.Version,
            DocumentVersion = document.DocumentVersion,
            Parsed = document.Ast != null,
            HasError = document.Ast == null && !string.IsNullOrWhiteSpace(document.Text)
        };
    }

    private static string? TryGetFilePath(string uri)
    {
        try
        {
            if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile)
            {
                return DocumentUriPaths.ToFilePath(uri);
            }
        }
        catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
            // 非文件 URI（例如 untitled 文档）没有文件路径
        }

        return null;
    }

    private static bool IsReferenceLikeToken(List<LangToken> tokens, int index, bool includeMemberAccess)
    {
        if (!includeMemberAccess && index > 0 &&
            tokens[index - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot)
        {
            return false;
        }

        // 参数声明：func f(a: int) / (a: int, b: int)
        if (index + 1 < tokens.Count && tokens[index + 1].Type == LangTokenType.Colon)
        {
            if (index == 0)
            {
                return false;
            }

            var previous = tokens[index - 1].Type;
            if (previous is LangTokenType.LeftParen or LangTokenType.Comma or LangTokenType.Func)
            {
                return false;
            }
        }

        return true;
    }
}
