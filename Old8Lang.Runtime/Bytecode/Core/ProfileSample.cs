using System.Diagnostics;

namespace Old8Lang.Bytecode.Core;

/// <summary>
/// 单次函数调用的性能采样，同时记录耗时与线程累计分配字节数的基线。
/// </summary>
/// <remarks>
/// 虚拟机逐条指令执行，函数入口/出口的采样都在同一个线程上完成，
/// 因此 <see cref="GC.GetAllocatedBytesForCurrentThread"/> 的差值可以归因到该次调用。
/// </remarks>
public sealed class ProfileSample
{
    /// <summary>函数调用开始时的计时器。</summary>
    public Stopwatch Stopwatch { get; } = Stopwatch.StartNew();

    /// <summary>函数调用开始前该线程的累计分配字节数。</summary>
    public long AllocatedBytesAtStart { get; } = GC.GetAllocatedBytesForCurrentThread();

    /// <summary>该次调用到目前为止的分配字节数（含被调用函数，属于包含式统计）。</summary>
    public long AllocatedBytes => Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - AllocatedBytesAtStart);
}
