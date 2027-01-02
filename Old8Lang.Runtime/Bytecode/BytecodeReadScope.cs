using System.Text;

namespace Old8Lang.Bytecode;

/// <summary>
/// 反序列化期间的当前限额作用域与累计计数；未启用严格选项时不限制。
/// </summary>
internal static class BytecodeReadScope
{
    private sealed class State(BytecodeReadOptions? options)
    {
        public BytecodeReadOptions? Options { get; } = options;
        public int Functions;
        public int Instructions;
    }

    [ThreadStatic]
    private static State? _current;

    public static BytecodeReadOptions? Options => _current?.Options;

    public static IDisposable Push(BytecodeReadOptions? options)
    {
        var previous = _current;
        _current = new State(options);
        return new Scope(previous);
    }

    public static void CheckCount(int count, int max, string what)
    {
        if (count < 0)
        {
            throw new InvalidDataException($"无效的{what}数量: {count}");
        }

        if (_current?.Options is null)
        {
            return;
        }

        if (count > max)
        {
            throw new InvalidDataException($"无效的{what}数量: {count}（上限 {max}）");
        }
    }

    public static void CheckString(string? value, string what)
    {
        var options = _current?.Options;
        if (options is null || value is null)
        {
            return;
        }

        if (Encoding.UTF8.GetByteCount(value) > options.MaxStringBytes)
        {
            throw new InvalidDataException($"{what}超过单字符串上限 {options.MaxStringBytes} 字节");
        }
    }

    public static string ReadString(BinaryReader reader, string what)
    {
        uint byteLength = 0;
        var shift = 0;
        for (var i = 0; i < 5; i++)
        {
            var current = reader.ReadByte();
            if (i == 4 && (current & 0x7F) > 0x07)
            {
                throw new InvalidDataException($"无效的{what}长度前缀");
            }

            byteLength |= (uint)(current & 0x7F) << shift;
            if ((current & 0x80) == 0)
            {
                break;
            }

            shift += 7;
            if (i == 4)
            {
                throw new InvalidDataException($"无效的{what}长度前缀");
            }
        }

        if (byteLength > int.MaxValue)
        {
            throw new InvalidDataException($"无效的{what}长度: {byteLength}");
        }

        var length = (int)byteLength;
        var options = _current?.Options;
        if (options is not null && length > options.MaxStringBytes)
        {
            throw new InvalidDataException($"{what}超过单字符串上限 {options.MaxStringBytes} 字节");
        }

        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
        {
            throw new EndOfStreamException($"读取{what}时数据不完整");
        }

        return Encoding.UTF8.GetString(bytes);
    }

    public static void EnterRecursion(int depth)
    {
        var options = _current?.Options;
        if (options is not null && depth > options.MaxRecursionDepth)
        {
            throw new InvalidDataException($"反序列化嵌套超过上限 {options.MaxRecursionDepth}");
        }
    }

    public static void RegisterFunction(int instructionCount)
    {
        if (instructionCount < 0)
        {
            throw new InvalidDataException($"无效的单函数指令数量: {instructionCount}");
        }

        var state = _current;
        if (state?.Options is not { } options)
        {
            return;
        }

        if (++state.Functions > options.MaxFunctions)
        {
            throw new InvalidDataException($"函数数量超过上限 {options.MaxFunctions}");
        }

        if (instructionCount > options.MaxInstructionsPerFunction)
        {
            throw new InvalidDataException($"单函数指令数量 {instructionCount} 超过上限 {options.MaxInstructionsPerFunction}");
        }

        state.Instructions += instructionCount;
        if (state.Instructions > options.MaxTotalInstructions)
        {
            throw new InvalidDataException($"总指令数量超过上限 {options.MaxTotalInstructions}");
        }
    }

    private sealed class Scope(State? previous) : IDisposable
    {
        public void Dispose() => _current = previous;
    }
}
