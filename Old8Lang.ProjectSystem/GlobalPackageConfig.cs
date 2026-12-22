using System.Text.Json;
using System.Text.Json.Serialization;

namespace Old8Lang.ProjectManagement;

/// <summary>
/// Old8Lang 全局包管理配置（位于 ~/.old8lang/config.json）
/// 协议唯一绑定 Old8Lang.PackageManager.Server，支持切换自建私有服务器地址。
/// </summary>
[Serializable]
public class GlobalPackageConfig
{
    /// <summary>
    /// 官方默认远程包仓库地址
    /// </summary>
    public const string DefaultRegistryUrl = "https://package.old8lang.site";

    /// <summary>
    /// 覆盖远程包仓库地址的环境变量名
    /// </summary>
    public const string RegistryEnvVar = "OLD8LANG_REGISTRY";

    /// <summary>
    /// 覆盖 API Key 的环境变量名
    /// </summary>
    public const string ApiKeyEnvVar = "OLD8LANG_API_KEY";

    /// <summary>
    /// 受信任模板发布者证书指纹列表环境变量（逗号或分号分隔）
    /// </summary>
    public const string TrustedTemplatePublishersEnvVar = "OLD8LANG_TRUSTED_TEMPLATE_PUBLISHERS";

    /// <summary>
    /// 默认远程 Old8Lang.PackageManager.Server 地址
    /// </summary>
    [JsonPropertyName("registry")]
    public string? Registry { get; set; }

    /// <summary>
    /// 远程包仓库发布/管理 API Key
    /// </summary>
    [JsonPropertyName("apiKey")]
    public string? ApiKey { get; set; }

    /// <summary>
    /// 受信任的远程模板发布者证书指纹列表（SHA-256 或 SHA-1 指纹）
    /// </summary>
    [JsonPropertyName("trustedTemplatePublishers")]
    public List<string>? TrustedTemplatePublishers { get; set; }

    /// <summary>
    /// 获取默认全局配置文件路径
    /// </summary>
    public static string GetDefaultConfigPath()
    {
        var homeDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(homeDir, ".old8lang", "config.json");
    }

