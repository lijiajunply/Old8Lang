using System.Text;
using System.Text.Json;

namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// 对项目配置 JSON 做最小范围的文本编辑：只替换目标属性/数组项的区间，
/// 保留其它字段、注释、缩进与换行风格；所有坐标来自 <see cref="JsonSourceIndex"/>。
/// </summary>
public sealed class ProjectJsonTextEditor
{
    private readonly JsonSourceIndex _index;

    private ProjectJsonTextEditor(string text, JsonSourceIndex index)
    {
        Text = text;
        _index = index;
    }

    public string Text { get; }

    public static bool TryCreate(string text, out ProjectJsonTextEditor editor, out string? error)
    {
        var index = JsonSourceIndex.Parse(text);
        if (!index.IsValid || index.Root is null)
        {
            editor = null!;
            error = index.ErrorMessage ?? "JSON 无效";
            return false;
        }

        editor = new ProjectJsonTextEditor(text, index);
        error = null;
        return true;
    }

    public bool TrySetString(string path, string value, out string updated, out string? error)
        => TrySetRaw(path, JsonSerializer.Serialize(value), out updated, out error);

    public bool TrySetString(string[] segments, string value, out string updated, out string? error)
        => TrySetRaw(segments, JsonSerializer.Serialize(value), out updated, out error);

    public bool TrySetRaw(string[] segments, string rawJsonValue, out string updated, out string? error)
    {
        updated = Text;
        var node = segments.Length == 0
            ? _index.Root
            : _index.FindBySegments(segments);
        if (node is null || node.KeyStart < 0)
        {
            error = $"找不到属性 {string.Join('.', segments)}";
            return false;
        }

        updated = string.Concat(
            Text.AsSpan(0, node.ValueStart),
            rawJsonValue,
            Text.AsSpan(node.ValueEnd));
        error = null;
        return true;
    }

    public bool TrySetRaw(string path, string rawJsonValue, out string updated, out string? error)
    {
        updated = Text;
        var node = _index.Find(path);
        if (node is null || node.KeyStart < 0)
        {
            error = $"找不到属性 {path}";
            return false;
        }

        updated = string.Concat(
            Text.AsSpan(0, node.ValueStart),
            rawJsonValue,
            Text.AsSpan(node.ValueEnd));
        error = null;
        return true;
    }

    public bool TryAddProperty(string objectPath, string key, string rawJsonValue, out string updated, out string? error)
        => TryAddProperty(objectPath.Length == 0 ? [] : objectPath.Split('.'), key, rawJsonValue, out updated, out error);

    public bool TryAddProperty(string[] objectSegments, string key, string rawJsonValue, out string updated, out string? error)
    {
        updated = Text;
        var target = objectSegments.Length == 0
            ? _index.Root
            : _index.FindBySegments(objectSegments);
        if (target is not { Kind: JsonValueKind.Object })
        {
            error = "目标不是 JSON 对象";
            return false;
        }

        if (target.Children.Any(c => string.Equals(c.Key, key, StringComparison.Ordinal)))
        {
            error = $"属性 {key} 已存在";
            return false;
        }

        var newLine = DetectNewLine();
        var indentUnit = DetectIndentUnit();
        var propertyIndent = target.Children.Count > 0
            ? LineIndent(Text, target.Children[^1].KeyStart)
            : LineIndent(Text, target.ValueStart) + indentUnit;
        var closingIndent = LineIndent(Text, target.ValueStart);
        var property = $"\"{EscapeKey(key)}\": {rawJsonValue}";

        if (target.Children.Count == 0)
        {
            var inner = Text.AsSpan(target.ValueStart + 1, target.ValueEnd - target.ValueStart - 2);
            if (inner.Trim().Length == 0)
            {
                var rebuilt = $"{{{newLine}{propertyIndent}{property}{newLine}{closingIndent}}}";
                updated = string.Concat(
                    Text.AsSpan(0, target.ValueStart),
                    rebuilt,
                    Text.AsSpan(target.ValueEnd));
            }
            else
            {
                updated = Text.Insert(target.ValueEnd - 1, $",{newLine}{propertyIndent}{property}");
            }

            error = null;
            return true;
        }

        var last = target.Children[^1];
        var between = Text.AsSpan(last.ValueEnd, target.ValueEnd - last.ValueEnd);
        var hasComma = between.Contains(',');
        var addition = hasComma
            ? $"{newLine}{propertyIndent}{property}"
            : $",{newLine}{propertyIndent}{property}";
        updated = Text.Insert(last.ValueEnd, addition);
        error = null;
        return true;
    }

