using System.Text.Json;
using Old8Lang.LangParser;

namespace Old8Lang.Semantic;

/// <summary>
/// Resolves the effective Stage-3 check level with precedence:
/// explicit CLI override &gt; current file header &gt; project manifest &gt; Dynamic.
/// Imported files resolve their own selection and never inherit the entry file header.
/// </summary>
public static class TypeCheckConfig
{
    public const string HeaderDirectiveName = "typecheck";
    public const string ProjectPropertyName = "typeCheck";
    public const string ProjectPropertyAlias = "type-check";
    public const string CliArgumentName = "--type-check";

    public static readonly IReadOnlyList<string> ValidValues = ["dynamic", "checked", "strict"];

    public static bool TryParseLevel(string? raw, out TypeCheckLevel level)
    {
        level = TypeCheckLevel.Dynamic;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        switch (raw.Trim().ToLowerInvariant())
        {
            case "dynamic":
                level = TypeCheckLevel.Dynamic;
                return true;
            case "checked":
                level = TypeCheckLevel.Checked;
                return true;
            case "strict":
                level = TypeCheckLevel.Strict;
                return true;
            default:
                return false;
        }
    }

    public static IReadOnlyList<FileHeaderDirectiveInfo> DirectivesFromHeaderTokens(IEnumerable<LangToken> headerTokens)
    {
        var result = new List<FileHeaderDirectiveInfo>();
        foreach (var token in headerTokens)
        {
            if (token.Type != LangTokenType.FileHeaderDirective) continue;
            var parts = token.Value.Split(':', 2);
            if (parts.Length == 2)
                result.Add(new FileHeaderDirectiveInfo(parts[0], parts[1], token.Line));
        }

        return result;
    }

