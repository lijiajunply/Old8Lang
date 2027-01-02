using System.Collections;
using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Core;

namespace Old8Lang.Bytecode.Metadata;

/// <summary>
/// 常量池 - 存储字节码中使用的常量
/// </summary>
public class ConstantPool : IEnumerable<object>
{
    private readonly List<object> _constants = [];
    private readonly List<VmValue> _vmConstants = [];
    private readonly Dictionary<object, int> _constantIndexMap = new();

    /// <summary>常量数量</summary>
    public int Count => _constants.Count;

    /// <summary>
    /// 添加常量到常量池，如果已存在则返回已有索引
    /// </summary>
    public int AddConstant(object value)
    {
        ArgumentNullException.ThrowIfNull(value);

        // 检查是否已存在
        if (_constantIndexMap.TryGetValue(value, out var existingIndex))
            return existingIndex;

        // 添加新常量
        int index = _constants.Count;
        _constants.Add(value);
        _vmConstants.Add(VmValue.FromObject(value));
        _constantIndexMap[value] = index;
        return index;
    }

    /// <summary>
    /// 获取指定索引的常量
    /// </summary>
    public object GetConstant(int index)
    {
        if (index < 0 || index >= _constants.Count)
            throw new ArgumentOutOfRangeException(nameof(index), $"常量池索引越界: {index}");

        return _constants[index];
    }

    /// <summary>
    /// 获取指定索引的类型化常量值（VM <c>LoadConst</c> 热路径使用，避免重复类型判断与拆箱）。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public VmValue GetConstantValue(int index)
    {
        if ((uint)index >= (uint)_vmConstants.Count)
            throw new ArgumentOutOfRangeException(nameof(index), $"常量池索引越界: {index}");

        return _vmConstants[index];
    }

    /// <summary>
    /// 尝试获取常量的索引
    /// </summary>
    public bool TryGetConstantIndex(object value, out int index)
    {
        return _constantIndexMap.TryGetValue(value, out index);
    }

    /// <summary>
    /// 写入二进制流
    /// </summary>
    public void WriteTo(BinaryWriter writer)
    {
        writer.Write(_constants.Count);

        foreach (var constant in _constants)
        {
            WriteConstantValue(writer, constant);
        }
    }

    private static void WriteConstantValue(BinaryWriter writer, object? constant)
    {
        switch (constant)
        {
            case null:
                writer.Write((byte)0);
                break;
            case int intValue:
                writer.Write((byte)1);
                writer.Write(intValue);
                break;
            case long longValue:
                writer.Write((byte)2);
                writer.Write(longValue);
                break;
            case double doubleValue:
                writer.Write((byte)3);
                writer.Write(doubleValue);
                break;
            case string stringValue:
                writer.Write((byte)4);
                writer.Write(stringValue);
                break;
            case bool boolValue:
                writer.Write((byte)5);
                writer.Write(boolValue);
                break;
            case char charValue:
                writer.Write((byte)6);
                writer.Write(charValue);
                break;
            case string[] stringArray:
                writer.Write((byte)8);
                writer.Write(stringArray.Length);
                foreach (var element in stringArray)
                {
                    writer.Write(element);
                }
                break;
            case object?[] objectArray:
                writer.Write((byte)7);
                writer.Write(objectArray.Length);
                foreach (var element in objectArray)
                {
                    WriteConstantValue(writer, element);
                }
                break;
            default:
                throw new NotSupportedException($"不支持的常量类型: {constant.GetType()}");
        }
    }

    private static object? ReadConstantValue(BinaryReader reader, int depth = 0, bool topLevel = false)
    {
        if (!topLevel) BytecodeReadScope.EnterRecursion(depth);
        byte type = reader.ReadByte();
        switch (type)
        {
            case 0:
                return null;
            case 1:
                return reader.ReadInt32();
            case 2:
                return reader.ReadInt64();
            case 3:
                return reader.ReadDouble();
            case 4:
                return BytecodeReadScope.ReadString(reader, "常量池字符串");
            case 5:
                return reader.ReadBoolean();
            case 6:
                return reader.ReadChar();
            case 7:
            {
                int length = reader.ReadInt32();
                BytecodeReadScope.CheckCount(length, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "常量数组元素");
                var array = new object?[length];
                for (int i = 0; i < length; i++)
                {
                    array[i] = ReadConstantValue(reader, depth + 1);
                }
                return array;
            }
            case 8:
            {
                int length = reader.ReadInt32();
                BytecodeReadScope.CheckCount(length, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "字符串数组元素");
                var array = new string[length];
                for (int i = 0; i < length; i++)
                {
                    array[i] = BytecodeReadScope.ReadString(reader, "常量池字符串");
                }
                return array;
            }
            default:
                throw new InvalidOperationException($"未知的常量类型: {type}");
        }
    }

    /// <summary>
    /// 从二进制流读取
    /// </summary>
    public static ConstantPool ReadFrom(BinaryReader reader)
    {
        var pool = new ConstantPool();
        int count = reader.ReadInt32();
        BytecodeReadScope.CheckCount(count, BytecodeReadScope.Options?.MaxConstantPoolEntries ?? int.MaxValue, "常量池条目");

        for (int i = 0; i < count; i++)
        {
            object constant = ReadConstantValue(reader, 0, topLevel: true)
                ?? throw new InvalidOperationException("常量池顶层元素不能为 null");

            pool._constants.Add(constant);
            pool._vmConstants.Add(VmValue.FromObject(constant));
            pool._constantIndexMap[constant] = i;
        }

        return pool;
    }

    public IEnumerator<object> GetEnumerator() => _constants.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString()
    {
        return $"ConstantPool[{Count}]";
    }
}
