using System.Text;

namespace Old8Lang.Playground.Core;

/// <summary>
/// 把程序输出攒成较大的块再交付，避免逐行跨线程发送。
/// </summary>
/// <remarks>
/// VM 执行时独占线程，没有机会用定时器补发，因此只能在写入时判断。
/// 开头的若干次写入立即交付，使“先打印几行再长时间计算”的程序不会看起来没有输出。
/// </remarks>
public sealed class BatchingOutputWriter(Action<string> deliver, TimeProvider? timeProvider = null) : TextWriter
{
    /// <summary>达到该字符数立即交付。</summary>
    public const int BatchCharacters = 4096;

    /// <summary>不攒批、立即交付的写入次数。</summary>
    public const int ImmediateWrites = 200;

    /// <summary>距上次交付超过该时长时，下一次写入立即交付。</summary>
    public static readonly TimeSpan MaximumDelay = TimeSpan.FromMilliseconds(50);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly StringBuilder _buffer = new();
    private long _lastDelivery = (timeProvider ?? TimeProvider.System).GetTimestamp();
    private int _writes;

    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        _buffer.Append(value);
        DeliverIfDue();
    }

    public override void Write(string? value)
    {
        _buffer.Append(value);
        DeliverIfDue();
    }

    public override void Write(char[] buffer, int index, int count)
    {
        _buffer.Append(buffer, index, count);
        DeliverIfDue();
    }

    public override void WriteLine() => Write('\n');

    public override void WriteLine(string? value)
    {
        _buffer.Append(value).Append('\n');
        DeliverIfDue();
    }

    public override void Flush()
    {
        if (_buffer.Length == 0) return;
        var text = _buffer.ToString();
        _buffer.Clear();
        _lastDelivery = _time.GetTimestamp();
        deliver(text);
    }

    private void DeliverIfDue()
    {
        if (_writes < ImmediateWrites)
        {
            _writes++;
            Flush();
        }
        else if (_buffer.Length >= BatchCharacters || _time.GetElapsedTime(_lastDelivery) >= MaximumDelay)
        {
            Flush();
        }
    }
}
