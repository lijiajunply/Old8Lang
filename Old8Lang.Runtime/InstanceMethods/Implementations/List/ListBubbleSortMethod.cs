using Old8Lang.AST.Expression;

namespace Old8Lang.InstanceMethods.Implementations.List;

/// <summary>
/// List.BubbleSort 方法 - 冒泡排序算法
/// </summary>
public class ListBubbleSortMethod : ListSortMethodBase
{
    public override string[] Names => ["BubbleSort", "bubbleSort"];

    protected override void Sort(List<LangValueType> list) => BubbleSort(list);

    /// <summary>
    /// 冒泡排序算法
    /// </summary>
    private static void BubbleSort(List<LangValueType> list)
    {
        int n = list.Count;

        for (int i = 0; i < n - 1; i++)
        {
            var swapped = false;

            for (int j = 0; j < n - i - 1; j++)
            {
                if (Less(list[j + 1], list[j]))
                {
                    (list[j], list[j + 1]) = (list[j + 1], list[j]);
                    swapped = true;
                }
            }

            // 如果没有发生交换，说明已经排序完成
            if (!swapped)
            {
                break;
            }
        }
    }
}