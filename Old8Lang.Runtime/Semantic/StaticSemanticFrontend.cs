using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Semantic;

public sealed record StaticParsedSource(
    string Uri,
    string SourceText,
    string? FilePath,
    BlockStatement? Ast,
    List<LangToken> Tokens,
    List<LangToken> HeaderTokens,
    IReadOnlyList<FileHeaderDirectiveInfo> HeaderDirectives,
    StaticSemanticDiagnostic? Error);

public static class StaticSemanticFrontend
{
    public static StaticParsedSource Parse(
        string sourceText,
        string uri,
        string? filePath,
        PreprocessorSymbols? preprocessorSymbols = null)
    {
        var tokens = new List<LangToken>();
        var headerTokens = new List<LangToken>();
        try
        {
            (tokens, headerTokens) = Tokenize(sourceText, preprocessorSymbols);
            return ParseCore(sourceText, uri, filePath, tokens, headerTokens);
        }
        catch (SyntaxError ex)
        {
            var diagnostic = new StaticSemanticDiagnostic(
                "O8-SYN-001",
                StaticSemanticDiagnosticSeverity.Error,
                ex.FriendlyMessage,
                uri,
                Math.Max(1, ex.Position.Line),
                Math.Max(0, ex.Position.Column),
                Math.Max(1, ex.Position.Line),
                Math.Max(0, ex.Position.Column),
                "Old8Lang",
                "syntax");
            return new StaticParsedSource(uri, sourceText, filePath, null, tokens, headerTokens,
                TypeCheckConfig.DirectivesFromHeaderTokens(headerTokens), diagnostic);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            var diagnostic = new StaticSemanticDiagnostic(
                "O8-SYN-002",
                StaticSemanticDiagnosticSeverity.Error,
                $"解析错误: {ex.Message}",
                uri,
                1,
                0,
                1,
                0,
                "Old8Lang",
                "syntax");
            return new StaticParsedSource(uri, sourceText, filePath, null, tokens, headerTokens,
                TypeCheckConfig.DirectivesFromHeaderTokens(headerTokens), diagnostic);
        }
    }

    /// <summary>
    /// 与 <see cref="Parse"/> 共用同一条词法/语法/结果前导注入流水线，
    /// 但保留 <see cref="SyntaxError"/> 抛出语义，供 LanguageServer 的增量错误恢复路径使用。
    /// </summary>
    public static StaticParsedSource ParseOrThrow(
        string sourceText,
        string uri,
        string? filePath,
        PreprocessorSymbols? preprocessorSymbols = null)
    {
        var (tokens, headerTokens) = Tokenize(sourceText, preprocessorSymbols);
        return ParseCore(sourceText, uri, filePath, tokens, headerTokens);
    }

    /// <summary>
    /// 使用预先完成的词法结果执行与 <see cref="ParseOrThrow(string, string, string?, PreprocessorSymbols?)"/> 相同的语法分析流水线，
    /// 便于调用方在语法错误时仍保留原始 Tokens。
    /// </summary>
    public static StaticParsedSource ParseOrThrow(
        List<LangToken> tokens,
        List<LangToken> headerTokens,
        string sourceText,
        string uri,
        string? filePath)
        => ParseCore(sourceText, uri, filePath, tokens, headerTokens);

    /// <summary>
    /// 使用共享词法流水线切分源代码，返回常规标记与文件头指令标记。
    /// </summary>
    public static (List<LangToken> Tokens, List<LangToken> HeaderTokens) Tokenize(
        string sourceText,
        PreprocessorSymbols? preprocessorSymbols = null)
    {
        List<LangToken> tokens;
        List<LangToken> headerTokens;
        List<LangToken>? docs;
        if (preprocessorSymbols is not null)
        {
            (tokens, headerTokens, docs) =
                LangTokenizer.TokenizeWithDirectivesAndDocs(sourceText, preprocessorSymbols);
        }
        else
        {
            (tokens, headerTokens, docs) =
                LangTokenizer.TokenizeWithDirectivesAndDocs(sourceText);
        }

        _ = docs;
        return (tokens, headerTokens);
    }

    private static StaticParsedSource ParseCore(
        string sourceText,
        string uri,
        string? filePath,
        List<LangToken> tokens,
        List<LangToken> headerTokens)
    {
        var parser = new LangParser.LangParser(tokens, headerTokens, sourceText, filePath ?? uri);
        var ast = parser.ParseProgram();
        Execution.ResultPrelude.Inject(ast, tokens);
        var directives = parser.GetHeaderDirectives().DirectiveList.ToList();
        if (directives.Count == 0 && headerTokens.Count > 0)
            directives = [.. TypeCheckConfig.DirectivesFromHeaderTokens(headerTokens)];
        return new StaticParsedSource(uri, sourceText, filePath, ast, tokens, headerTokens, directives, null);
    }
}
