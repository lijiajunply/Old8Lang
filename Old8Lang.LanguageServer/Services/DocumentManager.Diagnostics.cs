using System.Text.RegularExpressions;
using Old8Lang.Error;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;

namespace Old8Lang.LanguageServer.Services;

public partial class DocumentManager
{
    private static readonly Regex DanglingDotPattern = new(
        @"(?<![0-9.])(?<question>\??)\.(?=\s*(?:\r?\n|$|[)\]}]))",
        RegexOptions.Compiled);

    private static readonly Regex BareMemberStatementPattern = new(
        @"^[ \t]*[\p{L}_][\p{L}\p{Nd}_]*(?:(?:\?\.|\.)[\p{L}_][\p{L}\p{Nd}_]*)+[ \t]*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    /// <summary>
    /// 语法错误时的轻量级符号表恢复：
    /// 1. 优先为行尾/括号前悬空的 `.` 或 `?.` 补上临时占位成员调用；
    /// 2. 为独立的半截成员表达式语句（如 `app.Ge`）补上临时调用括号；
    /// 3. 若仍无法解析，则沿用该文档最近一次有效解析的符号表与作用域树（不伪造 AST）。
    /// </summary>
    private void TryRecoverSymbolsOnSyntaxError(string uri, string text, DocumentParseResult result)
    {
        if (DanglingDotPattern.IsMatch(text) || BareMemberStatementPattern.IsMatch(text))
        {
            var recoveredText = DanglingDotPattern.Replace(
                text,
                match => $"{match.Groups["question"].Value}.__old8_complete__()");
            recoveredText = BareMemberStatementPattern.Replace(
                recoveredText,
                match => $"{match.Value.TrimEnd()}()");
            try
            {
                var (recoveredTokens, recoveredHeaderTokens) = StaticSemanticFrontend.Tokenize(recoveredText);
                var recoveredAst = StaticSemanticFrontend.ParseOrThrow(
                    recoveredTokens, recoveredHeaderTokens, recoveredText, uri, null).Ast!;
                var builder = new SymbolTableBuilder(uri, recoveredTokens);
                var recoveredScope = builder.BuildWithScope(recoveredAst);

                result.Ast = recoveredAst;
                result.RootScope = recoveredScope;
                result.SymbolTable = recoveredScope.Symbols;
                result.TopLevelCalls = builder.TopLevelCalls;
                return;
            }
            catch (Exception caughtException) when (caughtException is Old8Exception or InvalidOperationException or ArgumentException)
            {
                // 占位恢复失败时继续走最近有效快照回退
            }
        }

        var previous = result.LastValidSnapshot;
        if (previous is null && Documents.TryGetValue(uri, out var cachedPrevious))
        {
            previous = cachedPrevious;
        }

        if (previous?.SymbolTable != null)
        {
            result.RootScope = previous.RootScope;
            result.SymbolTable = previous.SymbolTable;
        }
    }

    /// <summary>
    /// 执行语义分析
    /// </summary>
    private void PerformSemanticAnalysis(DocumentParseResult result)
    {
        try
        {
            var analyzer = new SemanticAnalyzer(result, _workspaceIndex);
            var semanticDiagnostics = analyzer.Analyze();
            result.Diagnostics.AddRange(semanticDiagnostics);
        }
        catch (Exception caughtException) when (caughtException is Old8Exception or InvalidOperationException or ArgumentException)
        {
            // 语义分析失败不影响基本功能
        }
    }

    /// <summary>
    /// 构建调试/性能分析提示消息
    /// </summary>
    private string BuildDebugProfilingMessage()
    {
        var messages = new List<string>();
        if (DebugModeEnabled)
        {
            messages.Add("调试模式已启用");
        }
        if (ProfilingEnabled)
        {
            messages.Add("性能分析已启用");
        }
        return string.Join(", ", messages);
    }
}
