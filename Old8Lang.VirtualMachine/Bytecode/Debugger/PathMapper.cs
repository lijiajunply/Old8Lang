namespace Old8Lang.Bytecode.Debugger;

/// <summary>
/// DAP 远程调试的双向路径映射：客户端（编辑器）本地根目录 ↔ 服务端（程序运行处）根目录。
/// 空映射时原样返回，因此本地调试无需额外配置。
/// </summary>
public sealed class PathMapper
{
    private readonly (string ClientRoot, string ServerRoot)[] _mappings;

    public PathMapper(IEnumerable<(string ClientRoot, string ServerRoot)> mappings)
    {
        _mappings = mappings
            .Where(m => !string.IsNullOrWhiteSpace(m.ClientRoot) && !string.IsNullOrWhiteSpace(m.ServerRoot))
            .Select(m => (ClientRoot: TrimSeparators(m.ClientRoot), ServerRoot: TrimSeparators(m.ServerRoot)))
            .OrderByDescending(m => m.ClientRoot.Length)
            .ToArray();
    }

    public static PathMapper Empty { get; } = new([]);

    public bool IsEmpty => _mappings.Length == 0;

    /// <summary>把客户端路径转换成服务端路径；无匹配时返回原路径。</summary>
    public string MapClientToServer(string path) => Map(path, toServer: true);

    /// <summary>把服务端路径转换成客户端路径；无匹配时返回原路径。</summary>
    public string MapServerToClient(string path) => Map(path, toServer: false);

    private string Map(string path, bool toServer)
    {
        if (string.IsNullOrWhiteSpace(path) || IsEmpty)
        {
            return path;
        }

        var normalized = path.Replace('\\', '/');
        foreach (var (clientRoot, serverRoot) in _mappings)
        {
            var from = toServer ? clientRoot : serverRoot;
            var to = toServer ? serverRoot : clientRoot;
            if (!normalized.StartsWith(from, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // 避免把 /root2 误判为 /root 的子路径
            if (normalized.Length > from.Length && normalized[from.Length] != '/')
            {
                continue;
            }

            var rest = normalized[from.Length..].TrimStart('/');
            var mapped = rest.Length == 0 ? to : to + "/" + rest;
            // 双向都保持正斜杠：客户端与服务端共享同一套路径字面量，Windows 盘符由 TrimSeparators 统一成 C:/。
            return mapped;
        }

        return path;
    }

    private static string TrimSeparators(string value) => value.Replace('\\', '/').TrimEnd('/');
}
