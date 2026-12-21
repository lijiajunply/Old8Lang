using Old8Lang.SerializationLib;

namespace Old8Lang.Tests.Libraries.Serialization;

public class SerializerNullContractTests
{
    [Fact]
    public void MessagePackNil_RespectsReferenceAndValueTypes()
    {
        var serializer = new MessagePackSerializer();
        byte[] nil = [0xc0];
        Assert.Null(serializer.Deserialize<string>(nil));
        Assert.Null(serializer.Deserialize<int?>(nil));
        Assert.Throws<global::MessagePack.MessagePackSerializationException>(() => serializer.Deserialize<int>(nil));
        ISerializer contract = serializer;
        Assert.Null(contract.Deserialize<string>(nil));
        Assert.Null(nil.FromBytes<string>());
        Assert.Null(SerializationLibBinding.MsgPackDeserialize(nil, typeof(string)));
        using var stream = new MemoryStream(nil);
        Assert.Null(serializer.DeserializeFromStream<string>(stream));
    }

    [Fact]
    public void MessagePackNil_FileAndInterfaceReturnNull()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(file, [0xc0]);
            ISerializer serializer = new MessagePackSerializer();
            Assert.Null(serializer.DeserializeFromFile<string>(file));
            Assert.Null(SerializationExtensions.LoadFromFile<string>(file));
            Assert.Null(SerializationLibBinding.MsgPackDeserializeFromFile(file, typeof(string)));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
