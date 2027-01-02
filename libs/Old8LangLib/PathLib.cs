using System.Collections;
using System.Globalization;

namespace Old8LangLib;

/// <summary>
/// 跨平台路径工具模块（模块名 <c>Path</c>）：封装 <see cref="System.IO.Path"/> 并提供字典序路径规范化。
/// </summary>
public static class PathLib
{
    private static readonly char Separator = Path.DirectorySeparatorChar;

    /// <summary>拼接路径片段；支持多个字符串实参或单个字符串列表/数组。</summary>
    public static string Join(object? first = null, object? second = null, object? third = null,
        object? fourth = null, object? fifth = null, object? sixth = null)
    {
        var flattened = new List<string>();
        CollectParts(first, flattened);
        CollectParts(second, flattened);
        CollectParts(third, flattened);
        CollectParts(fourth, flattened);
        CollectParts(fifth, flattened);
        CollectParts(sixth, flattened);
        if (flattened.Count == 0) return string.Empty;
        return Path.Combine([.. flattened]);
    }

    /// <summary>拼接路径片段（<see cref="Join"/> 的别名）。</summary>
    public static string Combine(object? first = null, object? second = null, object? third = null,
        object? fourth = null, object? fifth = null, object? sixth = null) =>
        Join(first, second, third, fourth, fifth, sixth);

    /// <summary>路径归一化</summary>
    public static string Normalize(string path)
    {
        if (string.IsNullOrEmpty(path)) return string.Empty;
        var normalized = path.Replace('\\', '/');
        var rooted = normalized.StartsWith('/');
        var drive = string.Empty;
        if (normalized.Length >= 2 && normalized[1] == ':')
        {
            drive = normalized[..2];
            normalized = normalized[2..];
            rooted = rooted || normalized.StartsWith('/');
        }

        var segments = new List<string>();
        foreach (var segment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".") continue;
            if (segment == "..")
            {
                if (segments.Count > 0 && segments[^1] != "..")
                    segments.RemoveAt(segments.Count - 1);
                else if (!rooted)
                    segments.Add("..");
                continue;
            }

            segments.Add(segment);
        }

        var body = string.Join(Separator, segments);
        if (drive.Length > 0)
            return drive + (rooted ? Separator.ToString() : string.Empty) + body;
        if (rooted) return Separator + body;
        return body.Length == 0 ? "." : body;
    }

    /// <summary>目录部分</summary>
    public static string DirName(string path)
    {
        if (string.IsNullOrEmpty(path)) return string.Empty;
        var directory = Path.GetDirectoryName(path);
        return directory ?? string.Empty;
    }

    /// <summary>文件名部分（不含目录）</summary>
    public static string BaseName(string path)
    {
        if (string.IsNullOrEmpty(path)) return string.Empty;
        var trimmed = path.TrimEnd('/', '\\');
        if (trimmed.Length == 0) return path.Length > 0 ? path[..1] : string.Empty;
        return Path.GetFileName(trimmed);
    }

    /// <summary>扩展名（含点号；没有扩展名时为空字符串）</summary>
    public static string Extension(string path) => Path.GetExtension(path);

    /// <summary>去掉扩展名的路径</summary>
    public static string WithoutExtension(string path) => Path.ChangeExtension(path, null) ?? string.Empty;

    /// <summary>是否为绝对路径</summary>
    public static bool IsAbsolute(string path) =>
        Path.IsPathRooted(path) || path.StartsWith('/') || path.StartsWith('\\') ||
        (path.Length >= 2 && path[1] == ':');

    /// <summary>计算 <paramref name="path"/> 相对于 <paramref name="basePath"/> 的相对路径</summary>
    public static string RelativeTo(string path, string basePath)
    {
        if (string.IsNullOrEmpty(basePath)) return Normalize(path);
        var relative = Path.GetRelativePath(basePath, path);
        return relative.Replace('\\', Separator).Replace('/', Separator);
    }

    /// <summary>系统路径分隔符</summary>
    public static string SeparatorText() => Separator.ToString();

    private static void CollectParts(object? value, List<string> result)
    {
        switch (value)
        {
            case null:
                return;
            case string text:
                if (text.Length > 0) result.Add(text);
                return;
            case IEnumerable enumerable:
                foreach (var item in enumerable)
                    CollectParts(item, result);
                return;
            default:
                result.Add(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
                return;
        }
    }
}
