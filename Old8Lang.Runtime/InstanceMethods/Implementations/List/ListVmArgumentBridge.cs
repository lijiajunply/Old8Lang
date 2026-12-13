namespace Old8Lang.InstanceMethods.Implementations.List;

/// <summary>
/// List 实例方法在 VM 模式下的参数解包（实例 + 单个列表参数）
/// </summary>
internal static class ListVmArgumentBridge
{
    /// <summary>支持 List&lt;object?&gt; 和 object?[] 两种类型</summary>
    internal static (List<object?> List, List<object?> Other) UnpackPair(object? instance, object?[] arguments)
    {
        List<object?> list;
        if (instance is List<object?> listInstance)
        {
            list = listInstance;
        }
        else if (instance is object?[] arrayInstance)
        {
            list = arrayInstance.ToList();
        }
        else
        {
            throw new ArgumentException("实例必须是 List<object?> 或 object?[] 类型");
        }

        if (arguments.Length > 0)
        {
            List<object?> other;
            if (arguments[0] is List<object?> otherList)
            {
                other = otherList;
            }
            else if (arguments[0] is object?[] otherArray)
            {
                other = otherArray.ToList();
            }
            else
            {
                throw new ArgumentException("other 参数必须是列表或数组类型");
            }

            return (list, other);
        }

        throw new ArgumentException("实例必须是 List<object?> 或 object?[] 类型");
    }
}