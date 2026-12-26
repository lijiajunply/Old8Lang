namespace Old8Lang.Ide.Core.Lsp;

/// <summary>
/// 统一 Windows 盘符写法：语言服务器返回小写盘符或 <c>c%3A</c>，IDE 与操作系统使用大写盘符。
/// </summary>
public static class DocumentPathConverter
{
    /// <summary>
    /// 去掉 URI 路径中盘符前的斜杠，并把盘符换成大写；没有盘符的路径（含网络共享）原样返回。
    /// 盘符之后的大小写保持不变。
    /// </summary>
    public static string NormalizeWindowsPath(string path)
    {
        var start = path is ['/' or '\\', _, ':', ..] ? 1 : 0;
        return path.Length >= start + 2 && char.IsAsciiLetter(path[start]) && path[start + 1] == ':'
            ? char.ToUpperInvariant(path[start]) + path[(start + 1)..].Replace('/', '\\')
            : path;
    }

    internal static string NormalizeLocalPath(string path) =>
        OperatingSystem.IsWindows() ? NormalizeWindowsPath(path) : path;

    /// <summary>把服务器返回的文件 URI 换成与 <see cref="LspClient.ToDocumentUri"/> 一致的写法</summary>
    internal static string NormalizeServerUri(string uri) =>
        OperatingSystem.IsWindows() && uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            ? LspClient.ToDocumentUri(LspClient.FromDocumentUri(uri))
            : uri;
}
