using System.Globalization;
using MessagePack;

namespace Old8Lang.SerializationLib;

/// <summary>
/// 按数据自身结构把 MessagePack 还原为普通值，供没有 CLR 类型的语言侧使用
/// </summary>
/// <remarks>
/// 数据可能来自外部：限制嵌套深度、使用抗碰撞的字典比较器，并且不按声明的长度预先分配内存。
/// </remarks>
internal static class MessagePackValueReader
{
    private static readonly MessagePackSecurity Security = MessagePackSecurity.UntrustedData;

    /// <summary>
    /// 还原单个值；数据格式错误时统一抛出 <see cref="ArgumentException"/>
    /// </summary>
    public static object? Read(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            var reader = new MessagePackReader(data);
            var value = ReadValue(ref reader);
            return reader.End
                ? value
                : throw Invalid("第一个值之后还有多余的数据");
        }
        catch (Exception ex) when (ex is MessagePackSerializationException or EndOfStreamException or OverflowException
                                       or InsufficientExecutionStackException or ArgumentOutOfRangeException)
        {
            throw Invalid(ex is EndOfStreamException || ex.InnerException is EndOfStreamException
                ? "数据不完整"
                : "格式错误或嵌套过深");
        }
    }

    private static object? ReadValue(ref MessagePackReader reader)
    {
        switch (reader.NextMessagePackType)
        {
            case MessagePackType.Nil:
                reader.ReadNil();
                return null;
            case MessagePackType.Boolean:
                return reader.ReadBoolean();
            case MessagePackType.Integer:
                return ReadInteger(ref reader);
            case MessagePackType.Float:
                return reader.ReadDouble();
            case MessagePackType.String:
                return reader.ReadString();
            case MessagePackType.Binary:
                var bytes = reader.ReadBytes();
                return bytes is null ? [] : System.Buffers.BuffersExtensions.ToArray(bytes.Value);
            case MessagePackType.Array:
                return ReadArray(ref reader);
            case MessagePackType.Map:
                return ReadMap(ref reader);
            case MessagePackType.Extension:
                return ReadTimestamp(ref reader);
            default:
                throw Invalid("包含未知类型");
        }
    }

    /// <summary>
    /// 语言整数为 32 位，超出范围的整数还原为 Double
    /// </summary>
    private static object ReadInteger(ref MessagePackReader reader)
    {
        if (reader.NextCode == MessagePackCode.UInt64)
        {
            var unsigned = reader.ReadUInt64();
            return unsigned <= int.MaxValue ? (object)(int)unsigned : (double)unsigned;
        }

        var signed = reader.ReadInt64();
        return signed is >= int.MinValue and <= int.MaxValue ? (object)(int)signed : (double)signed;
    }

    private static List<object?> ReadArray(ref MessagePackReader reader)
    {
        var count = reader.ReadArrayHeader();
        Security.DepthStep(ref reader);
        try
        {
            var result = new List<object?>();
            for (var i = 0; i < count; i++)
            {
                result.Add(ReadValue(ref reader));
            }

            return result;
        }
        finally
        {
            reader.Depth--;
        }
    }

    private static Dictionary<object, object?> ReadMap(ref MessagePackReader reader)
    {
        var count = reader.ReadMapHeader();
        Security.DepthStep(ref reader);
        try
        {
            var result = new Dictionary<object, object?>(Security.GetEqualityComparer<object>());
            for (var i = 0; i < count; i++)
            {
                var key = ReadValue(ref reader);
                if (key is null or byte[] or List<object?> or Dictionary<object, object?>)
                {
                    throw Invalid("字典的键必须是字符串、数字或布尔值");
                }

                result[key] = ReadValue(ref reader);
            }

            return result;
        }
        finally
        {
            reader.Depth--;
        }
    }

    private static string ReadTimestamp(ref MessagePackReader reader)
    {
        var typeCode = reader.CreatePeekReader().ReadExtensionFormatHeader().TypeCode;
        return typeCode == ReservedMessagePackExtensionTypeCode.DateTime
            ? reader.ReadDateTime().ToString("O", CultureInfo.InvariantCulture)
            : throw Invalid($"不支持扩展类型 {typeCode}");
    }

    private static ArgumentException Invalid(string reason) => new($"MessagePack 数据无效：{reason}。");
}
