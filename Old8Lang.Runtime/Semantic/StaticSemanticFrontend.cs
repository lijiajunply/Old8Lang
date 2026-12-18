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
            var parser = new LangParser.LangParser(tokens, headerTokens, sourceText, filePath ?? uri);
            var ast = parser.ParseProgram();
            Old8Lang.Execution.ResultPrelude.Inject(ast, tokens);
            var directives = parser.GetHeaderDirectives().DirectiveList.ToList();
            if (directives.Count == 0 && headerTokens.Count > 0)
                directives = TypeCheckConfig.DirectivesFromHeaderTokens(headerTokens).ToList();
            return new StaticParsedSource(uri, sourceText, filePath, ast, tokens, headerTokens, directives, null);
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
        catch (Exception ex)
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
}
