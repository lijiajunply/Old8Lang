using System.Diagnostics;
using MessagePack;
using Old8Lang.SerializationLib;

namespace Old8Lang.Tests.Libraries.Serialization;

/// <summary>
/// 不带目标类型的 MessagePack 还原：类型对照与不可信数据
/// </summary>
public class MessagePackUntypedReadTests
{
    public static TheoryData<object?, object?> Scalars => new()
    {
        { 0, 0 },
        { int.MaxValue, int.MaxValue },
        { int.MinValue, int.MinValue },
        { (long)int.MaxValue + 1, (double)int.MaxValue + 1 },
        { (long)int.MinValue - 1, (double)int.MinValue - 1 },
        { ulong.MaxValue, (double)ulong.MaxValue },
        { (ulong)7, 7 },
        { 1.5, 1.5 },
        { 3.0, 3.0 },
        { true, true },
        { "中文", "中文" },
        { "", "" },
        { null, null }
    };

    [Theory]
    [MemberData(nameof(Scalars))]
    public void Scalars_KeepLanguageTypes(object? source, object? expected)
    {
        var actual = SerializationLibBinding.MsgPackDeserialize(SerializationLibBinding.MsgPackSerialize(source!));

        Assert.Equal(expected, actual);
        Assert.Equal(expected?.GetType(), actual?.GetType());
    }

    [Fact]
    public void Containers_BinaryAndTimestamp_AreRestored()
    {
        var time = new DateTime(2026, 12, 24, 1, 2, 3, DateTimeKind.Utc);
        var data = SerializationLibBinding.MsgPackSerialize(new Dictionary<object, object?>
        {
            ["list"] = new object?[] { 1, null, new List<int> { 2 } },
            [1] = new byte[] { 1, 2 },
            [true] = time
        });

        var map = Assert.IsType<Dictionary<object, object?>>(SerializationLibBinding.MsgPackDeserialize(data));

        var list = Assert.IsType<List<object?>>(map["list"]);
        Assert.Equal([1, null], list.Take(2));
        Assert.Equal([2], Assert.IsType<List<object?>>(list[2]));
        Assert.Equal([1, 2], Assert.IsType<byte[]>(map[1]));
        Assert.Equal("2026-12-24T01:02:03.0000000Z", map[true]);
    }

    [Fact]
    public void FileOverload_ReadsSameStructure()
    {
        var path = Path.Combine(Path.GetTempPath(), $"old8-msgpack-{Guid.NewGuid():N}.bin");
        try
        {
            SerializationLibBinding.MsgPackSerializeToFile(new List<int> { 4, 5 }, path);
            Assert.Equal([4, 5], Assert.IsType<List<object?>>(SerializationLibBinding.MsgPackDeserializeFromFile(path)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    public static TheoryData<string, byte[]> InvalidData => new()
    {
        { "空数据", [] },
        { "数组缺元素", [0x92, 0x01] },
        { "字符串被截断", [0xA5, 0x61] },
        { "保留字节", [0xC1] },
        { "数组声明超大长度", [0xDD, 0x7F, 0xFF, 0xFF, 0xFF, 0x01] },
        { "字典声明超大长度", [0xDF, 0x7F, 0xFF, 0xFF, 0xFF, 0x01] },
        { "数组长度超出 Int32", [0xDD, 0xFF, 0xFF, 0xFF, 0xFF] },
        { "二进制声明超大长度", [0xC6, 0x7F, 0xFF, 0xFF, 0xFF, 0x01] },
        { "字符串声明超大长度", [0xDB, 0xFF, 0xFF, 0xFF, 0xFF, 0x01] },
        { "未知扩展类型", [0xD4, 0x05, 0x00] },
        { "空键", [0x81, 0xC0, 0x01] },
        { "列表作键", [0x81, 0x91, 0x01, 0x01] },
        { "尾部多余数据", [0x01, 0x02] },
        { "嵌套过深", [.. Enumerable.Repeat((byte)0x91, 100_000), 0x01] }
    };

    [Theory]
    [MemberData(nameof(InvalidData))]
    public void InvalidData_ThrowsArgumentErrorWithoutLibraryDetails(string name, byte[] data)
    {
        var error = Assert.Throws<ArgumentException>(() => SerializationLibBinding.MsgPackDeserialize(data));

        Assert.True(error.Message.StartsWith("MessagePack 数据无效：", StringComparison.Ordinal), $"{name}: {error.Message}");
        Assert.Null(error.InnerException);
    }

    [Fact]
    public void RandomBytes_NeverEscapeAsOtherExceptions()
    {
        var random = new Random(20261224);
        for (var i = 0; i < 20_000; i++)
        {
            var data = new byte[random.Next(0, 64)];
            random.NextBytes(data);
            var error = Record.Exception(() => SerializationLibBinding.MsgPackDeserialize(data));
            Assert.True(error is null or ArgumentException { InnerException: null },
                $"{Convert.ToHexString(data)}: {error}");
        }
    }

    [Fact]
    [Trait("Category", "PerformanceSmoke")]
    public void CollidingKeys_AreReadInReasonableTime()
    {
        // 高低 32 位相同的浮点数，默认哈希全部为 0；使用抗碰撞比较器时应近似线性。
        var writerBuffer = new System.Buffers.ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(writerBuffer);
        const int count = 50_000;
        writer.WriteMapHeader(count);
        for (var i = 0; i < count; i++)
        {
            var half = 0x40000001L + i;
            writer.Write(BitConverter.Int64BitsToDouble(half << 32 | half));
            writer.WriteNil();
        }

        writer.Flush();
        var started = Stopwatch.GetTimestamp();
        var map = Assert.IsType<Dictionary<object, object?>>(
            SerializationLibBinding.MsgPackDeserialize(writerBuffer.WrittenSpan.ToArray()));

        Assert.Equal(count, map.Count);
        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(5));
    }
}
