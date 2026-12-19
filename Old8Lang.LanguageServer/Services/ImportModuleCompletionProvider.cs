using System.Text.RegularExpressions;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 在 import 或 import ... from 尾部只给出当前工程索引里的模块路径候选。
/// 不把全局函数、变量或关键字带入模块路径位置。
/// </summary>
public static partial class ImportModuleCompletionProvider
{
    [GeneratedRegex(@"(?:^|\s)(?:import|from)\s*$")]
    private static partial Regex ImportTailRegex();

    [GeneratedRegex(@"(?:^|\s)(?<keyword>import|from)\s+""(?<prefix>(?:[^""\\\r\n]|\\.)*)$")]
    private static partial Regex QuotedPrefixRegex();

    [GeneratedRegex(@"(?:^|\s)(?<keyword>import|from)\s+(?<prefix>[^\s""]+)$")]
    private static partial Regex BarePrefixRegex();

    [GeneratedRegex(@"\bimport\b")]
    private static partial Regex ImportKeywordRegex();

    public static bool IsImportPosition(DocumentParseResult? document, Position position) =>
        TryGetImportPosition(document, position, out _, out _, out _);

    public static bool TryGetImportPosition(
        DocumentParseResult? document,
        Position position,
        out string? prefixFilter,
        out Position? replacementStart,
        out Position? replacementEnd)
    {
        prefixFilter = null;
        replacementStart = null;
        replacementEnd = null;
        var text = document?.Text;
        if (string.IsNullOrEmpty(text) ||
            position.Line < 0 ||
            position.Character < 0)
        {
            return false;
        }

        var lexicalKind = CompletionLexicalContext.GetKind(document, position);
        if (lexicalKind is CompletionLexicalKind.LineComment or CompletionLexicalKind.BlockComment
            or CompletionLexicalKind.RawString)
        {
            return false;
        }

        var lines = text.Split('\n');
        var lineNumber = (int)position.Line;
        if (lineNumber >= lines.Length)
        {
            return false;
        }

        var line = lines[lineNumber].TrimEnd('\r');
        var character = Math.Min((int)position.Character, line.Length);
        var rawPrefix = line[..character];
        var trimmedPrefix = rawPrefix.TrimEnd();
        var isFromAllowed = (string keyword) =>
            !string.Equals(keyword, "from", StringComparison.Ordinal) || ImportKeywordRegex().IsMatch(text);

        if (lexicalKind == CompletionLexicalKind.String &&
            !Regex.IsMatch(rawPrefix, @"(?:^|\s)(?:import|from)\s+""", RegexOptions.IgnoreCase))
        {
            return false;
        }

        if (lexicalKind != CompletionLexicalKind.String && ImportTailRegex().IsMatch(trimmedPrefix))
        {
            return !trimmedPrefix.EndsWith("from", StringComparison.Ordinal) ||
                   ImportKeywordRegex().IsMatch(text);
        }

        var quotedMatch = QuotedPrefixRegex().Match(rawPrefix);
        if (quotedMatch.Success)
        {
            if (!isFromAllowed(quotedMatch.Groups["keyword"].Value))
            {
                return false;
            }

            prefixFilter = UnescapeQuotedPrefix(quotedMatch.Groups["prefix"].Value);
            var quoteIndex = quotedMatch.Groups["prefix"].Index - 1;
            var quotedEndIndex = line.Length;
            for (var i = quoteIndex + 1; i < line.Length; i++)
            {
                if (line[i] == '\\')
                {
                    i++;
                    continue;
                }

                if (line[i] == '"')
                {
                    quotedEndIndex = i + 1;
                    break;
                }
            }

            replacementStart = new Position(position.Line, quoteIndex);
            replacementEnd = new Position(position.Line, quotedEndIndex);
            return true;
        }

        var bareMatch = BarePrefixRegex().Match(rawPrefix);
        if (bareMatch.Success)
        {
            if (!isFromAllowed(bareMatch.Groups["keyword"].Value))
            {
                return false;
            }

            var candidatePrefix = bareMatch.Groups["prefix"].Value;
            if (candidatePrefix.StartsWith('{') ||
                candidatePrefix.StartsWith('}') ||
                candidatePrefix.StartsWith('*'))
            {
                return false;
            }

            prefixFilter = candidatePrefix;
            replacementStart = new Position(position.Line, bareMatch.Groups["prefix"].Index);
            var bareEndIndex = character;
            while (bareEndIndex < line.Length && !char.IsWhiteSpace(line[bareEndIndex]))
            {
                bareEndIndex++;
            }

            replacementEnd = new Position(position.Line, bareEndIndex);
            return true;
        }

        return false;
    }

