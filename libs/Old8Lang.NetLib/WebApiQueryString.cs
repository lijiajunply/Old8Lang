namespace Old8Lang.NetLib;

/// <summary>
/// 查询字符串解析
/// </summary>
public static class WebApiQueryString
{
    /// <summary>
    /// 解析查询字符串；名称区分大小写，同名参数保留第一个，没有等号的参数值为空字符串
    /// </summary>
    public static IReadOnlyDictionary<string, string> Parse(string? query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in (query ?? string.Empty).TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var name = separator < 0 ? pair : pair[..separator];
            var value = separator < 0 ? string.Empty : pair[(separator + 1)..];
            result.TryAdd(Decode(name), Decode(value));
        }

        return result;
    }

    private static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));
}
