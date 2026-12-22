using Newtonsoft.Json.Linq;

namespace Old8Lang.LanguageServer.Services;

/// <summary>某个项目根的工具配置（由客户端按根发送，不包含环境变量值）。</summary>
public sealed record WorkspaceProjectConfiguration(
    string RootDirectory,
    string? RootUri,
    string? Mode,
    int ConfigRevision,
    string DiagnosticsLevel,
    IReadOnlyDictionary<string, string> RuleSeverities,
    bool ParameterHintsEnabled,
    bool InferredTypeHintsEnabled,
    bool CodeLensReferencesEnabled)
{
    /// <summary>配置来源中提供的原始执行模式字符串（含未识别值），用于区分配置缺失与非法配置。</summary>
    public string? RawMode { get; init; }
}

/// <summary>
/// 按项目根保存编辑器配置，并从 <c>o8package.json</c> 的 <c>old8lang.runtime</c> 解析默认模式。
/// 未识别的模式显式回退为 null（只做通用检查），且一个根的配置不会泄漏给其他根。
/// </summary>
public sealed class WorkspaceConfigurationStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, WorkspaceProjectConfiguration> _byRoot = new(StringComparer.OrdinalIgnoreCase);
    private int _revision;
    private string? _lastWarning;

    public int Revision
    {
        get
        {
            lock (_gate)
            {
                return _revision;
            }
        }
    }

    public string? LastWarning
    {
        get
        {
            lock (_gate)
            {
                return _lastWarning;
            }
        }
    }

    public static string NormalizeRoot(string? root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return string.Empty;
        }

        var value = root.Trim();
        if (value.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                value = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.From(value).GetFileSystemPath();
            }
            catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
                // 保留原始值
            }
        }

        try
        {
            return Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return value;
        }
    }

    /// <summary>
    /// 应用 <c>workspace/didChangeConfiguration</c> 的 settings 对象。
    /// 支持 <c>{ old8lang: { projects: [...] } }</c> 与直接 <c>{ projects: [...] }</c>。
    /// </summary>
    public void Apply(JToken? settings, int? explicitRevision = null)
    {
        var payload = Unwrap(settings);
        var parsed = new Dictionary<string, WorkspaceProjectConfiguration>(StringComparer.OrdinalIgnoreCase);
        string? warning = null;

        if (payload?["projects"] is JArray projects)
        {
            foreach (var entry in projects.OfType<JObject>())
            {
                var rootRaw = entry["rootUri"]?.Value<string>() ?? entry["root"]?.Value<string>();
                var normalized = NormalizeRoot(rootRaw);
                if (string.IsNullOrEmpty(normalized))
                {
                    warning ??= "项目配置缺少 rootUri，已忽略该条目。";
                    continue;
                }

                var modeRaw = entry["mode"]?.Value<string>();
                var mode = NormalizeMode(modeRaw);
                if (!string.IsNullOrWhiteSpace(modeRaw) && mode == null)
                {
                    warning ??= $"未识别的执行模式 '{modeRaw}'，已回退为通用检查。";
                }

                var rules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (entry["rules"] is JObject rulesObj)
                {
                    foreach (var property in rulesObj.Properties())
                    {
                        if (property.Value.Type == JTokenType.String)
                        {
                            rules[property.Name] = property.Value.Value<string>() ?? "warning";
                        }
                    }
                }

                var inlay = entry["inlayHints"] as JObject;
                var parameterHints = ReadBool(entry, "parameterHints", inlay, "parameterHints", true);
                var inferredTypes = ReadBool(entry, "inferredTypes", inlay, "inferredTypes", false);
                var codeLensReferences = ReadBool(entry, "codeLensReferences", entry, "codeLens", true);

                parsed[normalized] = new WorkspaceProjectConfiguration(
                    normalized,
                    DocumentUriFromPath(normalized),
                    mode,
                    entry["configRevision"]?.Value<int?>() ?? 0,
                    entry["diagnosticsLevel"]?.Value<string>() ?? "warning",
                    rules,
                    parameterHints,
                    inferredTypes,
                    codeLensReferences)
                {
                    RawMode = modeRaw
                };
            }
        }

        lock (_gate)
        {
            _byRoot.Clear();
            foreach (var pair in parsed)
            {
                _byRoot[pair.Key] = pair.Value;
            }

            _revision = explicitRevision.HasValue && explicitRevision.Value > 0
                ? explicitRevision.Value
                : _revision + 1;
            _lastWarning = warning;
        }
    }

    private static JObject? Unwrap(JToken? settings)
    {
        if (settings is not JObject root)
        {
            return null;
        }

        if (root["projects"] is JArray)
        {
            return root;
        }

        if (root["old8lang"] is JObject old8)
        {
            return old8;
        }

        if (root["settings"] is JObject nested)
        {
            return Unwrap(nested);
        }

        return root;
    }

    private static bool ReadBool(JObject entry, string key, JObject? nested, string nestedKey, bool fallback)
    {
        if (entry[key] is JValue v)
        {
            if (v.Type == JTokenType.Boolean)
            {
                return v.Value<bool>();
            }

            if (v.Type == JTokenType.String && bool.TryParse(v.Value<string>(), out var parsed))
            {
                return parsed;
            }
        }

        if (nested?[nestedKey] is JValue nestedValue)
        {
            if (nestedValue.Type == JTokenType.Boolean)
            {
                return nestedValue.Value<bool>();
            }

            if (nestedValue.Type == JTokenType.String && bool.TryParse(nestedValue.Value<string>(), out var parsed))
            {
                return parsed;
            }
        }

        return fallback;
    }

    public static string? NormalizeMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
        {
            return null;
        }

        return mode.Trim().ToLowerInvariant() switch
        {
            "interpreter" or "interpret" or "script" or "f" => "interpreter",
            "il" or "compiler" or "compile" or "c" => "il",
            "vm" or "virtualmachine" or "virtual-machine" => "vm",
            _ => null
        };
    }

    public WorkspaceProjectConfiguration? GetExplicit(string? rootDirectoryOrUri)
    {
        var normalized = NormalizeRoot(rootDirectoryOrUri);
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        lock (_gate)
        {
            return _byRoot.TryGetValue(normalized, out var config) ? config : null;
        }
    }

    /// <summary>
    /// 解析 URI 所属项目的有效配置：显式配置优先，其次清单 <c>old8lang.runtime</c>，未知模式返回 null。
    /// </summary>
    public WorkspaceProjectConfiguration? GetForUri(string uri, IReadOnlyList<string>? workspaceRoots)
    {
        var context = ProjectContextResolver.ResolveForUri(uri, workspaceRoots);
        var rootKey = context.RootDirectory ?? context.Key;
        WorkspaceProjectConfiguration? explicitConfig = null;
        if (!string.IsNullOrEmpty(rootKey))
        {
            explicitConfig = GetExplicit(rootKey);
        }

        if (explicitConfig != null)
        {
            return explicitConfig with
            {
                ConfigRevision = explicitConfig.ConfigRevision > 0 ? explicitConfig.ConfigRevision : Revision
            };
        }

        var (manifestMode, manifestRawMode) = ReadManifestRuntime(context.ConfigPath);
        if (string.IsNullOrEmpty(rootKey))
        {
            return null;
        }

        return new WorkspaceProjectConfiguration(
            rootKey,
            DocumentUriFromPath(rootKey),
            manifestMode,
            Revision,
            "warning",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            true,
            false,
            true)
        {
            RawMode = manifestRawMode
        };
    }

    private static (string? Mode, string? RawMode) ReadManifestRuntime(string? manifestPath)
    {
        if (string.IsNullOrEmpty(manifestPath) || !File.Exists(manifestPath))
        {
            return (null, null);
        }

        try
        {
            var json = JObject.Parse(File.ReadAllText(manifestPath));
            var runtimeToken = json["old8lang"]?["runtime"];
            if (runtimeToken == null || runtimeToken.Type == JTokenType.Null)
            {
                return (null, null);
            }

            var raw = runtimeToken.Type == JTokenType.String
                ? runtimeToken.Value<string>()
                : runtimeToken.ToString();
            return (NormalizeMode(raw), raw);
        }
        catch (Exception caughtException) when (caughtException is Newtonsoft.Json.JsonException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return (null, null);
        }
    }

    private static string? DocumentUriFromPath(string path)
    {
        try
        {
            return OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(path).ToString();
        }
        catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
            return null;
        }
    }
}
