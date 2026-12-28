using System.Security.Cryptography;
using System.Text;
using Old8Lang.Error;
using Old8Lang.LangParser;
using LangParserClass = Old8Lang.LangParser.LangParser;

namespace Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;

/// <summary>只做词法与语法解析，不构建解释器、不执行脚本。</summary>
internal static class BenchmarkScriptParser
{
    private const int MaxExcerpt = 160;

    /// <summary>返回全部失败（含本应失败却通过的脚本）；相同文本只解析一次，但保留每个来源 ID。</summary>
    public static IReadOnlyList<string> FindFailures(IEnumerable<ScriptOrigin> origins, ScriptRegistry registry)
    {
        var parsed = new Dictionary<string, Exception?>(StringComparer.Ordinal);
        var failures = new List<string>();
        foreach (var origin in origins)
        {
            var hash = Hash(origin.Text);
            if (!parsed.TryGetValue(hash, out var error))
            {
                error = Parse(origin.Text);
                parsed.Add(hash, error);
            }

            registry.ExpectedSyntaxErrors.TryGetValue(origin.Id, out var expected);
            if (expected is null)
            {
                if (error is not null)
                {
                    failures.Add(Describe(origin, error));
                }
            }
            else if (error is not SyntaxError syntax)
            {
                failures.Add($"{origin.Id}: 登记为非法脚本，但实际结果为 {error?.GetType().Name ?? "解析通过"}。");
            }
            else if (expected.TextHash != hash || expected.Line != syntax.Position.Line ||
                     expected.Column != syntax.Position.Column || expected.ErrorCode != ((Old8Exception)syntax).ErrorCode ||
                     expected.Message != syntax.OriginalMessage)
            {
                failures.Add($"{origin.Id}: Exact syntax oracle mismatch. {Describe(origin, syntax)}");
            }
        }

        return failures;
    }

    public static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static Exception? Parse(string text)
    {
        try
        {
            var (tokens, headers, _) = LangTokenizer.TokenizeWithDirectivesAndDocs(text);
            var program = new LangParserClass(tokens, headers, text, fileName: null).ParseProgram();
            return program.Total > 0 ? null : new InvalidOperationException("Empty script has no statements.");
        }
        catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 不吞掉：非语法异常同样作为失败逐条报告。
            return error;
        }
    }

    private static string Describe(ScriptOrigin origin, Exception error)
    {
        if (error is not Old8Exception located)
        {
            return $"{origin.Id} ({origin.SourceLocation(1)}): {error.GetType().Name}: {error.Message}";
        }

        var line = located.Position.Line;
        var lines = origin.Text.Split('\n');
        var excerpt = line >= 1 && line <= lines.Length ? lines[line - 1].Trim() : string.Empty;
        if (excerpt.Length > MaxExcerpt)
        {
            excerpt = excerpt[..MaxExcerpt] + "...";
        }

        return $"{origin.Id} ({origin.SourceLocation(Math.Max(line, 1))}) 脚本 {line}:{located.Position.Column} " +
               $"[{excerpt}] {error.GetType().Name}: {located.OriginalMessage}";
    }
}
