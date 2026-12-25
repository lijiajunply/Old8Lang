namespace Old8Lang.NetLib;

/// <summary>
/// 路由匹配结果。<see cref="Handler"/> 为空时，<see cref="AllowedMethods"/> 为空表示路径不存在，否则表示方法不匹配。
/// </summary>
public sealed record WebApiRouteMatch(
    Func<WebApiRequestSnapshot, WebApiResponseSnapshot>? Handler,
    IReadOnlyDictionary<string, string> Parameters,
    IReadOnlyList<string> AllowedMethods);

/// <summary>
/// 按路径段匹配的路由表：每一段固定文字优先于参数，结果与注册顺序无关。
/// 注册阶段由调用方加锁；开始匹配后不再修改，因此匹配无需加锁。
/// </summary>
public sealed class WebApiRouteTable
{
    private static readonly Dictionary<string, string> NoParameters = new(StringComparer.Ordinal);

    private static readonly HashSet<string> SupportedMethods =
        new(["GET", "POST", "PUT", "DELETE", "PATCH"], StringComparer.OrdinalIgnoreCase);

    private readonly Node _root = new();

    /// <summary>
    /// 注册路由；只有参数名不同的两条路径视为同一条
    /// </summary>
    public void Add(string method, string path, Func<WebApiRequestSnapshot, WebApiResponseSnapshot> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (string.IsNullOrWhiteSpace(method) || !SupportedMethods.Contains(method))
        {
            throw new ArgumentException($"不支持的 HTTP 方法 '{method}'，可用方法为 GET、POST、PUT、DELETE、PATCH。", nameof(method));
        }

        var normalizedMethod = method.ToUpperInvariant();
        var normalizedPath = Normalize(path);

        // 先校验完整路径再建节点，非法路径不会在表中留下残余。
        var parameterNames = new List<string>();
        var segments = Split(normalizedPath).Select(segment => ParseSegment(segment, normalizedPath, parameterNames)).ToArray();

        var node = _root;
        foreach (var segment in segments)
        {
            node = segment is null ? node.Parameter ??= new Node() : node.GetOrAddFixed(segment);
        }

        if (!node.Routes.TryAdd(normalizedMethod, new Route(handler, [.. parameterNames])))
        {
            throw new InvalidOperationException($"路由 '{normalizedMethod} {normalizedPath}' 已注册，禁止重复注册。");
        }
    }

    /// <summary>
    /// 匹配请求路径（传入未解码的路径）
    /// </summary>
    public WebApiRouteMatch Match(string method, string path)
    {
        // 先切分再解码，%2F 不会变成新的分段。
        var segments = Split(path).Select(Uri.UnescapeDataString).ToArray();
        var allowed = new SortedSet<string>(StringComparer.Ordinal);
        var values = new Stack<string>();
        return Find(_root, segments, 0, method, values, allowed)
               ?? new WebApiRouteMatch(null, NoParameters, [.. allowed]);
    }

    private static WebApiRouteMatch? Find(
        Node node,
        string[] segments,
        int index,
        string method,
        Stack<string> values,
        SortedSet<string> allowed)
    {
        if (index == segments.Length)
        {
            if (node.Routes.TryGetValue(method, out var route))
            {
                return new WebApiRouteMatch(route.Handler, BindParameters(route, values), []);
            }

            allowed.UnionWith(node.Routes.Keys);
            return null;
        }

        var segment = segments[index];
        if (node.Fixed.TryGetValue(segment, out var next) &&
            Find(next, segments, index + 1, method, values, allowed) is { } fixedMatch)
        {
            return fixedMatch;
        }

        if (node.Parameter is null || segment.Length == 0)
        {
            return null;
        }

        values.Push(segment);
        var match = Find(node.Parameter, segments, index + 1, method, values, allowed);
        values.Pop();
        return match;
    }

    private static Dictionary<string, string> BindParameters(Route route, Stack<string> values)
    {
        if (route.ParameterNames.Length == 0)
        {
            return NoParameters;
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var index = route.ParameterNames.Length;
        foreach (var value in values)
        {
            result[route.ParameterNames[--index]] = value;
        }

        return result;
    }

    /// <summary>
    /// 固定段返回解码后的文字，参数段返回 <c>null</c> 并记录参数名
    /// </summary>
    private static string? ParseSegment(string segment, string path, List<string> parameterNames)
    {
        if (!segment.Contains('{') && !segment.Contains('}'))
        {
            return Uri.UnescapeDataString(segment);
        }

        var name = segment.Length > 2 && segment[0] == '{' && segment[^1] == '}' ? segment[1..^1] : string.Empty;
        if (name.Length == 0 || char.IsAsciiDigit(name[0]) || !name.All(c => char.IsLetterOrDigit(c) || c == '_'))
        {
            throw new ArgumentException(
                $"路由 '{path}' 中的 '{segment}' 无效：参数必须占据完整的一段，写成 {{name}}，名称由字母、数字和下划线组成且不以数字开头。",
                nameof(path));
        }

        if (parameterNames.Contains(name))
        {
            throw new ArgumentException($"路由 '{path}' 中的参数名 '{name}' 重复。", nameof(path));
        }

        parameterNames.Add(name);
        return null;
    }

    private static string[] Split(string path) => (path.StartsWith('/') ? path[1..] : path).Split('/');

    private static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("路由路径不能为空。", nameof(path));
        }

        var trimmed = path.Trim();
        var queryIndex = trimmed.IndexOf('?');
        if (queryIndex >= 0)
        {
            trimmed = trimmed[..queryIndex];
        }

        return trimmed.StartsWith('/') ? trimmed : "/" + trimmed;
    }

    private sealed record Route(
        Func<WebApiRequestSnapshot, WebApiResponseSnapshot> Handler,
        string[] ParameterNames);

    private sealed class Node
    {
        public Dictionary<string, Node> Fixed { get; } = new(StringComparer.Ordinal);

        public Node? Parameter { get; set; }

        public Dictionary<string, Route> Routes { get; } = new(StringComparer.Ordinal);

        public Node GetOrAddFixed(string segment)
        {
            if (!Fixed.TryGetValue(segment, out var node))
            {
                node = new Node();
                Fixed[segment] = node;
            }

            return node;
        }
    }
}
