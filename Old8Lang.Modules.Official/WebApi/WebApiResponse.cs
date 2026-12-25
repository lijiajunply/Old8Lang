using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.NetLib;

namespace Old8Lang.Modules.Official;

/// <summary>
/// 自定义状态码、正文和响应头的 HTTP 响应（Net.WebApiResponse）
/// </summary>
public sealed class WebApiResponse
{
    /// <summary>
    /// 由服务器决定的头，脚本设置后会与实际传输内容矛盾
    /// </summary>
    private static readonly HashSet<string> ServerControlledHeaders =
        new(["Content-Length", "Transfer-Encoding", "Connection"], StringComparer.OrdinalIgnoreCase);

    public WebApiResponse(int status) : this(status, null, null)
    {
    }

    public WebApiResponse(int status, object? body) : this(status, body, null)
    {
    }

    public WebApiResponse(int status, object? body, object? headers)
    {
        if (status is < 200 or > 599)
        {
            throw new HostArgumentException($"响应状态码 {status} 无效，必须在 200 到 599 之间。", nameof(status));
        }

        var converted = ConvertBody(body);
        if (status is 204 or 304 && converted.ContentType is not null)
        {
            throw new HostArgumentException($"状态码 {status} 不允许带正文。", nameof(body));
        }

        var contentType = converted.ContentType;
        var parsedHeaders = new List<KeyValuePair<string, string>>();
        foreach (var (name, value) in ReadHeaders(headers))
        {
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                contentType = value;
            }
            else
            {
                parsedHeaders.Add(new(name, value));
            }
        }

        Snapshot = converted with { StatusCode = status, ContentType = contentType, Headers = parsedHeaders };
    }

    internal WebApiResponse(WebApiResponseSnapshot snapshot)
    {
        Snapshot = snapshot;
    }

    internal WebApiResponseSnapshot Snapshot { get; private set; }

    /// <summary>状态码</summary>
    public int Status => Snapshot.StatusCode;

    /// <summary>
    /// 读取响应头，名称不区分大小写；不存在时返回 null，有多个值时取第一个
    /// </summary>
    public string? Header(string name) => name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)
        ? Snapshot.ContentType
        : Snapshot.Headers.Where(header => header.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
            .Select(header => header.Value).FirstOrDefault();

    /// <summary>
    /// 设置响应头，替换同名的已有值；值为字符串或字符串列表
    /// </summary>
    public void SetHeader(string name, object? value)
    {
        ValidateName(name);
        var values = ReadValues(name, value).ToArray();
        Snapshot = name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)
            ? Snapshot with { ContentType = values[0] }
            : Snapshot with
            {
                Headers =
                [
                    .. Snapshot.Headers.Where(header => !header.Key.Equals(name, StringComparison.OrdinalIgnoreCase)),
                    .. values.Select(item => new KeyValuePair<string, string>(name, item))
                ]
            };
    }

    private static WebApiResponseSnapshot ConvertBody(object? body)
    {
        try
        {
            return WebApiResponseConverter.ConvertBody(body);
        }
        catch (InvalidOperationException ex)
        {
            throw new HostArgumentException(ex.Message, nameof(body));
        }
    }

    private static IEnumerable<KeyValuePair<string, string>> ReadHeaders(object? headers)
    {
        IEnumerable<KeyValuePair<object?, object?>> entries = headers switch
        {
            // 语言里的 {} 是空列表，按没有响应头处理。
            null or NullLangValue or VoidLangValue or ListLangValue { Values.Count: 0 } or IList { Count: 0 } => [],
            DictionaryLangValue dictionary => dictionary.Value.Select(entry => new KeyValuePair<object?, object?>(entry.Key, entry.Value)),
            IDictionary dictionary => ReadEntries(dictionary),
            _ => throw new HostArgumentException("响应头必须是字典，例如 {\"Location\": \"/users/7\"}。", nameof(headers))
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in entries)
        {
            var name = AsText(key) ?? throw new HostArgumentException("响应头名称必须是字符串。", nameof(headers));
            ValidateName(name);
            if (!seen.Add(name))
            {
                throw new HostArgumentException($"响应头 '{name}' 重复；需要多个值时请使用字符串列表。", nameof(headers));
            }

            foreach (var item in ReadValues(name, value))
            {
                yield return new(name, item);
            }
        }
    }

    /// <summary>
    /// 必须走非泛型枚举：<c>Dictionary&lt;,&gt;</c> 的 LINQ 枚举得到的是 KeyValuePair，不能转成 DictionaryEntry
    /// </summary>
    private static IEnumerable<KeyValuePair<object?, object?>> ReadEntries(IDictionary dictionary)
    {
        foreach (DictionaryEntry entry in dictionary)
        {
            yield return new(entry.Key, entry.Value);
        }
    }

    private static IEnumerable<string> ReadValues(string name, object? value)
    {
        if (AsText(value) is { } single)
        {
            return [ValidateValue(name, single)];
        }

        IEnumerable<object?>? items = value switch
        {
            ListLangValue list => list.Values,
            ArrayLangValue array => array.RunResult,
            IList list => list.Cast<object?>(),
            _ => null
        };
        var values = items?.Select(AsText).ToArray();
        if (values is null or [] || values.Contains(null) ||
            (values.Length > 1 && name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)))
        {
            throw new HostArgumentException($"响应头 '{name}' 的值必须是字符串或非空的字符串列表。", nameof(value));
        }

        return values.Select(item => ValidateValue(name, item!));
    }

    private static string? AsText(object? value) => value switch
    {
        string text => text,
        StringLangValue text => text.Value,
        _ => null
    };

    private static void ValidateName(string name)
    {
        if (name.Length == 0 || !name.All(c => char.IsAsciiLetterOrDigit(c) || "!#$%&'*+-.^_`|~".Contains(c)))
        {
            throw new HostArgumentException($"响应头名称 '{name}' 不合法。", nameof(name));
        }

        if (ServerControlledHeaders.Contains(name))
        {
            throw new HostArgumentException($"响应头 '{name}' 由服务器决定，不允许设置。", nameof(name));
        }
    }

    /// <summary>
    /// 只允许可见 ASCII 与空格。非 ASCII 字符在写入连接时可能被截断成回车或换行，因此一并拒绝。
    /// </summary>
    private static string ValidateValue(string name, string value) => value.All(c => c is >= ' ' and <= '~')
        ? value
        : throw new HostArgumentException(
            $"响应头 '{name}' 的值含有控制字符或非 ASCII 字符；中文等内容请先做 URL 编码。", nameof(value));
}
