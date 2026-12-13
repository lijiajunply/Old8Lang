using Old8Lang.AST.Expression;

namespace Old8Lang.InstanceMethods.Implementations.List;

/// <summary>
/// List.SelectionSort 方法 - 选择排序算法
/// </summary>
public class ListSelectionSortMethod : ListSortMethodBase
{
    public override string[] Names => ["SelectionSort", "selectionSort"];

    protected override void Sort(List<LangValueType> list) => SelectionSort(list);

    /// <summary>
    /// 选择排序算法
    /// </summary>
    private static void SelectionSort(List<LangValueType> list)
    {
        int n = list.Count;

        for (int i = 0; i < n - 1; i++)
        {
            int minIndex = i;

            // 找到未排序部分的最小元素
            for (int j = i + 1; j < n; j++)
            {
                if (Less(list[j], list[minIndex]))
                {
                    minIndex = j;
                }
            }

            // 交换
            if (minIndex != i)
            {
                (list[i], list[minIndex]) = (list[minIndex], list[i]);
            }
        }
    }
}