namespace Old8Lang.Execution;

/// <summary>
/// 进程内单次解释执行的协作式取消标记：解释会话在运行片段时由输入线程请求取消，
/// 解释器在语句边界与循环迭代处检查并抛出 <see cref="OperationCanceledException"/>。
/// 每个进程只应有一个正在执行的片段（CLI 会话进程），普通运行/调试不会设置此标记。
/// </summary>
public static class ExecutionCancellation
{
    private static volatile bool _requested;

    public static bool IsRequested => _requested;

    public static void Request() => _requested = true;

    public static void Reset() => _requested = false;

    public static void ThrowIfRequested()
    {
        if (_requested)
        {
            throw new OperationCanceledException("执行已取消");
        }
    }
}
