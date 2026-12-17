namespace Old8Lang.Runtime;

/// <summary>异步序列操作的共享描述：全局函数、实例方法与编辑器提示共用同一份签名来源。</summary>
public sealed record AsyncSequenceOperationDescriptor(
    string Name,
    string[] ParameterNames,
    int MinParameterCount,
    int MaxParameterCount,
    bool IsTerminal,
    string ReturnShape,
    string Documentation);

/// <summary>异步序列操作描述表。</summary>
public static class AsyncSequenceCatalog
{
    public static readonly AsyncSequenceOperationDescriptor AsAsync = new(
        "AsAsync", [], 0, 0, false, "AsyncSequence<T>",
        "将同步或异步来源转换为异步序列；建链不调度、不消费，异步序列上重复调用幂等");

    public static readonly AsyncSequenceOperationDescriptor ParallelMap = new(
        "ParallelMap", ["callback", "concurrency", "capacity", "ordered"], 4, 4, false,
        "AsyncSequence<U>",
        "并发异步投影；活动回调不超过 concurrency，已接收未交付元素不超过 capacity，ordered 控制交付顺序");

    public static readonly AsyncSequenceOperationDescriptor Buffer = new(
        "Buffer", ["capacity"], 1, 1, false, "AsyncSequence<T>",
        "建立有界缓冲阶段；容量满时停止读取上游");

    public static readonly AsyncSequenceOperationDescriptor WithCancellation = new(
        "WithCancellation", ["token"], 1, 1, false, "AsyncSequence<T>",
        "把外部取消令牌链接到整条异步序列，不接管外部令牌源的生命周期");

    public static readonly AsyncSequenceOperationDescriptor ToListAsync = new(
        "ToListAsync", [], 0, 0, true, "Task<List<T>>",
        "立即异步消费并返回列表任务，需要显式 await");

    public static readonly AsyncSequenceOperationDescriptor ForEachAsync = new(
        "ForEachAsync", ["action"], 1, 1, true, "Task<void>",
        "按顺序逐个等待异步动作，返回任务；空来源不执行回调");

    public static readonly AsyncSequenceOperationDescriptor[] All =
    [
        AsAsync, ParallelMap, Buffer, WithCancellation, ToListAsync, ForEachAsync
    ];

    private static readonly Dictionary<string, AsyncSequenceOperationDescriptor> ByName =
        All.ToDictionary(operation => operation.Name, StringComparer.Ordinal);

    public static bool TryGet(string name, out AsyncSequenceOperationDescriptor descriptor) =>
        ByName.TryGetValue(name, out descriptor!);

    public static AsyncSequenceOperationDescriptor Get(string name)
    {
        if (ByName.TryGetValue(name, out var descriptor)) return descriptor;
        throw new ArgumentException($"未知的异步序列操作: {name}");
    }

    /// <summary>全局函数的参数列表：第一个参数固定为 source。</summary>
    public static string[] GlobalParameterNames(string name) =>
        ["source", .. Get(name).ParameterNames];
}
