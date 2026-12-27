using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 文档 URI 与本地路径的统一换算。
/// </summary>
/// <remarks>
/// Windows 上同一文件会以 <c>file:///C:/</c>、<c>file:///c:/</c> 与 <c>file:///c%3A/</c> 三种写法出现：
/// 协议库总是输出小写盘符，操作系统与 .NET 则使用大写盘符。盘符不区分大小写，因此只统一盘符写法；
/// 盘符之后的部分保持原样，不把大小写不同的目录或文件视为同一个。
/// </remarks>
public static class DocumentUriPaths
{
    private const string FilePrefix = "file:///";

    /// <summary>按 <see cref="Canonicalize(string)"/> 的结果比较文档 URI</summary>
    public static IEqualityComparer<string> UriComparer { get; } = new CanonicalUriComparer();

    /// <summary>把带盘符的文件 URI 换成与协议处理器一致的写法；其他 URI 原样返回</summary>
    public static string Canonicalize(string uri) => Canonicalize(uri, OperatingSystem.IsWindows());

    internal static string Canonicalize(string uri, bool isWindows) =>
        isWindows && HasDrive(uri) ? DocumentUri.From(uri).ToString() : uri;

    /// <summary>取得文件 URI 对应的本地路径，Windows 盘符为大写</summary>
    public static string ToFilePath(string uri) => ToFilePath(DocumentUri.From(uri));

    /// <inheritdoc cref="ToFilePath(string)"/>
    public static string ToFilePath(DocumentUri uri) => NormalizeDrive(uri.GetFileSystemPath());

    /// <summary>把 Windows 路径的盘符换成大写；其他路径原样返回</summary>
    public static string NormalizeDrive(string path) => NormalizeDrive(path, OperatingSystem.IsWindows());

    internal static string NormalizeDrive(string path, bool isWindows) =>
        isWindows && path is [>= 'a' and <= 'z', ':', ..]
            ? char.ToUpperInvariant(path[0]) + path[1..]
            : path;

    private static bool HasDrive(string uri)
    {
        if (!uri.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = uri.AsSpan(FilePrefix.Length);
        return rest.Length >= 2 && char.IsAsciiLetter(rest[0]) &&
               (rest[1] == ':' || rest[1..].StartsWith("%3A", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class CanonicalUriComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) =>
            string.Equals(x, y, StringComparison.Ordinal) ||
            (x is not null && y is not null &&
             string.Equals(Canonicalize(x), Canonicalize(y), StringComparison.Ordinal));

        public int GetHashCode(string obj) => StringComparer.Ordinal.GetHashCode(Canonicalize(obj));
    }
}
