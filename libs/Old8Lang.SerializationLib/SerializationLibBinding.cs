namespace Old8Lang.SerializationLib;

/// <summary>
/// Old8Lang 序列化库绑定类
/// 提供给 Old8Lang 语言使用的序列化功能
/// </summary>
public static class SerializationLibBinding
{
    /// <summary>
    /// MessagePack 序列化对象到字节数组
    /// </summary>
    public static byte[] MsgPackSerialize(object obj)
    {
        var serializer = new MessagePackSerializer();
        return serializer.Serialize(obj);
    }

    /// <summary>
    /// MessagePack 从字节数组反序列化。省略 targetType 时按数据自身结构还原为列表、字典和标量；
    /// 指定时必须是宿主 System.Type（仅供宿主 C# 调用）。
    /// </summary>
    public static object? MsgPackDeserialize(byte[] data, object? targetType = null)
    {
        if (targetType is null)
        {
            return MessagePackValueReader.Read(data);
        }

        var serializer = new MessagePackSerializer();
        var type = RequireTargetType(targetType, nameof(MsgPackDeserialize));
        var method = typeof(MessagePackSerializer)
            .GetMethod(nameof(ISerializer.Deserialize))!
            .MakeGenericMethod(type);
        return method.Invoke(serializer, [data]);
    }

    /// <summary>
    /// MessagePack 序列化到文件
    /// </summary>
    public static void MsgPackSerializeToFile(object obj, string filePath)
    {
        var serializer = new MessagePackSerializer();
        serializer.SerializeToFile(obj, filePath);
    }

    /// <summary>
    /// MessagePack 从文件反序列化。targetType 的规则与 <see cref="MsgPackDeserialize"/> 相同。
    /// </summary>
    public static object? MsgPackDeserializeFromFile(string filePath, object? targetType = null)
    {
        if (targetType is null)
        {
            return MessagePackValueReader.Read(File.ReadAllBytes(filePath));
        }

        var serializer = new MessagePackSerializer();
        var type = RequireTargetType(targetType, nameof(MsgPackDeserializeFromFile));
        var method = typeof(MessagePackSerializer)
            .GetMethod(nameof(ISerializer.DeserializeFromFile))!
            .MakeGenericMethod(type);
        return method.Invoke(serializer, [filePath]);
    }

    /// <summary>
    /// MessagePack 转换为 JSON 字符串
    /// </summary>
    public static string MsgPackToJson(object obj)
    {
        var serializer = new MessagePackSerializer();
        return serializer.ToJson(obj);
    }

    /// <summary>
    /// Protobuf 序列化对象到字节数组
    /// </summary>
    public static byte[] ProtobufSerialize(object obj)
    {
        var serializer = new ProtobufSerializer();
        return serializer.Serialize(obj);
    }

    /// <summary>
    /// Protobuf 从字节数组反序列化。targetType 必须是 protoc 生成的 IMessage 类型（宿主 System.Type）。
    /// </summary>
    public static object ProtobufDeserialize(byte[] data, object targetType)
    {
        var serializer = new ProtobufSerializer();
        var type = RequireTargetType(targetType, nameof(ProtobufDeserialize));
        var method = typeof(ProtobufSerializer)
            .GetMethod(nameof(ISerializer.Deserialize))!
            .MakeGenericMethod(type);
        return method.Invoke(serializer, [data])!;
    }

    /// <summary>
    /// Protobuf 序列化到文件
    /// </summary>
    public static void ProtobufSerializeToFile(object obj, string filePath)
    {
        var serializer = new ProtobufSerializer();
        serializer.SerializeToFile(obj, filePath);
    }

    /// <summary>
    /// Protobuf 从文件反序列化。targetType 必须是 protoc 生成的 IMessage 类型（宿主 System.Type）。
    /// </summary>
    public static object ProtobufDeserializeFromFile(string filePath, object targetType)
    {
        var serializer = new ProtobufSerializer();
        var type = RequireTargetType(targetType, nameof(ProtobufDeserializeFromFile));
        var method = typeof(ProtobufSerializer)
            .GetMethod(nameof(ISerializer.DeserializeFromFile))!
            .MakeGenericMethod(type);
        return method.Invoke(serializer, [filePath])!;
    }

    /// <summary>
    /// Protobuf 转换为 JSON 字符串
    /// </summary>
    public static string ProtobufToJson(object obj)
    {
        var serializer = new ProtobufSerializer();
        return serializer.ToJson(obj);
    }

    /// <summary>
    /// 深度克隆对象（使用 MessagePack）
    /// </summary>
    public static object? DeepClone(object obj)
    {
        var serializer = new MessagePackSerializer();
        var data = serializer.Serialize(obj);
        var targetType = obj.GetType();
        var method = typeof(MessagePackSerializer)
            .GetMethod(nameof(ISerializer.Deserialize))!
            .MakeGenericMethod(targetType);
        return method.Invoke(serializer, [data]);
    }

    /// <summary>
    /// 校验反序列化目标类型实参：只接受宿主 System.Type。
    /// </summary>
    /// <remarks>
    /// 语言侧没有构造 <see cref="Type"/> 的语法，<c>GetType("X")</c> 返回的 <c>TypeLangValue</c>
    /// 交给宿主时也只是类型名字符串。这里统一给出可被语言 <c>try/catch</c> 捕获的参数错误，
    /// 并说明该入口仅供宿主 C# 调用。
    /// </remarks>
    private static Type RequireTargetType(object? targetType, string methodName)
    {
        if (targetType is Type type)
            return type;

        throw new ArgumentException(
            $"{methodName} 的 targetType 必须是宿主 System.Type（C# 的 typeof(T)）；" +
            "语言侧的字符串类型名与 TypeLangValue 都不是 CLR 类型，该入口仅供宿主 C# 调用",
            nameof(targetType));
    }
}