    public static List<CompletionItem> Build(
        WorkspaceIndex? workspace,
        string currentUri,
        string? prefixFilter = null,
        Position? replacementStart = null,
        Position? replacementEnd = null)
    {
        if (workspace is null)
        {
            return [];
        }

        var files = workspace.GetFiles();
        var currentFile = files.FirstOrDefault(file =>
            string.Equals(file.Uri, currentUri, StringComparison.Ordinal));
        if (currentFile is null)
        {
            return [];
        }

        var currentProjectKey = ProjectContextResolver.Resolve(currentFile.FilePath, workspace.Roots).Key;
        var hasPrefix = !string.IsNullOrEmpty(prefixFilter);
        bool MatchesPrefix(string value)
        {
            if (!hasPrefix || value.StartsWith(prefixFilter!, StringComparison.Ordinal))
            {
                return true;
            }

            var relative = value;
            while (relative.StartsWith("./", StringComparison.Ordinal) ||
                   relative.StartsWith("../", StringComparison.Ordinal))
            {
                relative = relative.StartsWith("../", StringComparison.Ordinal)
                    ? relative[3..]
                    : relative[2..];
            }

            if (relative.StartsWith(prefixFilter!, StringComparison.Ordinal))
            {
                return true;
            }

            var lastSlash = relative.LastIndexOf('/');
            return (lastSlash >= 0 ? relative[(lastSlash + 1)..] : relative)
                .StartsWith(prefixFilter!, StringComparison.Ordinal);
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<CompletionItem>();
        foreach (var file in files)
        {
            if (string.Equals(file.Uri, currentUri, StringComparison.Ordinal) ||
                string.IsNullOrEmpty(file.FilePath) ||
                !string.Equals(
                    ProjectContextResolver.Resolve(file.FilePath, workspace.Roots).Key,
                    currentProjectKey,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var specifier = AutoImportPlanner.GetModuleSpecifier(currentFile, file);
            if (string.IsNullOrWhiteSpace(specifier) ||
                !MatchesPrefix(specifier) ||
                !seen.Add(specifier))
            {
                continue;
            }

            items.Add(CreateModuleItem(specifier, "工程模块", replacementStart, replacementEnd));
        }

        foreach (var package in workspace.GetInstalledPackages(currentFile.FilePath))
        {
            if (string.IsNullOrWhiteSpace(package.PackageName) ||
                !MatchesPrefix(package.PackageName) ||
                !seen.Add(package.PackageName))
            {
                continue;
            }

            items.Add(CreateModuleItem(package.PackageName, "已安装包", replacementStart, replacementEnd));
        }

        foreach (var libraryName in Old8Lang.ModuleSystem.StandardLibrary.StandardLibraryRegistry.GetAllLibraryNames())
        {
            if (string.IsNullOrWhiteSpace(libraryName) ||
                !MatchesPrefix(libraryName) ||
                !seen.Add(libraryName))
            {
                continue;
            }

            items.Add(CreateModuleItem(libraryName, "标准库", replacementStart, replacementEnd));
        }

        return items;
    }

    private static CompletionItem CreateModuleItem(
        string label,
        string detail,
        Position? replacementStart,
        Position? replacementEnd)
    {
        var insertText = QuoteModuleSpecifier(label);
        if (replacementStart is null || replacementEnd is null)
        {
            return new CompletionItem
            {
                Label = label,
                Kind = CompletionItemKind.Module,
                Detail = detail,
                InsertText = insertText
            };
        }

        return new CompletionItem
        {
            Label = label,
            Kind = CompletionItemKind.Module,
            Detail = detail,
            InsertText = insertText,
            TextEdit = new TextEdit
            {
                Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                    replacementStart,
                    replacementEnd),
                NewText = insertText
            }
        };
    }

    private static string QuoteModuleSpecifier(string specifier) =>
        "\"" + specifier
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal) + "\"";

    private static string UnescapeQuotedPrefix(string value)
    {
        if (!value.Contains('\\'))
        {
            return value;
        }

        var builder = new System.Text.StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var current = value[i];
            if (current == '\\' && i + 1 < value.Length)
            {
                var next = value[++i];
                builder.Append(next switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    _ => next
                });
            }
            else
            {
                builder.Append(current);
            }
        }

        return builder.ToString();
    }
}
