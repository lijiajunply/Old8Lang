using Old8Lang.AST.Expression;

namespace Old8Lang.InstanceMethods.Implementations.List;

/// <summary>
/// List.QuickSort 方法 - 快速排序算法
/// </summary>
public class ListQuickSortMethod : ListSortMethodBase
{
    public override string[] Names => ["QuickSort", "quickSort"];

    protected override void Sort(List<LangValueType> list) => QuickSort(list, 0, list.Count - 1);

    /// <summary>
    /// 快速排序算法
    /// </summary>
    private static void QuickSort(List<LangValueType> list, int left, int right)
    {
        if (left < right)
        {
            int pivotIndex = Partition(list, left, right);
            QuickSort(list, left, pivotIndex - 1);
            QuickSort(list, pivotIndex + 1, right);
        }
    }

    /// <summary>
    /// 分区操作
    /// </summary>
    private static int Partition(List<LangValueType> list, int left, int right)
    {
        var pivot = list[right];
        int i = left - 1;

        for (int j = left; j < right; j++)
        {
            if (Less(list[j], pivot))
            {
                i++;
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        (list[i + 1], list[right]) = (list[right], list[i + 1]);
        return i + 1;
    }
}