    /// <summary>
    /// 加载全局包管理配置
    /// </summary>
    public static GlobalPackageConfig Load(string? configPath = null)
    {
        var path = configPath ?? GetDefaultConfigPath();
        if (!File.Exists(path))
        {
            return new GlobalPackageConfig();
        }

        try
        {
            var json = File.ReadAllText(path);
            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            };
            return JsonSerializer.Deserialize<GlobalPackageConfig>(json, options) ?? new GlobalPackageConfig();
        }
        catch (Exception caughtException) when (caughtException is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            return new GlobalPackageConfig();
        }
    }

    /// <summary>
    /// 保存全局包管理配置
    /// </summary>
    public void Save(string? configPath = null)
    {
        var path = configPath ?? GetDefaultConfigPath();
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        var json = JsonSerializer.Serialize(this, options);
        File.WriteAllText(path, json);
    }

    /// <summary>
    /// 按优先级解析唯一远程包仓库地址：
    /// CLI 参数 &gt; OLD8LANG_REGISTRY 环境变量 &gt; 项目 o8package.json &gt; ~/.old8lang/config.json &gt; 官方默认地址
    /// </summary>
    public static string ResolveRegistryUrl(
        string? cliRegistry = null,
        ProjectConfig? projectConfig = null,
        string? configPath = null)
    {
        if (!string.IsNullOrWhiteSpace(cliRegistry))
        {
            return NormalizeRegistryUrl(cliRegistry);
        }

        var envRegistry = Environment.GetEnvironmentVariable(RegistryEnvVar);
        if (!string.IsNullOrWhiteSpace(envRegistry))
        {
            return NormalizeRegistryUrl(envRegistry);
        }

        var projectRegistry = projectConfig?.GetEffectiveRegistryUrl();
        if (!string.IsNullOrWhiteSpace(projectRegistry))
        {
            return NormalizeRegistryUrl(projectRegistry);
        }

        var globalConfig = Load(configPath);
        if (!string.IsNullOrWhiteSpace(globalConfig.Registry))
        {
            return NormalizeRegistryUrl(globalConfig.Registry);
        }

        return DefaultRegistryUrl;
    }

    /// <summary>
    /// 解析用户级模板仓库地址：
    /// CLI --registry &gt; OLD8LANG_REGISTRY &gt; ~/.old8lang/config.json &gt; 官方默认地址。
    /// 刻意忽略当前项目 o8package.json 中的仓库配置，避免工作目录影响用户级模板安装来源。
    /// </summary>
    public static string ResolveTemplateRegistryUrl(
        string? cliRegistry = null,
        string? configPath = null)
    {
        return ResolveRegistryUrl(cliRegistry: cliRegistry, projectConfig: null, configPath: configPath);
    }

    /// <summary>
    /// 按优先级解析 API Key：
    /// CLI 参数 &gt; OLD8LANG_API_KEY 环境变量 &gt; ~/.old8lang/config.json
    /// </summary>
    public static string? ResolveApiKey(string? cliApiKey = null, string? configPath = null)
    {
        if (!string.IsNullOrWhiteSpace(cliApiKey))
        {
            return cliApiKey.Trim();
        }

        var envApiKey = Environment.GetEnvironmentVariable(ApiKeyEnvVar);
        if (!string.IsNullOrWhiteSpace(envApiKey))
        {
            return envApiKey.Trim();
        }

        var globalConfig = Load(configPath);
        return string.IsNullOrWhiteSpace(globalConfig.ApiKey) ? null : globalConfig.ApiKey.Trim();
    }

    /// <summary>
    /// 仅向与目标源同源的已配置仓库解析 API Key：
    /// CLI --api-key &gt; OLD8LANG_API_KEY &gt; ~/.old8lang/config.json（仅当目标源与全局配置源同源时发送）。
    /// 防止把默认源凭据泄露到其他自定义或第三方源。
    /// </summary>
    public static string? ResolveApiKeyForRegistry(
        string targetRegistryUrl,
        string? cliApiKey = null,
        string? configPath = null)
    {
        if (!string.IsNullOrWhiteSpace(cliApiKey))
        {
            return cliApiKey.Trim();
        }

        var envApiKey = Environment.GetEnvironmentVariable(ApiKeyEnvVar);
        if (!string.IsNullOrWhiteSpace(envApiKey))
        {
            return envApiKey.Trim();
        }

        var globalConfig = Load(configPath);
        if (string.IsNullOrWhiteSpace(globalConfig.ApiKey))
        {
            return null;
        }

        var configuredOrigin = string.IsNullOrWhiteSpace(globalConfig.Registry)
            ? DefaultRegistryUrl
            : NormalizeRegistryUrl(globalConfig.Registry);

        if (AreSameOrigin(configuredOrigin, NormalizeRegistryUrl(targetRegistryUrl)))
        {
            return globalConfig.ApiKey.Trim();
        }

        return null;
    }

    /// <summary>
    /// 解析受信任的远程模板发布者证书指纹集合（合并环境变量与全局配置文件）
    /// </summary>
    public static IReadOnlyList<string> ResolveTrustedTemplatePublishers(string? configPath = null)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddThumbprint(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            var normalized = raw.Trim()
                .Replace(":", string.Empty, StringComparison.Ordinal)
                .Replace("-", string.Empty, StringComparison.Ordinal)
                .Replace(" ", string.Empty, StringComparison.Ordinal)
                .ToUpperInvariant();
            if (normalized.Length > 0 && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        var envValue = Environment.GetEnvironmentVariable(TrustedTemplatePublishersEnvVar);
        if (!string.IsNullOrWhiteSpace(envValue))
        {
            foreach (var part in envValue.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
            {
                AddThumbprint(part);
            }
        }

        var globalConfig = Load(configPath);
        if (globalConfig.TrustedTemplatePublishers is { Count: > 0 })
        {
            foreach (var item in globalConfig.TrustedTemplatePublishers)
            {
                AddThumbprint(item);
            }
        }

        return result;
    }

    /// <summary>
    /// 脱敏仓库地址：移除 userinfo（user:pass@）、查询参数与片段，仅保留安全可持久化的规范根 URL
    /// </summary>
    public static string SanitizeRegistryUrl(string url)
    {
        var normalized = NormalizeRegistryUrl(url);
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
        {
            return normalized;
        }

        var builder = new UriBuilder(uri)
        {
            UserName = string.Empty,
            Password = string.Empty,
            Query = string.Empty,
            Fragment = string.Empty
        };

        var sanitized = builder.Uri.GetComponents(
            UriComponents.SchemeAndServer | UriComponents.Path,
            UriFormat.UriEscaped);
        return NormalizeRegistryUrl(sanitized);
    }

    /// <summary>
    /// 判断两个仓库地址是否同源（scheme + host + port 一致）
    /// </summary>
    public static bool AreSameOrigin(string leftUrl, string rightUrl)
    {
        if (!Uri.TryCreate(leftUrl, UriKind.Absolute, out var left) ||
            !Uri.TryCreate(rightUrl, UriKind.Absolute, out var right))
        {
            return false;
        }

        return string.Equals(left.Scheme, right.Scheme, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(left.Host, right.Host, StringComparison.OrdinalIgnoreCase) &&
               left.Port == right.Port;
    }

    /// <summary>
    /// 对日志或错误文本进行敏感凭据脱敏
    /// </summary>
    public static string RedactSecrets(string message, params string?[] secrets)
    {
        if (string.IsNullOrEmpty(message))
        {
            return message;
        }

        var output = message;
        foreach (var secret in secrets)
        {
            if (!string.IsNullOrWhiteSpace(secret))
            {
                output = output.Replace(secret, "***", StringComparison.Ordinal);
            }
        }

        return output;
    }

    /// <summary>
    /// 规范化远程包仓库地址（去掉末尾 / 及末尾重复的 /v3）
    /// </summary>
    public static string NormalizeRegistryUrl(string url)
    {
        var normalized = url.Trim().TrimEnd('/');
        if (normalized.EndsWith("/v3", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^3].TrimEnd('/');
        }

        return normalized;
    }
}
