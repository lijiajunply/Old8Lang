using System.Text;
using System.Text.Json;

namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// JSON 文本的源位置索引：记录每个属性键/值的字节区间与路径，支持项目配置的按层补全、
/// 脚本入口定位与表单局部文本编辑。解析失败时保留已解析部分并报告错误位置。
/// </summary>
public sealed class JsonSourceIndex
{
    public sealed record DuplicateKey(string ObjectPath, string Key, int SecondKeyStart, int SecondKeyLength);

    public sealed class Node
    {
        public required string Path { get; init; }
        public string? Key { get; init; }
        public int KeyStart { get; init; } = -1;
        public int KeyEnd { get; init; } = -1;
        public required int ValueStart { get; init; }
        public required int ValueEnd { get; set; }
        public required JsonValueKind Kind { get; init; }
        public string? StringValue { get; init; }
        public Node? Parent { get; init; }
        public List<Node> Children { get; } = [];
        public Node? LastChild => Children.Count > 0 ? Children[^1] : null;
    }

    public bool IsValid { get; private init; } = true;
    public string? ErrorMessage { get; private init; }
    public int ErrorOffset { get; private init; } = -1;
    public Node? Root { get; private init; }
    public IReadOnlyList<DuplicateKey> DuplicateKeys { get; private init; } = [];
    public bool HasDuplicateKeys => DuplicateKeys.Count > 0;

