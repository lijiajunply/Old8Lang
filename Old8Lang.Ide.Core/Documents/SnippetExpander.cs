using System.Text;

namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// 把 LSP 片段（<c>insertTextFormat=2</c>）展开成纯文本，不把 <c>$1</c>/<c>${1:...}</c>
/// 之类的占位符暴露给用户；返回首个占位符的落点作为光标位置。
/// </summary>
public static class SnippetExpander
{
    public sealed record Placeholder(int Index, int Start, int End);
    public sealed record Result(string Text, int CaretOffset, IReadOnlyList<Placeholder> Placeholders);

    public static Result Expand(string snippet)
    {
        var sb = new StringBuilder(snippet.Length);
        var firstPlaceholderOffset = -1;
        var placeholders = new List<Placeholder>();

        for (var i = 0; i < snippet.Length; i++)
        {
            var c = snippet[i];
            if (c == '\\' && i + 1 < snippet.Length && snippet[i + 1] is '$' or '}' or '\\')
            {
                sb.Append(snippet[i + 1]);
                i++;
                continue;
            }

            if (c != '$')
            {
                sb.Append(c);
                continue;
            }

            var parsed = TryParsePlaceholder(snippet, i);
            if (parsed is null)
            {
                sb.Append(c);
                continue;
            }

            var (index, text, length) = parsed.Value;
            var placeholderStart = sb.Length;
            if (index == 0)
            {
                firstPlaceholderOffset = sb.Length;
            }
            else if (firstPlaceholderOffset < 0)
            {
                firstPlaceholderOffset = sb.Length;
            }

            sb.Append(text);
            placeholders.Add(new Placeholder(index, placeholderStart, sb.Length));
            i += length - 1;
        }

        var caret = firstPlaceholderOffset >= 0 ? firstPlaceholderOffset : sb.Length;
        return new Result(sb.ToString(), caret, placeholders);
    }

    private static (int Index, string Text, int Length)? TryParsePlaceholder(string snippet, int dollarIndex)
    {
        var i = dollarIndex + 1;
        if (i >= snippet.Length)
        {
            return null;
        }

        if (char.IsAsciiDigit(snippet[i]))
        {
            var start = i;
            while (i < snippet.Length && char.IsAsciiDigit(snippet[i]))
            {
                i++;
            }

            return (int.Parse(snippet.AsSpan(start, i - start)), "", i - dollarIndex);
        }

        if (snippet[i] != '{')
        {
            return null;
        }

        i++;
        if (i >= snippet.Length || !char.IsAsciiDigit(snippet[i]))
        {
            return null;
        }

        var indexStart = i;
        while (i < snippet.Length && char.IsAsciiDigit(snippet[i]))
        {
            i++;
        }

        var index = int.Parse(snippet.AsSpan(indexStart, i - indexStart));
        if (i >= snippet.Length)
        {
            return null;
        }

        if (snippet[i] == ':')
        {
            var depth = 1;
            var textStart = i + 1;
            i++;
            while (i < snippet.Length && depth > 0)
            {
                if (snippet[i] == '\\')
                {
                    i += 2;
                    continue;
                }

                if (snippet[i] == '{') depth++;
                else if (snippet[i] == '}') depth--;
                i++;
            }

            if (depth != 0)
            {
                return null;
            }

            var raw = snippet[textStart..(i - 1)];
            return (index, UnescapeText(raw), i - dollarIndex);
        }

        if (snippet[i] == '|')
        {
            var optionsStart = i + 1;
            var close = snippet.IndexOf("|}", optionsStart, StringComparison.Ordinal);
            if (close < 0)
            {
                return null;
            }

            var options = snippet[optionsStart..close];
            var first = options.Split(',', 2)[0];
            return (index, first, close + 2 - dollarIndex);
        }

        if (snippet[i] == '}')
        {
            return (index, "", i + 1 - dollarIndex);
        }

        return null;
    }

    private static string UnescapeText(string raw)
    {
        if (!raw.Contains('\\', StringComparison.Ordinal))
        {
            return raw;
        }

        var sb = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '\\' && i + 1 < raw.Length)
            {
                sb.Append(raw[i + 1]);
                i++;
                continue;
            }

            sb.Append(raw[i]);
        }

        return sb.ToString();
    }
}
