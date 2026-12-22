using System.Text.Json;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 文档所属项目的上下文。项目根由最近的 <c>o8package.json</c> 决定；
/// 没有清单时使用所属工作区根（独立文件使用其所在目录）。
/// </summary>
public sealed record ProjectContext(
    string? RootDirectory,
    string? ConfigPath,
    string? ProjectName,
    bool IsValidManifest,
    string? ManifestError)
{
    /// <summary>用于声明身份与项目隔离的稳定键</summary>
    public string Key => RootDirectory ?? string.Empty;

    /// <summary>无项目上下文（虚拟 URI 或未配置根目录）</summary>
    public static ProjectContext None { get; } = new(null, null, null, true, null);
}

/// <summary>
/// 按文件路径解析项目根，供索引与绑定解析共用。
/// </summary>
public static class ProjectContextResolver
{
    private const string ManifestFileName = "o8package.json";

    /// <summary>
    /// 从文档所属工作区根向上寻找最近的 o8package.json。
    /// </summary>
    public static ProjectContext Resolve(string? filePath, IReadOnlyList<string>? workspaceRoots)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return ProjectContext.None;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(filePath);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return ProjectContext.None;
        }

        var directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(directory))
        {
            return ProjectContext.None;
        }

        var owningRoot = FindOwningRoot(fullPath, workspaceRoots);
        var stopDirectory = owningRoot ?? directory;
        var current = directory;
        var visited = 0;

        while (!string.IsNullOrEmpty(current) && visited++ < 256)
        {
            var manifestPath = Path.Combine(current, ManifestFileName);
            if (File.Exists(manifestPath))
            {
                return BuildContext(current, manifestPath);
            }

            if (IsSamePath(current, stopDirectory))
            {
                break;
            }

            var parent = Directory.GetParent(current)?.FullName;
            if (string.IsNullOrEmpty(parent) ||
                (owningRoot != null && !IsPathWithin(parent, owningRoot)))
            {
                break;
            }

            current = parent;
        }

        return new ProjectContext(stopDirectory, null, null, true, null);
    }

    /// <summary>解析给定文档 URI 所属项目</summary>
    public static ProjectContext ResolveForUri(string uri, IReadOnlyList<string>? workspaceRoots)
    {
        try
        {
            if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile)
            {
                var path = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.From(uri).GetFileSystemPath();
                return Resolve(path, workspaceRoots);
            }
        }
        catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
            // 忽略非法 URI
        }

        return ProjectContext.None;
    }

    private static ProjectContext BuildContext(string rootDirectory, string manifestPath)
    {
        try
        {
            var text = File.ReadAllText(manifestPath);
            using var document = JsonDocument.Parse(text);
            string? projectName = null;
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (document.RootElement.TryGetProperty("projectName", out var projectNameElement) &&
                    projectNameElement.ValueKind == JsonValueKind.String)
                {
                    projectName = projectNameElement.GetString();
                }
                else if (document.RootElement.TryGetProperty("name", out var nameElement) &&
                         nameElement.ValueKind == JsonValueKind.String)
                {
                    projectName = nameElement.GetString();
                }
            }

            return new ProjectContext(rootDirectory, manifestPath, projectName, true, null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            return new ProjectContext(rootDirectory, manifestPath, null, false, ex.Message);
        }
    }

    private static string? FindOwningRoot(string filePath, IReadOnlyList<string>? roots)
    {
        if (roots == null || roots.Count == 0)
        {
            return null;
        }

        string? best = null;
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            string fullRoot;
            try
            {
                fullRoot = Path.GetFullPath(root);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                continue;
            }

            if (!IsPathWithin(filePath, fullRoot))
            {
                continue;
            }

            if (best == null || fullRoot.Length > best.Length)
            {
                best = fullRoot;
            }
        }

        return best;
    }

    internal static bool IsPathWithin(string path, string directory)
    {
        var normalizedPath = Normalize(path);
        var normalizedDirectory = Normalize(directory);
        if (string.Equals(normalizedPath, normalizedDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefix = normalizedDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? normalizedDirectory
            : normalizedDirectory + Path.DirectorySeparatorChar;
        return normalizedPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return path;
        }
    }

    private static bool IsSamePath(string left, string right)
    {
        return string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);
    }
}
