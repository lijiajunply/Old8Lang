using System.Text.Json;
using Old8Lang.Ide.Core.Documents;

namespace Old8Lang.Ide.Core.Workspace;

/// <summary>
/// 使用者对各项目的信任决定，保存在用户配置目录的 <c>trusted-projects.json</c>。
/// 不写入项目目录，项目因此不能声明自己可信；文件缺失或损坏时一律视为没有决定
/// </summary>
public sealed class ProjectTrustStore
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly string _path;
    private readonly Dictionary<string, bool> _decisions;

    /// <param name="settingsFilePath">全局设置文件的路径，信任文件与它放在同一目录</param>
    public ProjectTrustStore(string settingsFilePath)
    {
        _path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsFilePath))!, "trusted-projects.json");
        _decisions = Load(_path);
    }

    public IReadOnlyList<string> TrustedRoots => [.. _decisions.Where(item => item.Value).Select(item => item.Key)];

    /// <summary>是否信任；还没有决定时为空</summary>
    public bool? Get(string root) => _decisions.TryGetValue(Normalize(root), out var trusted) ? trusted : null;

    /// <summary>保存决定；无法写入文件时本次运行内仍然有效，返回 <c>false</c></summary>
    public bool Set(string root, bool trusted)
    {
        _decisions[Normalize(root)] = trusted;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            AtomicFile.Save(_path, JsonSerializer.Serialize(_decisions, new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static Dictionary<string, bool> Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(path)) is { } saved)
            {
                return new Dictionary<string, bool>(saved, PathComparer);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 视为没有决定，会重新询问
        }

        return new Dictionary<string, bool>(PathComparer);
    }

    private static string Normalize(string root) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
}
