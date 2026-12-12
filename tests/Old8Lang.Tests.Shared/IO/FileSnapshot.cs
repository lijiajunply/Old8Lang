using System.Security.Cryptography;

namespace Old8Lang.Tests.Shared.IO;

/// <summary>精确文件副作用快照：相对路径 → SHA-256。</summary>
public static class FileSnapshot
{
    public static IReadOnlyDictionary<string, string> Capture(string root)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(root)) return result;

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            result[relative] = Hash(file);
        }

        return result;
    }

    public static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static IReadOnlyList<string> Diff(
        IReadOnlyDictionary<string, string> expected,
        IReadOnlyDictionary<string, string> actual)
    {
        var diff = new List<string>();
        foreach (var (path, hash) in expected)
        {
            if (!actual.TryGetValue(path, out var got))
                diff.Add($"missing:{path}");
            else if (!string.Equals(hash, got, StringComparison.Ordinal))
                diff.Add($"changed:{path}");
        }

        foreach (var path in actual.Keys)
            if (!expected.ContainsKey(path))
                diff.Add($"extra:{path}");

        return diff;
    }
}
