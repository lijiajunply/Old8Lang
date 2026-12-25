using Old8Lang.LangParser;

namespace Old8Lang.Testing;

/// <summary>
/// 静态测试用例候选：仅识别 <c>TestRunner.Describe/It/Test/Each</c> 的字符串字面量注册。
/// 动态注册不会出现在候选中，由运行时发现补充。
/// </summary>
/// <remarks>
/// <c>Each</c> 只给出声明本身（<paramref name="IsParameterized"/> 为真），各组数据在运行时才能确定。
/// </remarks>
public sealed record TestCaseCandidate(
    string SuiteName,
    string CaseName,
    SourcePosition SuitePosition,
    SourcePosition CasePosition,
    bool IsParameterized = false);

/// <summary>
/// 从源码 token 流静态识别测试注册，不执行任何用户代码。
/// </summary>
public static class TestDiscovery
{
    public static IReadOnlyList<TestCaseCandidate> Discover(string code, string? fileName = null)
    {
        var tokens = LangTokenizer.Tokenize(code);
        var suites = new List<SuiteSpan>();
        var cases = new List<TestCaseCandidate>();

        for (var i = 0; i + 4 < tokens.Count; i++)
        {
            if (tokens[i].Type != LangTokenType.Identifier ||
                !string.Equals(tokens[i].Value, "TestRunner", StringComparison.Ordinal))
            {
                continue;
            }

            if (tokens[i + 1].Type != LangTokenType.Dot ||
                tokens[i + 2].Type != LangTokenType.Identifier ||
                tokens[i + 3].Type != LangTokenType.LeftParen ||
                tokens[i + 4].Type != LangTokenType.String)
            {
                continue;
            }

            var methodName = tokens[i + 2].Value;
            if (methodName == "Describe")
            {
                var suiteName = tokens[i + 4].Value;
                var suitePosition = new SourcePosition(tokens[i + 4].Line, tokens[i + 4].Column, fileName, suiteName);
                var range = FindSuiteBlock(tokens, i + 3);
                if (range != null)
                {
                    suites.Add(new SuiteSpan(
                        suiteName,
                        suitePosition,
                        range.Value.StartLine,
                        range.Value.StartColumn,
                        range.Value.EndLine,
                        range.Value.EndColumn));
                }

                continue;
            }

            if (methodName is not ("It" or "Test" or "Each"))
            {
                continue;
            }

            var caseName = tokens[i + 4].Value;
            var casePosition = new SourcePosition(tokens[i + 4].Line, tokens[i + 4].Column, fileName, caseName);
            var suite = FindInnermostSuite(suites, tokens[i].Line, tokens[i].Column);
            if (suite == null)
            {
                continue;
            }

            cases.Add(new TestCaseCandidate(
                suite.SuiteName,
                caseName,
                suite.SuitePosition,
                casePosition,
                IsParameterized: methodName == "Each"));
        }

        return cases;
    }

    private static SuiteSpan? FindInnermostSuite(
        IReadOnlyList<SuiteSpan> suites,
        int line,
        int column)
    {
        SuiteSpan? best = null;
        foreach (var suite in suites)
        {
            if (!Contains(suite.StartLine, suite.StartColumn, suite.EndLine, suite.EndColumn, line, column))
            {
                continue;
            }

            if (best == null || IsNarrower(suite, best))
            {
                best = suite;
            }
        }

        return best;
    }

    private static bool Contains(int startLine, int startColumn, int endLine, int endColumn, int line, int column)
    {
        if (line < startLine || line > endLine)
        {
            return false;
        }

        if (line == startLine && column < startColumn)
        {
            return false;
        }

        if (line == endLine && column > endColumn)
        {
            return false;
        }

        return true;
    }

    private static bool IsNarrower(SuiteSpan candidate, SuiteSpan current)
    {
        if (candidate.StartLine != current.StartLine)
        {
            return candidate.StartLine > current.StartLine;
        }

        if (candidate.StartColumn != current.StartColumn)
        {
            return candidate.StartColumn > current.StartColumn;
        }

        if (candidate.EndLine != current.EndLine)
        {
            return candidate.EndLine < current.EndLine;
        }

        return candidate.EndColumn <= current.EndColumn;
    }

    private static (int StartLine, int StartColumn, int EndLine, int EndColumn)? FindSuiteBlock(
        IReadOnlyList<LangToken> tokens,
        int openParenIndex)
    {
        var openBrace = -1;
        var depth = 0;
        for (var i = openParenIndex + 1; i < tokens.Count; i++)
        {
            var type = tokens[i].Type;
            if (type == LangTokenType.LeftParen)
            {
                depth++;
            }
            else if (type == LangTokenType.RightParen)
            {
                if (depth == 0)
                {
                    // Describe 调用结束仍未找到 lambda 块
                    return null;
                }

                depth--;
            }
            else if (type == LangTokenType.LeftBrace)
            {
                openBrace = i;
                break;
            }
        }

        if (openBrace < 0)
        {
            return null;
        }

        var braceDepth = 0;
        for (var i = openBrace; i < tokens.Count; i++)
        {
            if (tokens[i].Type == LangTokenType.LeftBrace)
            {
                braceDepth++;
            }
            else if (tokens[i].Type == LangTokenType.RightBrace)
            {
                braceDepth--;
                if (braceDepth == 0)
                {
                    return (tokens[openBrace].Line, tokens[openBrace].Column,
                        tokens[i].Line, tokens[i].Column);
                }
            }
        }

        return null;
    }

    /// <summary>构建稳定的用例 ID：项目相对路径 + 声明行列 + 套件/用例名。</summary>
    public static string BuildCaseId(string relativePath, TestCaseCandidate candidate)
    {
        var normalized = relativePath.Replace('\\', '/');
        return $"{normalized}:{candidate.CasePosition.Line}:{candidate.CasePosition.Column}:{candidate.SuiteName}/{candidate.CaseName}";
    }

    /// <summary>参数化声明中单组数据的 ID：声明 ID 加从 1 开始的序号。</summary>
    public static string BuildDataCaseId(string declarationId, int dataIndex) => $"{declarationId}#{dataIndex}";

    private sealed record SuiteSpan(
        string SuiteName,
        SourcePosition SuitePosition,
        int StartLine,
        int StartColumn,
        int EndLine,
        int EndColumn);
}
