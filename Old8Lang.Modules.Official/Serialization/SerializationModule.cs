using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using Old8Lang.SerializationLib;

namespace Old8Lang.Modules.Official;

/// <summary>
/// Serialization 模块的语言绑定：写入前把语言对象换成公开字段字典，其余交给序列化库
/// </summary>
public static class SerializationModule
{
    /// <summary>MessagePack 序列化为字节数组</summary>
    public static byte[] MsgPackSerialize(object? obj) => SerializationLibBinding.MsgPackSerialize(ToPlain(obj)!);

    /// <inheritdoc cref="SerializationLibBinding.MsgPackDeserialize"/>
    public static object? MsgPackDeserialize(byte[] data, object? targetType = null) =>
        SerializationLibBinding.MsgPackDeserialize(data, targetType);

    /// <summary>MessagePack 序列化到文件</summary>
    public static void MsgPackSerializeToFile(object? obj, string filePath) =>
        SerializationLibBinding.MsgPackSerializeToFile(ToPlain(obj)!, filePath);

    /// <inheritdoc cref="SerializationLibBinding.MsgPackDeserializeFromFile"/>
    public static object? MsgPackDeserializeFromFile(string filePath, object? targetType = null) =>
        SerializationLibBinding.MsgPackDeserializeFromFile(filePath, targetType);

    /// <summary>以 JSON 形式查看 MessagePack 内容</summary>
    public static string MsgPackToJson(object? obj) => SerializationLibBinding.MsgPackToJson(ToPlain(obj)!);

    /// <inheritdoc cref="SerializationLibBinding.ProtobufSerialize"/>
    public static byte[] ProtobufSerialize(object obj) => SerializationLibBinding.ProtobufSerialize(obj);

    /// <inheritdoc cref="SerializationLibBinding.ProtobufDeserialize"/>
    public static object ProtobufDeserialize(byte[] data, object targetType) =>
        SerializationLibBinding.ProtobufDeserialize(data, targetType);

    /// <inheritdoc cref="SerializationLibBinding.ProtobufSerializeToFile"/>
    public static void ProtobufSerializeToFile(object obj, string filePath) =>
        SerializationLibBinding.ProtobufSerializeToFile(obj, filePath);

    /// <inheritdoc cref="SerializationLibBinding.ProtobufDeserializeFromFile"/>
    public static object ProtobufDeserializeFromFile(string filePath, object targetType) =>
        SerializationLibBinding.ProtobufDeserializeFromFile(filePath, targetType);

    /// <inheritdoc cref="SerializationLibBinding.ProtobufToJson"/>
    public static string ProtobufToJson(object obj) => SerializationLibBinding.ProtobufToJson(obj);

    /// <inheritdoc cref="SerializationLibBinding.DeepClone"/>
    public static object? DeepClone(object obj) =>
        LanguageValueProjection.TryGetObjectFields(obj, VariateManager.CurrentNativeCallManager, out _)
            ? throw new HostArgumentException("DeepClone 不支持类实例，请改用字典或列表。", nameof(obj))
            : SerializationLibBinding.DeepClone(obj);

    private static object? ToPlain(object? value) =>
        LanguageValueProjection.ToPlain(value, VariateManager.CurrentNativeCallManager);
}