    public bool TryAddArrayItem(string arrayPath, string rawJsonValue, out string updated, out string? error)
    {
        updated = Text;
        var target = _index.Find(arrayPath);
        if (target is not { Kind: JsonValueKind.Array })
        {
            error = "目标不是 JSON 数组";
            return false;
        }

        var newLine = DetectNewLine();
        var indentUnit = DetectIndentUnit();
        var itemIndent = target.Children.Count > 0
            ? LineIndent(Text, target.Children[^1].ValueStart)
            : LineIndent(Text, target.ValueStart) + indentUnit;
        var closingIndent = LineIndent(Text, target.ValueStart);

        if (target.Children.Count == 0)
        {
            var inner = Text.AsSpan(target.ValueStart + 1, target.ValueEnd - target.ValueStart - 2);
            if (inner.Trim().Length == 0)
            {
                var rebuilt = $"[{newLine}{itemIndent}{rawJsonValue}{newLine}{closingIndent}]";
                updated = string.Concat(
                    Text.AsSpan(0, target.ValueStart),
                    rebuilt,
                    Text.AsSpan(target.ValueEnd));
            }
            else
            {
                updated = Text.Insert(target.ValueEnd - 1, rawJsonValue);
            }

            error = null;
            return true;
        }

        var last = target.Children[^1];
        var between = Text.AsSpan(last.ValueEnd, target.ValueEnd - last.ValueEnd);
        var hasComma = between.Contains(',');
        var addition = hasComma
            ? $"{newLine}{itemIndent}{rawJsonValue}"
            : $",{newLine}{itemIndent}{rawJsonValue}";
        updated = Text.Insert(last.ValueEnd, addition);
        error = null;
        return true;
    }

    public bool TryRemoveProperty(string objectPath, string key, out string updated, out string? error)
        => TryRemoveProperty(objectPath.Length == 0 ? [] : objectPath.Split('.'), key, out updated, out error);

    public bool TryRemoveProperty(string[] objectSegments, string key, out string updated, out string? error)
    {
        updated = Text;
        var parent = objectSegments.Length == 0
            ? _index.Root
            : _index.FindBySegments(objectSegments);
        var node = parent?.Children.FirstOrDefault(c =>
            string.Equals(c.Key, key, StringComparison.Ordinal));
        if (parent is not { Kind: JsonValueKind.Object } || node is null)
        {
            error = $"找不到属性 {key}";
            return false;
        }

        return TryRemoveNode(parent, node, out updated, out error);
    }

    public bool TryRemoveArrayItem(string arrayPath, int index, out string updated, out string? error)
    {
        updated = Text;
        var parent = _index.Find(arrayPath);
        if (parent is not { Kind: JsonValueKind.Array } || index < 0 || index >= parent.Children.Count)
        {
            error = "找不到数组项";
            return false;
        }

        return TryRemoveNode(parent, parent.Children[index], out updated, out error);
    }

