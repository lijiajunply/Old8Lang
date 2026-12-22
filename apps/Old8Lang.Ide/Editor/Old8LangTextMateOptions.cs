using System.Reflection;
using System.Text.Json;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace Old8Lang.Ide.Editor;

/// <summary>
/// 将仓库内 <c>vscode-old8lang/syntaxes/old8lang.tmLanguage.json</c> 嵌入并提供给 AvaloniaEdit.TextMate，
/// 保持与 VS Code 扩展完全一致的词法/语法高亮规则。
/// </summary>
public sealed class Old8LangTextMateOptions(ThemeName themeName = ThemeName.DarkPlus) : IRegistryOptions
{
    public const string Old8LangScopeName = "source.old8lang";

    private readonly RegistryOptions _fallback = new(themeName);

    public IRawTheme GetDefaultTheme() => _fallback.GetDefaultTheme();

    public IRawTheme GetTheme(string scopeName) => _fallback.GetTheme(scopeName);

    public ICollection<string> GetInjections(string scopeName) => _fallback.GetInjections(scopeName);

    public IRawGrammar? GetGrammar(string scopeName)
    {
        if (string.Equals(scopeName, Old8LangScopeName, StringComparison.OrdinalIgnoreCase))
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var stream = assembly.GetManifestResourceStream("Old8Lang.Ide.Assets.old8lang.tmLanguage.json");
            if (stream is not null)
            {
                using var reader = new StreamReader(stream);
                return GrammarReader.ReadGrammarSync(reader);
            }
        }

        return _fallback.GetGrammar(scopeName);
    }
}

/// <summary>
/// 从嵌入的 <c>vscode-old8lang/snippets/old8lang.json</c> 加载代码片段。
/// </summary>
public sealed record Old8Snippet(string Name, string Prefix, string Body, string Description);

public static class Old8SnippetLoader
{
    public static IReadOnlyList<Old8Snippet> LoadSnippets()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream("Old8Lang.Ide.Assets.old8lang.snippets.json");
        if (stream is null) return [];

        try
        {
            using var doc = JsonDocument.Parse(stream);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return [];

            var list = new List<Old8Snippet>();
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var obj = prop.Value;
                var prefixes = new List<string>();
                if (obj.TryGetProperty("prefix", out var p))
                {
                    if (p.ValueKind == JsonValueKind.Array)
                    {
                        prefixes.AddRange(p.EnumerateArray()
                            .Where(item => item.ValueKind == JsonValueKind.String)
                            .Select(item => item.GetString() ?? "")
                            .Where(prefix => !string.IsNullOrEmpty(prefix)));
                    }
                    else if (p.ValueKind == JsonValueKind.String)
                    {
                        var prefix = p.GetString() ?? "";
                        if (!string.IsNullOrEmpty(prefix))
                        {
                            prefixes.Add(prefix);
                        }
                    }
                }

                var desc = obj.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
                string body = "";
                if (obj.TryGetProperty("body", out var b))
                {
                    body = b.ValueKind == JsonValueKind.Array
                        ? string.Join("\n", b.EnumerateArray().Select(x => x.GetString() ?? ""))
                        : b.GetString() ?? "";
                }

                // 保留 `${1:name}` / `$0` 等占位符，供 SnippetExpander 在补全接受时展开并支持占位导航。
                foreach (var prefix in prefixes.Distinct(StringComparer.Ordinal))
                {
                    list.Add(new Old8Snippet(prop.Name, prefix, body, desc));
                }
            }

            return list;
        }
        catch (Exception caughtException) when (caughtException is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            return [];
        }
    }
}
