using Old8Lang.AST.Expression;

namespace Old8Lang.InstanceMethods.Implementations.List;

/// <summary>
/// List.HeapSort 方法 - 堆排序算法
/// </summary>
public class ListHeapSortMethod : ListSortMethodBase
{
    public override string[] Names => ["HeapSort", "heapSort"];

    protected override void Sort(List<LangValueType> list) => HeapSort(list);

    /// <summary>
    /// 堆排序算法
    /// </summary>
    private static void HeapSort(List<LangValueType> list)
    {
        int n = list.Count;

        // 构建最大堆
        for (int i = n / 2 - 1; i >= 0; i--)
        {
            Heapify(list, n, i);
        }

        // 一个个从堆中取出元素
        for (int i = n - 1; i > 0; i--)
        {
            // 将当前最大元素移到末尾
            (list[0], list[i]) = (list[i], list[0]);

            // 对剩余元素重新堆化
            Heapify(list, i, 0);
        }
    }

    /// <summary>
    /// 堆化操作
    /// </summary>
    private static void Heapify(List<LangValueType> list, int n, int i)
    {
        int largest = i;
        int left = 2 * i + 1;
        int right = 2 * i + 2;

        // 如果左子节点大于根节点
        if (left < n && Less(list[largest], list[left]))
        {
            largest = left;
        }

        // 如果右子节点大于当前最大值
        if (right < n && Less(list[largest], list[right]))
        {
            largest = right;
        }

        // 如果最大值不是根节点
        if (largest != i)
        {
            (list[i], list[largest]) = (list[largest], list[i]);

            // 递归堆化受影响的子树
            Heapify(list, n, largest);
        }
    }
}