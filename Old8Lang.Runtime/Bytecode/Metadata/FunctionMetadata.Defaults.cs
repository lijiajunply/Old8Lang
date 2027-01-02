using System.IO;

namespace Old8Lang.Bytecode.Metadata;

public partial class FunctionMetadata
{
    /// <summary>
    /// 非常量默认值初始化函数的索引（索引对应 Parameters，-1 表示无非常量初始化函数）。
    /// 2.4 起随字节码持久化；旧版本读取时为空，等价于全部 -1。
    /// </summary>
    public List<int> DefaultInitializerIndices { get; set; } = [];

    /// <summary>常量默认值显式为 null 的占位标记，区分「默认 null」与「没有默认值」。</summary>
    public static readonly object NullDefaultSentinel = new();

    /// <summary>指定位置的形参是否有默认值（常量默认值或初始化函数）。</summary>
    public bool HasDefaultValueAt(int parameterIndex) =>
        (parameterIndex >= 0 && parameterIndex < DefaultValues.Count && DefaultValues[parameterIndex] is not null) ||
        GetDefaultInitializerIndex(parameterIndex) >= 0;

    /// <summary>指定位置的形参的非常量默认值初始化函数索引；没有时返回 -1。</summary>
    public int GetDefaultInitializerIndex(int parameterIndex) =>
        parameterIndex >= 0 && parameterIndex < DefaultInitializerIndices.Count
            ? DefaultInitializerIndices[parameterIndex]
            : -1;

    /// <summary>是否存在任一声明默认值的形参。</summary>
    public bool HasAnyDefaultValue()
    {
        foreach (var value in DefaultValues)
        {
            if (value is not null)
                return true;
        }

        foreach (var index in DefaultInitializerIndices)
        {
            if (index >= 0)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 序列化默认参数值
    /// </summary>
    private static void WriteDefaultValue(BinaryWriter writer, object value)
    {
        switch (value)
        {
            case int intValue:
                writer.Write((byte)1); // int类型标记
                writer.Write(intValue);
                break;
            case double doubleValue:
                writer.Write((byte)2); // double类型标记
                writer.Write(doubleValue);
                break;
            case string stringValue:
                writer.Write((byte)3); // string类型标记
                writer.Write(stringValue);
                break;
            case bool boolValue:
                writer.Write((byte)4); // bool类型标记
                writer.Write(boolValue);
                break;
            case char charValue:
                writer.Write((byte)5); // char类型标记
                writer.Write(charValue);
                break;
            default:
                throw new NotSupportedException($"不支持的默认参数类型: {value.GetType().Name}");
        }
    }

    /// <summary>
    /// 反序列化默认参数值
    /// </summary>
    private static object ReadDefaultValue(BinaryReader reader)
    {
        byte typeMarker = reader.ReadByte();
        return typeMarker switch
        {
            1 => reader.ReadInt32(),
            2 => reader.ReadDouble(),
            3 => BytecodeReadScope.ReadString(reader, "默认参数值"),
            4 => reader.ReadBoolean(),
            5 => reader.ReadChar(),
            _ => throw new NotSupportedException($"不支持的默认参数类型标记: {typeMarker}")
        };
    }
}
