namespace Old8Lang.Runtime;

/// <summary>惰性序列操作的共享描述：全局函数、实例方法与编辑器提示共用同一份签名来源。</summary>
public sealed record LazySequenceOperationDescriptor(
    string Name,
    string[] ParameterNames,
    int MinParameterCount,
    int MaxParameterCount,
    bool IsTerminal,
    string ReturnShape,
    string Documentation,
    bool RequiresPredicate = false);

/// <summary>同步惰性序列操作描述表。</summary>
public static class LazySequenceCatalog
{
    public static readonly LazySequenceOperationDescriptor AsLazy = new(
        "AsLazy", [], 0, 0, false, "LazySequence<T>",
        "将列表、数组、范围或同步生成器转换为惰性序列；惰性序列上重复调用幂等");

    public static readonly LazySequenceOperationDescriptor Where = new(
        "Where", ["predicate"], 1, 1, false, "LazySequence<T>",
        "惰性筛选序列；谓词必须返回布尔值，消费到非法项时才报错", true);
    public static readonly LazySequenceOperationDescriptor Select = new(
        "Select", ["selector"], 1, 1, false, "LazySequence<U>",
        "惰性投影每个被消费的元素；保留 null 结果");
    public static readonly LazySequenceOperationDescriptor SelectMany = new(
        "SelectMany", ["selector"], 1, 1, false, "LazySequence<U>",
        "按输入与内层顺序惰性展开；短路时释放内外枚举器");
    public static readonly LazySequenceOperationDescriptor Take = new(
        "Take", ["count"], 1, 1, false, "LazySequence<T>",
        "惰性取前 count 项；count 必须是非负整数，0 不读取上游");
    public static readonly LazySequenceOperationDescriptor Skip = new(
        "Skip", ["count"], 1, 1, false, "LazySequence<T>",
        "惰性跳过前 count 项；count 必须是非负整数，超出长度得到空序列");
    public static readonly LazySequenceOperationDescriptor ToList = new(
        "ToList", [], 0, 0, true, "List<T>",
        "立即按顺序消费并物化为列表；每次调用独立物化");
    public static readonly LazySequenceOperationDescriptor Any = new(
        "Any", ["predicate"], 0, 1, true, "bool",
        "立即判断是否存在元素或满足谓词的元素；空源返回 false，首次命中短路", true);
    public static readonly LazySequenceOperationDescriptor Fold = new(
        "Fold", ["accumulator"], 1, 1, true, "T",
        "立即按输入顺序聚合；首项作初值，空序列报错");
    public static readonly LazySequenceOperationDescriptor ForEach = new(
        "ForEach", ["action"], 1, 1, true, "void",
        "立即按顺序消费并执行动作；动作失败后停止，返回 void");

    public static readonly LazySequenceOperationDescriptor[] All =
    [
        AsLazy, Where, Select, SelectMany, Take, Skip, ToList, Any, Fold, ForEach
    ];

    private static readonly Dictionary<string, LazySequenceOperationDescriptor> ByName =
        All.ToDictionary(operation => operation.Name, StringComparer.Ordinal);

    public static bool TryGet(string name, out LazySequenceOperationDescriptor descriptor) =>
        ByName.TryGetValue(name, out descriptor!);

    public static LazySequenceOperationDescriptor Get(string name)
    {
        if (ByName.TryGetValue(name, out var descriptor)) return descriptor;
        throw new ArgumentException($"未知的惰性序列操作: {name}");
    }

    /// <summary>全局函数的参数列表：第一个参数固定为 source。</summary>
    public static string[] GlobalParameterNames(string name) =>
        ["source", .. Get(name).ParameterNames];
}