    public static IReadOnlyList<FileHeaderDirectiveInfo> ParseHeaderDirectives(string sourceText)
    {
        if (string.IsNullOrEmpty(sourceText)) return [];
        try
        {
            var (_, headerTokens) = LangTokenizer.TokenizeWithDirectives(sourceText);
            return DirectivesFromHeaderTokens(headerTokens);
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // Configuration discovery must not fail on syntax errors; fall back to line scanning.
            var result = new List<FileHeaderDirectiveInfo>();
            var lines = sourceText.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (!line.StartsWith("#!", StringComparison.Ordinal)) continue;
                var body = line[2..].Trim();
                var space = body.IndexOfAny([' ', '\t']);
                if (space <= 0) continue;
                var name = body[..space].Trim();
                var value = body[(space + 1)..].Trim();
                result.Add(new FileHeaderDirectiveInfo(name, value, i + 1));
            }

            return result;
        }
    }

    public static TypeCheckSelection Resolve(
        string? cliOverride,
        IEnumerable<FileHeaderDirectiveInfo>? headerDirectives,
        string? filePath,
        string? projectRoot = null,
        string? uri = null,
        bool legacyNoTypeCheck = false)
    {
        var configUri = uri ?? (string.IsNullOrWhiteSpace(filePath)
            ? "file:///unknown"
            : ToFileUri(filePath));
        var diagnostics = new List<StaticSemanticDiagnostic>();
        var considered = new List<TypeCheckSource>();
        var level = TypeCheckLevel.Dynamic;
        var source = TypeCheckSource.Default;

        // 1. Project manifest (own nearest manifest, never another project's).
        var manifestPath = FindManifest(filePath, projectRoot);
        if (manifestPath is not null)
            ApplyManifest(manifestPath, configUri, diagnostics, considered, ref level, ref source);

        // 2. Current file header directives.
        var directives = headerDirectives?.ToList() ?? [];
        var typeCheckDirectives = directives
            .Where(d => d.Name.Equals(HeaderDirectiveName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (typeCheckDirectives.Count > 1)
        {
            var first = typeCheckDirectives[0];
            var last = typeCheckDirectives[^1];
            if (!string.Equals(first.Value.Trim(), last.Value.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(new StaticSemanticDiagnostic(
                    StaticDiagnosticCodes.Configuration,
                    StaticSemanticDiagnosticSeverity.Warning,
                    $"文件头指令 #!{HeaderDirectiveName} 冲突：第 {first.Line} 行为 '{first.Value}'，第 {last.Line} 行为 '{last.Value}'；采用最后一条，可选值为 {string.Join(" / ", ValidValues)}。",
                    configUri, last.Line, 0, last.Line, 0,
                    StaticDiagnosticSource.ConfigSourceName,
                    "configuration"));
            }
        }

        if (typeCheckDirectives.Count > 0)
        {
            var directive = typeCheckDirectives[^1];
            var location = $"{filePath ?? uri ?? "<memory>"}:{directive.Line}:1 (#!{HeaderDirectiveName})";
            if (TryParseLevel(directive.Value, out var parsed))
            {
                level = parsed;
                source = new TypeCheckSource(
                    TypeCheckSourceKind.FileHeader,
                    $"文件头 #!{HeaderDirectiveName} {directive.Value.Trim()}",
                    location,
                    directive.Value.Trim());
                considered.Add(source);
            }
            else
            {
                var invalidSource = new TypeCheckSource(
                    TypeCheckSourceKind.FileHeader,
                    $"文件头 #!{HeaderDirectiveName} {directive.Value.Trim()}",
                    location,
                    directive.Value.Trim(),
                    false);
                considered.Add(invalidSource);
                diagnostics.Add(new StaticSemanticDiagnostic(
                    StaticDiagnosticCodes.Configuration,
                    StaticSemanticDiagnosticSeverity.Warning,
                    $"文件头配置无效：{location} 的值为 '{directive.Value}'，已回退到上一优先级；可选值为 {string.Join(" / ", ValidValues)}。",
                    configUri, directive.Line, 0, directive.Line, 0,
                    StaticDiagnosticSource.ConfigSourceName,
                    "configuration"));
            }
        }

        // 3. Legacy --no-type-check (VM/-compile): migration-safe mapping suppresses only
        // the added Stage-3 policy unless an explicit --type-check override is present.
        if (legacyNoTypeCheck)
        {
            var legacySource = new TypeCheckSource(
                TypeCheckSourceKind.CliOverride,
                "命令行 --no-type-check（兼容映射为 dynamic，仅关闭第三阶段新增检查策略）",
                null,
                "dynamic");
            if (cliOverride is not null)
            {
                diagnostics.Add(new StaticSemanticDiagnostic(
                    StaticDiagnosticCodes.Configuration,
                    StaticSemanticDiagnosticSeverity.Warning,
                    $"命令行同时指定 --no-type-check 与 {CliArgumentName} '{cliOverride}'；显式 {CliArgumentName} 优先。",
                    configUri, 1, 0, 1, 0,
                    StaticDiagnosticSource.ConfigSourceName,
                    "configuration"));
            }
            else
            {
                level = TypeCheckLevel.Dynamic;
                source = legacySource;
                considered.Add(legacySource);
            }
        }

        // 4. Explicit CLI override.
        var cliInvalid = false;
        if (cliOverride is not null)
        {
            if (TryParseLevel(cliOverride, out var parsed))
            {
                level = parsed;
                source = new TypeCheckSource(
                    TypeCheckSourceKind.CliOverride,
                    $"命令行 {CliArgumentName} {cliOverride.Trim()}",
                    null,
                    cliOverride.Trim());
                considered.Add(source);
            }
            else
            {
                cliInvalid = true;
                considered.Add(new TypeCheckSource(
                    TypeCheckSourceKind.CliOverride,
                    $"命令行 {CliArgumentName} {cliOverride.Trim()}",
                    null,
                    cliOverride.Trim(),
                    false));
                diagnostics.Add(new StaticSemanticDiagnostic(
                    StaticDiagnosticCodes.Configuration,
                    StaticSemanticDiagnosticSeverity.Error,
                    $"命令行配置无效：{CliArgumentName} '{cliOverride}'，可选值为 {string.Join(" / ", ValidValues)}。",
                    configUri, 1, 0, 1, 0,
                    StaticDiagnosticSource.ConfigSourceName,
                    "configuration"));
            }
        }

        return new TypeCheckSelection(level, source, considered, diagnostics, cliOverride, cliInvalid);
    }

    public static string? FindManifest(string? filePath, string? projectRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(projectRoot))
        {
            var explicitManifest = Path.Combine(projectRoot, "o8package.json");
            if (File.Exists(explicitManifest))
                return explicitManifest;
            return null;
        }

        if (string.IsNullOrWhiteSpace(filePath)) return null;
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        while (!string.IsNullOrWhiteSpace(dir))
        {
            var candidate = Path.Combine(dir, "o8package.json");
            if (File.Exists(candidate)) return candidate;
            var parent = Path.GetDirectoryName(dir);
            if (string.Equals(parent, dir, StringComparison.Ordinal)) break;
            dir = parent;
        }

        return null;
    }

    public static string ReadProjectTypeCheckRaw(string manifestPath)
    {
        try
        {
            using var stream = File.OpenRead(manifestPath);
            using var document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return string.Empty;
            foreach (var root in document.RootElement.EnumerateObject())
            {
                if (!root.Name.Equals("old8lang", StringComparison.OrdinalIgnoreCase)) continue;
                if (root.Value.ValueKind != JsonValueKind.Object) return string.Empty;
                string? aliasValue = null;
                foreach (var property in root.Value.EnumerateObject())
                {
                    if (property.Name.Equals(ProjectPropertyName, StringComparison.Ordinal))
                    {
                        return property.Value.ValueKind == JsonValueKind.String
                            ? property.Value.GetString() ?? string.Empty
                            : property.Value.GetRawText();
                    }

                    if (property.Name.Equals(ProjectPropertyAlias, StringComparison.Ordinal))
                    {
                        aliasValue = property.Value.ValueKind == JsonValueKind.String
                            ? property.Value.GetString() ?? string.Empty
                            : property.Value.GetRawText();
                    }
                }

                if (aliasValue is not null)
                {
                    return aliasValue;
                }
            }
        }
        catch (Exception caughtException) when (caughtException is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            // Caller reads the manifest through Resolve for diagnostics; helper is best-effort.
        }

        return string.Empty;
    }

    private static void ApplyManifest(
        string manifestPath,
        string configUri,
        List<StaticSemanticDiagnostic> diagnostics,
        List<TypeCheckSource> considered,
        ref TypeCheckLevel level,
        ref TypeCheckSource source)
    {
        string rawText;
        try
        {
            rawText = File.ReadAllText(manifestPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            diagnostics.Add(new StaticSemanticDiagnostic(
                StaticDiagnosticCodes.Configuration,
                StaticSemanticDiagnosticSeverity.Warning,
                $"项目配置 {manifestPath} 无法读取：{ex.Message}；已回退到上一优先级。",
                configUri, 1, 0, 1, 0,
                StaticDiagnosticSource.ConfigSourceName,
                "configuration"));
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(rawText);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return;
            JsonElement? old8lang = null;
            foreach (var root in document.RootElement.EnumerateObject())
            {
                if (root.Name.Equals("old8lang", StringComparison.OrdinalIgnoreCase))
                {
                    old8lang = root.Value;
                    break;
                }
            }

            if (old8lang is not { ValueKind: JsonValueKind.Object }) return;
            JsonElement? primaryValue = null;
            JsonElement? aliasElement = null;
            string? primaryName = null;
            string? aliasName = null;
            foreach (var property in old8lang.Value.EnumerateObject())
            {
                if (property.Name.Equals(ProjectPropertyName, StringComparison.Ordinal))
                {
                    primaryValue = property.Value;
                    primaryName = property.Name;
                }
                else if (property.Name.Equals(ProjectPropertyAlias, StringComparison.Ordinal))
                {
                    aliasElement = property.Value;
                    aliasName = property.Name;
                }
            }

            if (primaryValue is null && aliasElement is null) return;

            string? rawValue = null;
            string? conflictValue = null;
            var propertyName = primaryName ?? aliasName!;
            if (primaryValue is not null)
            {
                rawValue = ExtractStringValue(primaryValue.Value);
            }

            if (aliasElement is not null)
            {
                var aliasValue = ExtractStringValue(aliasElement.Value);
                if (primaryValue is null)
                {
                    rawValue = aliasValue;
                    propertyName = aliasName!;
                }
                else if (!string.Equals(rawValue?.Trim(), aliasValue?.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    conflictValue = aliasValue;
                }
            }

            var (line, column) = FindPropertyLocation(rawText, propertyName);
            var location = $"{manifestPath}:{line}:{column + 1} (old8lang.{propertyName})";
            if (conflictValue is not null)
            {
                diagnostics.Add(new StaticSemanticDiagnostic(
                    StaticDiagnosticCodes.Configuration,
                    StaticSemanticDiagnosticSeverity.Warning,
                    $"项目配置 {manifestPath} 中 old8lang.{ProjectPropertyName} 与 old8lang.{ProjectPropertyAlias} 冲突（'{rawValue}' 与 '{conflictValue}'）；采用 {ProjectPropertyName}，可选值为 {string.Join(" / ", ValidValues)}。",
                    configUri, line, column, line, column,
                    StaticDiagnosticSource.ConfigSourceName,
                    "configuration"));
            }

            if (TryParseLevel(rawValue, out var parsed))
            {
                level = parsed;
                source = new TypeCheckSource(
                    TypeCheckSourceKind.ProjectConfig,
                    $"项目配置 {manifestPath} old8lang.{propertyName} {rawValue!.Trim()}",
                    location,
                    rawValue.Trim());
                considered.Add(source);
            }
            else
            {
                considered.Add(new TypeCheckSource(
                    TypeCheckSourceKind.ProjectConfig,
                    $"项目配置 {manifestPath} old8lang.{propertyName} {rawValue}",
                    location,
                    rawValue,
                    false));
                diagnostics.Add(new StaticSemanticDiagnostic(
                    StaticDiagnosticCodes.Configuration,
                    StaticSemanticDiagnosticSeverity.Warning,
                    $"项目配置无效：{location} 的值为 '{rawValue}'，已回退到上一优先级；可选值为 {string.Join(" / ", ValidValues)}。",
                    configUri, line, column, line, column,
                    StaticDiagnosticSource.ConfigSourceName,
                    "configuration"));
            }
        }
        catch (JsonException ex)
        {
            diagnostics.Add(new StaticSemanticDiagnostic(
                StaticDiagnosticCodes.Configuration,
                StaticSemanticDiagnosticSeverity.Warning,
                $"项目配置 {manifestPath} 不是有效 JSON：{ex.Message}；已回退到上一优先级。",
                configUri, 1, 0, 1, 0,
                StaticDiagnosticSource.ConfigSourceName,
                "configuration"));
        }
    }

    private static string? ExtractStringValue(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Null => null,
            _ => element.GetRawText()
        };
    }

    private static (int Line, int Column) FindPropertyLocation(string rawText, string propertyName)
    {
        var needle = $"\"{propertyName}\"";
        var index = rawText.IndexOf(needle, StringComparison.Ordinal);
        if (index < 0) return (1, 0);
        var line = 1;
        var column = 0;
        for (var i = 0; i < index; i++)
        {
            if (rawText[i] == '\n')
            {
                line++;
                column = 0;
            }
            else
            {
                column++;
            }
        }

        return (line, column);
    }

    public static string ToFileUri(string filePath)
    {
        var full = Path.GetFullPath(filePath);
        return new Uri(full).AbsoluteUri;
    }
}
