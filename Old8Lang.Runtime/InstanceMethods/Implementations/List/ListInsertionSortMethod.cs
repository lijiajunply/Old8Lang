using Old8Lang.AST.Expression;

namespace Old8Lang.InstanceMethods.Implementations.List;

/// <summary>
/// List.InsertionSort 方法 - 插入排序算法
/// </summary>
public class ListInsertionSortMethod : ListSortMethodBase
{
    public override string[] Names => ["InsertionSort", "insertionSort"];

    protected override void Sort(List<LangValueType> list) => InsertionSort(list);

    /// <summary>
    /// 插入排序算法
    /// </summary>
    private static void InsertionSort(List<LangValueType> list)
    {
        int n = list.Count;

        for (int i = 1; i < n; i++)
        {
            var key = list[i];
            int j = i - 1;

            // 将大于 key 的元素向后移动
            while (j >= 0 && Less(key, list[j]))
            {
                list[j + 1] = list[j];
                j--;
            }

            list[j + 1] = key;
        }
    }
}