using Old8Lang.AST;

namespace Old8Lang.Error;

/// <summary>
/// 任务等待失败（<c>Task.WaitAll</c> 等待的任务内部抛出异常）。
/// </summary>
/// <remarks>
/// <c>Task.WaitAll</c> 在 .NET 层抛 <see cref="System.AggregateException"/>；以前直接把内层异常用
/// <c>ExceptionDispatchInfo</c> 原样抛出，宿主 <c>Exception</c> 语言层 <c>try/catch</c> 捕不到
/// （只有 <see cref="Old8Exception"/> 会被语言层捕获）。这里统一折叠成语言级运行时错误，
/// 错误码固定为 <c>RUNTIME_ERROR</c>，三种模式一致。
/// </remarks>
public class TaskFaultError : RuntimeError
{
    /// <summary>
    /// 任务错误代码（与 <see cref="RuntimeError"/> 一致）
    /// </summary>
    public new const string ErrorCode = "RUNTIME_ERROR";

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="node">AST节点</param>
    /// <param name="message">错误信息</param>
    public TaskFaultError(IOldLangTree node, string message)
        : base(
            node,
            ErrorCode,
            message,
            "请检查任务内部抛出的异常")
    {
    }

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="position">位置信息</param>
    /// <param name="message">错误信息</param>
    public TaskFaultError(SourcePosition position, string message)
        : base(
            position,
            ErrorCode,
            message,
            "请检查任务内部抛出的异常")
    {
    }

    /// <summary>
    /// 把 <see cref="System.AggregateException"/> 折叠成一条语言级错误。
    /// </summary>
    /// <param name="operation">出错的操作名，如 <c>Task.WaitAll</c></param>
    /// <param name="exception">等待任务时抛出的聚合异常</param>
    /// <param name="position">位置信息</param>
    public static TaskFaultError FromAggregate(string operation, System.AggregateException exception,
        SourcePosition position)
    {
        var messages = exception.Flatten().InnerExceptions
            .Select(inner => string.IsNullOrWhiteSpace(inner.Message)
                ? inner.GetType().Name
                : inner.Message)
            .ToList();

        var detail = messages.Count == 0
            ? "未知错误"
            : string.Join("; ", messages);

        return new TaskFaultError(position, $"{operation} 等待的任务抛出异常: {detail}");
    }
}
