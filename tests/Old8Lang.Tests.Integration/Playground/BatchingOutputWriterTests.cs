using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Playground;

public class BatchingOutputWriterTests
{
    [Fact]
    public void EarlyWrites_AreDeliveredImmediately()
    {
        List<string> chunks = [];
        using var writer = new BatchingOutputWriter(chunks.Add, new ManualTime());

        writer.WriteLine("a");
        writer.Write("b");

        Assert.Equal(["a\n", "b"], chunks);
    }

    [Fact]
    public void LaterWrites_AreBatchedBySizeAndDelay_WithoutLosingText()
    {
        List<string> chunks = [];
        var time = new ManualTime();
        using var writer = new BatchingOutputWriter(chunks.Add, time);
        for (var i = 0; i < BatchingOutputWriter.ImmediateWrites; i++) writer.Write("x");
        chunks.Clear();

        writer.Write("held");
        Assert.Empty(chunks);

        time.Advance(BatchingOutputWriter.MaximumDelay);
        writer.Write("+due");
        Assert.Equal(["held+due"], chunks);

        writer.Write(new string('y', BatchingOutputWriter.BatchCharacters));
        Assert.Equal(BatchingOutputWriter.BatchCharacters, chunks[1].Length);

        writer.Write("tail");
        writer.Flush();
        Assert.Equal("tail", chunks[2]);
    }

    private sealed class ManualTime : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }
}
