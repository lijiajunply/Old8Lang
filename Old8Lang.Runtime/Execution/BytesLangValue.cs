using System.Text;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 不可变原生字节序列：封装只读 <c>byte[]</c>，索引返回 0..255 的整数，切片与拼接返回新的 Bytes。
/// 可通过 <c>Bytes(...)</c> 或 <c>Bytes.Alloc/FromUtf8/FromHex/FromBase64/FromList</c> 构造。
/// </summary>
public partial class BytesLangValue : LangValueType, ILangList
{
    private readonly byte[] _bytes;

    public int Length => _bytes.Length;
    public int Count => _bytes.Length;
    public ReadOnlySpan<byte> Span => _bytes;

    public BytesLangValue(byte[] bytes, SourcePosition position = default) : base(position)
    {
        _bytes = bytes.Length == 0 ? [] : (byte[])bytes.Clone();
    }

    private BytesLangValue(byte[] bytes, bool takeOwnership, SourcePosition position) : base(position)
    {
        _bytes = takeOwnership ? bytes : (byte[])bytes.Clone();
    }

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) =>
        typeof(TResult).IsAssignableFrom(typeof(BytesLangValue))
            ? (TResult)(object)this
            : throw new NotSupportedException("Bytes 值只能作为运行期值参与解释执行");

    public override string TypeToString() => "Bytes";

    public override object GetValue() => _bytes.ToArray();

    public override string ToString() => "Bytes(" + ToHex() + ")";

    public override bool Equal(LangValueType? otherValueType)
    {
        if (ReferenceEquals(this, otherValueType)) return true;
        if (otherValueType is not BytesLangValue other) return false;
        return _bytes.AsSpan().SequenceEqual(other._bytes);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(_bytes.Length);
        foreach (var item in _bytes) hash.Add(item);
        return hash.ToHashCode();
    }

    public override LangValueType Plus(LangValueType other)
    {
        if (other is BytesLangValue otherBytes)
            return Concat(otherBytes, Position);

        throw new InvalidOperationError(this,
            $"不支持类型 'Bytes' 和 '{other.TypeToString()}' 的加法操作");
    }

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is LangId id)
        {
            return id.IdName switch
            {
                "Length" or "Count" => new IntLangValue(Length, id.Position),
                _ => throw new AttributeError(id, id.IdName, TypeToString())
            };
        }

        if (dotExpression is Instance instance)
        {
            var arguments = instance.Ids
                .Select(argument => argument.Accept(RuntimeVisitors.CreateInterpreter(manager)))
                .ToList();
            if (instance.NamedArgs is { Count: > 0 })
            {
                var names = GetParameterNames(instance.Id.IdName);
                if (names is null)
                {
                    throw new ArgumentError(instance.Position,
                        $"Bytes.{instance.Id.IdName} 不支持命名参数");
                }

                var ordered = new LangValueType?[names.Length];
                for (var i = 0; i < arguments.Count && i < ordered.Length; i++)
                    ordered[i] = arguments[i];
                foreach (var named in instance.NamedArgs)
                {
                    var index = Array.IndexOf(names, named.Name);
                    if (index < 0)
                        throw new ArgumentError(named.Position,
                            $"Bytes.{instance.Id.IdName} 没有名为 '{named.Name}' 的参数");
                    if (ordered[index] is not null)
                        throw new ArgumentError(named.Position,
                            $"参数 '{named.Name}' 已经通过位置参数提供");
                    ordered[index] = named.Value.Accept(RuntimeVisitors.CreateInterpreter(manager));
                }

                arguments = [.. ordered.Where(value => value is not null).Select(value => value!)];
            }

            try
            {
                return InvokeMethod(instance.Id.IdName, arguments, instance.Position);
            }
            catch (AttributeError)
            {
                return instance.FromClassToResult(this, manager);
            }
        }

        return base.Dot(dotExpression, manager);
    }

    private static string[]? GetParameterNames(string methodName) => methodName.ToLowerInvariant() switch
    {
        "concat" => ["other"],
        "slice" => ["start", "end", "step"],
        _ => null
    };

    public LangValueType InvokeMethod(string methodName, IReadOnlyList<LangValueType> arguments,
        SourcePosition position)
    {
        var key = methodName.ToLowerInvariant();
        switch (key)
        {
            case "concat":
                ExpectCount(arguments, 1, methodName, position);
                return Concat(RequireBytes(arguments[0], "Concat", position), position);
            case "slice":
            {
                if (arguments.Count is < 2 or > 3)
                    throw new ArgumentError(position,
                        $"Bytes.{methodName} 期望 2 或 3 个参数，但提供了 {arguments.Count} 个");
                var start = RequireInt(arguments[0], methodName, "start", position);
                var end = RequireInt(arguments[1], methodName, "end", position);
                var step = arguments.Count == 3
                    ? RequireInt(arguments[2], methodName, "step", position)
                    : 1;
                return Slice(start, end, step);
            }
            case "toutf8string":
            case "toutf8":
                ExpectCount(arguments, 0, methodName, position);
                return StringLangValue.Create(ToUtf8String(), position);
            case "tohex":
                ExpectCount(arguments, 0, methodName, position);
                return StringLangValue.Create(ToHex(), position);
            case "tobase64":
                ExpectCount(arguments, 0, methodName, position);
                return StringLangValue.Create(ToBase64(), position);
            case "tolist":
                ExpectCount(arguments, 0, methodName, position);
                return ToListLangValue(position);
            default:
                throw new AttributeError(position, methodName, TypeToString());
        }
    }

    public BytesLangValue Concat(BytesLangValue other, SourcePosition position = default)
    {
        if (_bytes.Length == 0)
            return new BytesLangValue(other._bytes, takeOwnership: false, position);
        if (other._bytes.Length == 0)
            return new BytesLangValue(_bytes, takeOwnership: false, position);
        var result = new byte[_bytes.Length + other._bytes.Length];
        Buffer.BlockCopy(_bytes, 0, result, 0, _bytes.Length);
        Buffer.BlockCopy(other._bytes, 0, result, _bytes.Length, other._bytes.Length);
        return new BytesLangValue(result, takeOwnership: true, position);
    }

    public int GetByte(int index)
    {
        var normalized = index < 0 ? index + _bytes.Length : index;
        if (normalized < 0 || normalized >= _bytes.Length)
            throw new IndexError(this, index, _bytes.Length);
        return _bytes[normalized];
    }

    public IntLangValue Get(IntLangValue index) =>
        new(GetByte(index.Value), index.Position);

    public string ToUtf8String() => Encoding.UTF8.GetString(_bytes); // 兼容 UTF-8 边界：无效字节按替换字符处理

    public string ToUtf8() => ToUtf8String();

    public string ToHex() => Convert.ToHexString(_bytes).ToLowerInvariant();

    public string ToBase64() => Convert.ToBase64String(_bytes);

    public ListLangValue ToListLangValue(SourcePosition position = default) =>
        new([.. GetItems()], null, position.Line > 0 ? position : Position);

    // ===== 静态工厂 =====

    public static BytesLangValue Empty(SourcePosition position = default) =>
        new([], takeOwnership: true, position);

    public static BytesLangValue Alloc(int length, SourcePosition position = default)
    {
        if (length < 0)
            throw new ArgumentError(position, $"Bytes.Alloc 的长度不能为负数，实际为 {length}");
        return new BytesLangValue(new byte[length], takeOwnership: true, position);
    }

    public static BytesLangValue FromUtf8(string text, SourcePosition position = default) =>
        new(Encoding.UTF8.GetBytes(text), takeOwnership: true, position);

    public static BytesLangValue FromList(IEnumerable<LangValueType> items, SourcePosition position = default)
    {
        var result = new List<byte>();
        var index = 0;
        foreach (var item in items)
        {
            if (item is not IntLangValue intValue)
                throw new TypeError(position, "0..255 的整数", item.TypeToString(),
                    $"Bytes 列表第 {index + 1} 个元素必须是 0..255 的整数");
            if (intValue.Value is < byte.MinValue or > byte.MaxValue)
                throw new ArgumentError(position,
                    $"Bytes 列表第 {index + 1} 个元素必须在 0..255 范围内，实际为 {intValue.Value}");
            result.Add((byte)intValue.Value);
            index++;
        }

        return new BytesLangValue([.. result], takeOwnership: true, position);
    }

    public static BytesLangValue FromHex(string hex, SourcePosition position = default)
    {
        var cleaned = string.Concat(hex.Where(static c => !char.IsWhiteSpace(c)));
        try
        {
            return new BytesLangValue(Convert.FromHexString(cleaned), takeOwnership: true, position);
        }
        catch (FormatException)
        {
            throw new ArgumentError(position, $"Bytes.FromHex 的十六进制字符串格式无效：'{hex}'");
        }
    }

    public static BytesLangValue FromBase64(string base64, SourcePosition position = default)
    {
        try
        {
            return new BytesLangValue(Convert.FromBase64String(base64), takeOwnership: true, position);
        }
        catch (FormatException)
        {
            throw new ArgumentError(position, $"Bytes.FromBase64 的 Base64 字符串格式无效");
        }
    }

    public static BytesLangValue Create(LangValueType value, SourcePosition position = default) => value switch
    {
        BytesLangValue bytes => new BytesLangValue(bytes._bytes, takeOwnership: false, position),
        IntLangValue intValue => Alloc(intValue.Value, position),
        StringLangValue text => FromUtf8(text.Value, position),
        ILangList list => FromList(list.GetItems(), position),
        _ => throw new TypeError(position, "Bytes、整数、字符串或字节列表", value.TypeToString(),
            "Bytes 构造函数的参数必须是整数长度、UTF-8 字符串、Bytes 或 0..255 的整数列表")
    };

    public static BytesLangValue CreateFromArguments(IReadOnlyList<LangValueType> args, SourcePosition position = default)
    {
        if (args.Count == 0) return Empty(position);
        if (args.Count > 1)
            throw new ArgumentError(position, $"Bytes 构造函数期望 0 或 1 个参数，但提供了 {args.Count} 个");
        return Create(args[0], position);
    }

    public static BytesLangValue InvokeStatic(string methodName, IReadOnlyList<LangValueType> args,
        SourcePosition position)
    {
        switch (methodName)
        {
            case "Alloc":
                ExpectCount(args, 1, "Bytes.Alloc", position);
                return Alloc(RequireInt(args[0], "Alloc", "length", position), position);
            case "FromUtf8":
                ExpectCount(args, 1, "Bytes.FromUtf8", position);
                return FromUtf8(RequireString(args[0], "FromUtf8", "value", position), position);
            case "FromHex":
                ExpectCount(args, 1, "Bytes.FromHex", position);
                return FromHex(RequireString(args[0], "FromHex", "hex", position), position);
            case "FromBase64":
                ExpectCount(args, 1, "Bytes.FromBase64", position);
                return FromBase64(RequireString(args[0], "FromBase64", "value", position), position);
            case "FromList":
                ExpectCount(args, 1, "Bytes.FromList", position);
                if (args[0] is not ILangList list)
                    throw new TypeError(position, "列表或数组", args[0].TypeToString(),
                        "Bytes.FromList 的参数必须是整数列表或数组");
                return FromList(list.GetItems(), position);
            default:
                throw new AttributeError(position, methodName, "Bytes", isMethod: true);
        }
    }

    internal static readonly Dictionary<string, Func<List<LangValueType>, SourcePosition, LangValueType>>
        VmReusableMethods = new(StringComparer.Ordinal)
        {
            ["Alloc"] = (args, position) => InvokeStatic("Alloc", args, position),
            ["FromUtf8"] = (args, position) => InvokeStatic("FromUtf8", args, position),
            ["FromHex"] = (args, position) => InvokeStatic("FromHex", args, position),
            ["FromBase64"] = (args, position) => InvokeStatic("FromBase64", args, position),
            ["FromList"] = (args, position) => InvokeStatic("FromList", args, position),
        };

    private static BytesLangValue RequireBytes(LangValueType value, string methodName, SourcePosition position) =>
        value as BytesLangValue ?? throw new TypeError(position, "Bytes", value.TypeToString(),
            $"Bytes.{methodName} 的参数必须是 Bytes");

    private static int RequireInt(LangValueType value, string methodName, string parameterName,
        SourcePosition position) =>
        value is IntLangValue intValue
            ? intValue.Value
            : throw new TypeError(position, "int", value.TypeToString(),
                $"Bytes.{methodName} 的参数 '{parameterName}' 必须是整数");

    private static string RequireString(LangValueType value, string methodName, string parameterName,
        SourcePosition position) =>
        value is StringLangValue stringValue
            ? stringValue.Value
            : throw new TypeError(position, "string", value.TypeToString(),
                $"Bytes.{methodName} 的参数 '{parameterName}' 必须是字符串");

    private static void ExpectCount(IReadOnlyList<LangValueType> arguments, int expected, string methodName,
        SourcePosition position)
    {
        if (arguments.Count != expected)
            throw new ArgumentError(position,
                $"{methodName} 期望 {expected} 个参数，但提供了 {arguments.Count} 个");
    }

    // ===== ILangList =====

    public IEnumerable<LangValueType> GetItems()
    {
        foreach (var item in _bytes)
            yield return new IntLangValue(item);
    }

    public int GetLength() => _bytes.Length;

    public LangValueType Slice(int start, int end, int step)
    {
        if (step == 0)
            throw new InvalidOperationError(this, "切片步长不能为0");

        var length = _bytes.Length;
        var result = new List<byte>();
        if (step > 0)
        {
            if (start < 0) start += length;
            if (end < 0) end += length;
            start = Math.Max(0, Math.Min(start, length));
            end = Math.Max(0, Math.Min(end, length));
            for (var i = start; i < end; i += step) result.Add(_bytes[i]);
        }
        else
        {
            if (start < -1) start += length;
            if (end < -1) end += length;
            if (start >= length) start = length - 1;
            if (start < -1) start = -1;
            if (end >= length) end = length - 1;
            for (var i = start; i > end; i += step) result.Add(_bytes[i]);
        }

        return new BytesLangValue([.. result], takeOwnership: true, Position);
    }

    public void SetSlice(int start, int end, IEnumerable<LangValueType> values) =>
        throw new InvalidOperationError(this, "Bytes 不支持切片赋值操作");

    public void Set(LangValueType index, LangValueType value) =>
        throw new InvalidOperationError(this, "Bytes 不支持索引赋值操作");

    public bool In(LangValueType value)
    {
        if (value is not IntLangValue intValue) return false;
        if (intValue.Value is < byte.MinValue or > byte.MaxValue) return false;
        return Array.IndexOf(_bytes, (byte)intValue.Value) >= 0;
    }
}
