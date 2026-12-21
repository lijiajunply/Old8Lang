using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// IL 模式执行位置标记。
/// </summary>
/// <remarks>
/// <c>DynamicMethod</c> 没有 PDB 与 IL 偏移到源码的映射，运行时异常无法直接还原
/// <c>.old8</c> 行列号。编译器在每条语句前发射一次
/// <c>IlExecutionLocationTracker.Mark(文件, 行, 列)</c>，运行期把最近一次执行到的
/// 语句位置记录在当前执行上下文中；未捕获异常包装成 <c>Old8Exception</c> 时读取该位置，
/// 从而给出语句级（而非固定 0:0）的错误定位。
/// </remarks>
public static class IlExecutionLocationTracker
{
    // 使用 ThreadStatic 保存位置：每条语句都会执行一次 Mark，若用 AsyncLocal
    // 会为每次写入分配新的值节点，热点循环里造成与语句数成正比的堆分配。
    // 同步代码（-il 的常规路径）在线程内执行，ThreadStatic 足够；
    // 异步状态机切换线程时可能短暂读到旧位置，仅影响异常定位的精度。
    [ThreadStatic] private static SourcePosition? _currentPosition;

    /// <summary>最近一次执行到的语句位置；尚未执行任何语句时为 <c>null</c>。</summary>
    public static SourcePosition? CurrentPosition => _currentPosition;

    /// <summary>
    /// 记录当前执行到的语句位置。由编译器发射的 IL 指令调用。
    /// </summary>
    /// <param name="fileName">源文件名，可为空。</param>
    /// <param name="line">行号（从 1 开始）。</param>
    /// <param name="column">列号（从 0 开始）。</param>
    public static void Mark(string? fileName, int line, int column)
    {
        if (line <= 0)
        {
            return;
        }

        _currentPosition = new SourcePosition(
            line,
            column,
            string.IsNullOrEmpty(fileName) ? null : fileName);
    }

    /// <summary>清除当前执行上下文的语句位置。</summary>
    public static void Clear()
    {
        _currentPosition = null;
    }

    /// <summary>IL 除零异常携带抛出点调用栈的数据键。</summary>
    public const string CallStackDataKey = "Old8Lang.CallStack";

    /// <summary>
    /// 在 IL 函数调用帧仍处于活动状态时抛出 CLR 除零异常并附带调用栈快照，
    /// 保持原始异常类型（线程 Join 的旧包装路径不变），由统一映射恢复语言帧。
    /// </summary>
    public static void ThrowZeroDivision()
    {
        var exception = new DivideByZeroException();
        var callStack = Old8Exception.CurrentCallStack;
        if (callStack.Count > 0)
            exception.Data[CallStackDataKey] = callStack;
        throw exception;
    }
}