    private bool TryRemoveNode(JsonSourceIndex.Node parent, JsonSourceIndex.Node node, out string updated, out string? error)
    {
        _ = parent;
        updated = Text;
        error = null;

        var start = node.KeyStart >= 0 ? node.KeyStart : node.ValueStart;
        var end = node.ValueEnd;

        var lineStart = LineStart(Text, start);
        var ownLine = Text.AsSpan(lineStart, start - lineStart).Trim().Length == 0;
        var lineEnd = Text.IndexOf('\n', end);
        var fullLineEnd = lineEnd < 0 ? Text.Length : lineEnd + 1;
        if (ownLine)
        {
            var tail = Text.AsSpan(end, (lineEnd < 0 ? Text.Length : lineEnd) - end).Trim();
            if (tail.Length == 0 || tail.SequenceEqual(","))
            {
                var removed = Text.Remove(lineStart, fullLineEnd - lineStart);
                // 被删项自带行尾逗号时，前一项必须保留逗号才能连接后续项；
                // 只有删除的是末尾项（无逗号）才移除前一项的逗号。
                if (tail.Length == 0)
                {
                    var previous = PreviousNonWhitespace(removed, lineStart);
                    if (previous >= 0)
                    {
                        removed = removed.Remove(previous, 1);
                    }
                }

                updated = removed;
                return true;
            }
        }

        var after = end;
        while (after < Text.Length && char.IsWhiteSpace(Text[after]))
        {
            after++;
        }

        if (after < Text.Length && Text[after] == ',')
        {
            after++;
            while (after < Text.Length && char.IsWhiteSpace(Text[after]))
            {
                after++;
            }

            updated = Text.Remove(start, after - start);
            return true;
        }

        var before = start - 1;
        while (before >= 0 && char.IsWhiteSpace(Text[before]))
        {
            before--;
        }

        if (before >= 0 && Text[before] == ',')
        {
            var removeStart = before;
            while (removeStart > 0 && char.IsWhiteSpace(Text[removeStart - 1]))
            {
                removeStart--;
            }

            updated = Text.Remove(removeStart, end - removeStart);
            return true;
        }

        updated = Text.Remove(start, end - start);
        return true;
    }

    private string DetectNewLine()
        => Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    private string DetectIndentUnit()
    {
        var best = int.MaxValue;
        var lineStart = 0;
        while (lineStart < Text.Length)
        {
            var lineEnd = Text.IndexOf('\n', lineStart);
            var length = lineEnd < 0 ? Text.Length - lineStart : lineEnd - lineStart;
            var span = Text.AsSpan(lineStart, length);
            if (span.Length > 1 && span[0] == '\t' && span[1] != '\t')
            {
                return "\t";
            }

            var indent = 0;
            while (indent < span.Length && span[indent] == ' ')
            {
                indent++;
            }

            if (indent > 0 && indent < span.Length && indent < best)
            {
                best = indent;
            }

            if (lineEnd < 0)
            {
                break;
            }

            lineStart = lineEnd + 1;
        }

        return best == int.MaxValue ? "  " : new string(' ', best);
    }

    private static string LineIndent(string text, int offset)
    {
        if (offset < 0)
        {
            return "";
        }

        var lineStart = LineStart(text, offset);
        var i = lineStart;
        while (i < text.Length && (text[i] == ' ' || text[i] == '\t'))
        {
            i++;
        }

        return text[lineStart..i];
    }

    private static int LineStart(string text, int offset)
    {
        var newline = text.LastIndexOf('\n', Math.Max(0, offset - 1));
        return newline < 0 ? 0 : newline + 1;
    }

    private static int PreviousNonWhitespace(string text, int offset)
    {
        for (var i = Math.Min(offset, text.Length) - 1; i >= 0; i--)
        {
            if (!char.IsWhiteSpace(text[i]))
            {
                return text[i] == ',' ? i : -1;
            }
        }

        return -1;
    }

    private static string EscapeKey(string key)
    {
        var sb = new StringBuilder(key.Length + 2);
        foreach (var c in key)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < ' ')
                    {
                        sb.Append($"\\u{(int)c:x4}");
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        return sb.ToString();
    }
}