    public static JsonSourceIndex Parse(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var byteToChar = new ByteToCharMapper(bytes);
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        });

        Node? root = null;
        var stack = new Stack<Node>();
        var pendingKey = default(PendingKey?);
        var duplicates = new List<DuplicateKey>();
        string? error = null;
        var errorOffset = -1;

        try
        {
            while (reader.Read())
            {
                var start = byteToChar.ToCharOffset(checked((int)reader.TokenStartIndex));
                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName:
                    {
                        var keyEnd = byteToChar.ToCharOffset(checked((int)reader.BytesConsumed));
                        pendingKey = new PendingKey(reader.GetString() ?? "", start, keyEnd);
                        if (stack.Count > 0 && stack.Peek() is { Kind: JsonValueKind.Object } obj)
                        {
                            if (obj.Children.Any(c => string.Equals(c.Key, pendingKey.Value.Name, StringComparison.Ordinal)))
                            {
                                duplicates.Add(new DuplicateKey(obj.Path, pendingKey.Value.Name, start, keyEnd - start));
                            }
                        }

                        break;
                    }

                    case JsonTokenType.StartObject:
                    case JsonTokenType.StartArray:
                    {
                        var kind = reader.TokenType == JsonTokenType.StartObject
                            ? JsonValueKind.Object
                            : JsonValueKind.Array;
                        var parent = stack.Count > 0 ? stack.Peek() : null;
                        var path = pendingKey is { } pk
                            ? CombinePath(parent?.Path ?? "", pk.Name)
                            : parent is null ? "" : $"{parent.Path}[{parent.Children.Count}]";
                        var node = new Node
                        {
                            Path = path,
                            Key = pendingKey?.Name,
                            KeyStart = pendingKey?.Start ?? -1,
                            KeyEnd = pendingKey?.End ?? -1,
                            ValueStart = start,
                            ValueEnd = bytes.Length,
                            Kind = kind,
                            Parent = parent
                        };
                        pendingKey = null;

                        if (parent is null)
                        {
                            root ??= node;
                        }
                        else
                        {
                            parent.Children.Add(node);
                        }

                        stack.Push(node);
                        break;
                    }

                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                    {
                        if (stack.Count > 0)
                        {
                            stack.Pop().ValueEnd = start + 1;
                        }

                        break;
                    }

                    default:
                    {
                        var kind = reader.TokenType switch
                        {
                            JsonTokenType.String => JsonValueKind.String,
                            JsonTokenType.Number => JsonValueKind.Number,
                            JsonTokenType.True => JsonValueKind.True,
                            JsonTokenType.False => JsonValueKind.False,
                            JsonTokenType.Null => JsonValueKind.Null,
                            _ => JsonValueKind.Undefined
                        };
                        if (kind == JsonValueKind.Undefined)
                        {
                            break;
                        }

                        var tokenEnd = byteToChar.ToCharOffset(checked((int)reader.BytesConsumed));
                        var parent = stack.Count > 0 ? stack.Peek() : null;
                        var path = pendingKey is { } pk
                            ? CombinePath(parent?.Path ?? "", pk.Name)
                            : parent is null ? "" : $"{parent.Path}[{parent.Children.Count}]";
                        var node = new Node
                        {
                            Path = path,
                            Key = pendingKey?.Name,
                            KeyStart = pendingKey?.Start ?? -1,
                            KeyEnd = pendingKey?.End ?? -1,
                            ValueStart = start,
                            ValueEnd = tokenEnd,
                            Kind = kind,
                            StringValue = kind == JsonValueKind.String ? reader.GetString() : null,
                            Parent = parent
                        };
                        pendingKey = null;

                        if (parent is null)
                        {
                            root ??= node;
                        }
                        else
                        {
                            parent.Children.Add(node);
                        }

                        break;
                    }
                }
            }
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            errorOffset = OffsetFromLineBytePosition(text, ex.LineNumber, ex.BytePositionInLine, bytes, (int)reader.BytesConsumed);
        }

        return new JsonSourceIndex
        {
            IsValid = error is null,
            ErrorMessage = error,
            ErrorOffset = errorOffset,
            Root = root,
            DuplicateKeys = duplicates
        };
    }

    public Node? Find(string path)
    {
        if (Root is null)
        {
            return null;
        }

        if (path.Length == 0)
        {
            return Root;
        }

        var current = Root;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = current.Children.FirstOrDefault(c =>
                string.Equals(c.Key, segment, StringComparison.Ordinal));
            if (next is null)
            {
                return null;
            }

            current = next;
        }

        return current;
    }

    /// <summary>
    /// 按键名逐层查找（键名本身可包含点号），用于环境变量等自由键。
    /// </summary>
    public Node? FindBySegments(params string[] segments)
    {
        if (Root is null)
        {
            return null;
        }

        var current = Root;
        foreach (var segment in segments)
        {
            if (current.Kind == JsonValueKind.Array)
            {
                if (!int.TryParse(segment, out var index) || index < 0 || index >= current.Children.Count)
                {
                    return null;
                }

                current = current.Children[index];
                continue;
            }

            var next = current.Children.FirstOrDefault(c =>
                string.Equals(c.Key, segment, StringComparison.Ordinal));
            if (next is null)
            {
                return null;
            }

            current = next;
        }

        return current;
    }

    public bool TryGetString(string path, out string? value)
    {
        var node = Find(path);
        if (node is { Kind: JsonValueKind.String })
        {
            value = node.StringValue;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>
    /// 返回包含指定偏移的对象路径（用于按层级补全），未找到时返回根路径空串。
    /// </summary>
    public string GetEnclosingObjectPath(int offset)
    {
        var best = "";
        if (Root is null)
        {
            return best;
        }

        void Visit(Node node)
        {
            if (node.Kind != JsonValueKind.Object)
            {
                return;
            }

            if (offset >= node.ValueStart && offset <= node.ValueEnd)
            {
                best = node.Path;
                foreach (var child in node.Children)
                {
                    Visit(child);
                }
            }
        }

        Visit(Root);
        return best;
    }

    public IReadOnlyCollection<string> PropertyNamesAt(string objectPath)
    {
        var node = Find(objectPath);
        if (node is not { Kind: JsonValueKind.Object })
        {
            return [];
        }

        return node.Children
            .Where(c => c.Key is not null)
            .Select(c => c.Key!)
            .ToHashSet(StringComparer.Ordinal);
    }

    public static string CombinePath(string parentPath, string key)
        => parentPath.Length == 0 ? key : $"{parentPath}.{key}";

    public static int LineFromOffset(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        var line = 0;
        for (var i = 0; i < offset; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    public static int ColumnFromOffset(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        var lineStart = text.LastIndexOf('\n', Math.Max(0, offset - 1));
        return offset - (lineStart + 1);
    }

    public static int OffsetFromLineColumn(string text, int line, int column)
    {
        var offset = 0;
        for (var i = 0; i < line && offset < text.Length; i++)
        {
            var next = text.IndexOf('\n', offset);
            if (next < 0)
            {
                return text.Length;
            }

            offset = next + 1;
        }

        return Math.Clamp(offset + column, 0, text.Length);
    }

    /// <summary>
    /// 把 <see cref="Utf8JsonReader"/> 的字节位置换算成文档字符位置：
    /// token 边界按顺序推进，逐段累计即可，同时兼容包含中文等非 ASCII 字符的配置。
    /// </summary>
    private sealed class ByteToCharMapper(byte[] bytes)
    {
        private int _byteOffset;
        private int _charOffset;

        public int ToCharOffset(int byteOffset)
        {
            byteOffset = Math.Clamp(byteOffset, 0, bytes.Length);
            if (byteOffset < _byteOffset)
            {
                return Encoding.UTF8.GetCharCount(bytes, 0, byteOffset);
            }

            _charOffset += Encoding.UTF8.GetCharCount(bytes, _byteOffset, byteOffset - _byteOffset);
            _byteOffset = byteOffset;
            return _charOffset;
        }
    }

    private static int OffsetFromLineBytePosition(string text, long? line, long? bytePositionInLine, byte[] bytes, int fallback)
    {
        if (line is null || bytePositionInLine is null)
        {
            return Math.Clamp(fallback, 0, text.Length);
        }

        var targetLine = (int)line.Value;
        var currentLine = 0;
        var offset = 0;
        while (offset < text.Length && currentLine < targetLine)
        {
            if (text[offset] == '\n')
            {
                currentLine++;
            }

            offset++;
        }

        var lineStartByte = Encoding.UTF8.GetByteCount(text.AsSpan(0, offset));
        var targetByte = lineStartByte + (int)bytePositionInLine.Value;
        if (targetByte <= 0 || targetByte > bytes.Length)
        {
            return Math.Clamp(offset, 0, text.Length);
        }

        for (var i = offset; i <= text.Length; i++)
        {
            if (Encoding.UTF8.GetByteCount(text.AsSpan(0, i)) >= targetByte)
            {
                return i;
            }
        }

        return text.Length;
    }

    private readonly record struct PendingKey(string Name, int Start, int End);
}
