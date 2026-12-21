using Old8Lang.SerializationLib;

namespace Old8Lang.Tests.Libraries.Serialization;

/// <summary>
/// Serialization 模块绑定契约：反序列化的类型实参只接受宿主 System.Type。
/// </summary>
public class SerializationTypeTokenContractTests
{
    [Fact]
    public void MsgPackDeserialize_StringTypeName_ThrowsHostOnlyArgumentError()
    {
        var data = SerializationLibBinding.MsgPackSerialize(new Dictionary<string, object?> { ["a"] = 1 });

        var ex = Assert.Throws<ArgumentException>(
            () => SerializationLibBinding.MsgPackDeserialize(data, "System.Collections.Generic.Dictionary"));
        Assert.Contains("仅供宿主 C# 调用", ex.Message);
    }

    [Fact]
    public void MsgPackDeserializeFromFile_StringTypeName_ThrowsHostOnlyArgumentError()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => SerializationLibBinding.MsgPackDeserializeFromFile("unused.msgpack", "System.String"));
        Assert.Contains("仅供宿主 C# 调用", ex.Message);
    }

    [Fact]
    public void ProtobufDeserialize_StringTypeName_ThrowsHostOnlyArgumentError()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => SerializationLibBinding.ProtobufDeserialize([], "User"));
        Assert.Contains("仅供宿主 C# 调用", ex.Message);
    }

    [Fact]
    public void MsgPackDeserialize_HostSystemType_StillWorks()
    {
        var source = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 };
        var data = SerializationLibBinding.MsgPackSerialize(source);

        var restored = SerializationLibBinding.MsgPackDeserialize(data, typeof(Dictionary<string, int>));

        var map = Assert.IsType<Dictionary<string, int>>(restored);
        Assert.Equal(2, map["b"]);
    }
}
