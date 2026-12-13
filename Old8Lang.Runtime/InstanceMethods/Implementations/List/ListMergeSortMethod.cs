using Old8Lang.AST.Expression;

namespace Old8Lang.InstanceMethods.Implementations.List;

/// <summary>
/// List.MergeSort 方法 - 归并排序算法
/// </summary>
public class ListMergeSortMethod : ListSortMethodBase
{
    public override string[] Names => ["MergeSort", "mergeSort"];

    protected override void Sort(List<LangValueType> list) => MergeSort(list, 0, list.Count - 1);

    /// <summary>
    /// 归并排序算法
    /// </summary>
    private static void MergeSort(List<LangValueType> list, int left, int right)
    {
        if (left < right)
        {
            int mid = left + (right - left) / 2;
            MergeSort(list, left, mid);
            MergeSort(list, mid + 1, right);
            Merge(list, left, mid, right);
        }
    }

    /// <summary>
    /// 合并两个已排序的子数组
    /// </summary>
    private static void Merge(List<LangValueType> list, int left, int mid, int right)
    {
        int n1 = mid - left + 1;
        int n2 = right - mid;

        var leftArray = new LangValueType[n1];
        var rightArray = new LangValueType[n2];

        for (int i = 0; i < n1; i++)
        {
            leftArray[i] = list[left + i];
        }
        for (int j = 0; j < n2; j++)
        {
            rightArray[j] = list[mid + 1 + j];
        }

        int iIndex = 0, jIndex = 0;
        int k = left;

        while (iIndex < n1 && jIndex < n2)
        {
            if (Less(leftArray[iIndex], rightArray[jIndex]))
            {
                list[k] = leftArray[iIndex];
                iIndex++;
            }
            else
            {
                list[k] = rightArray[jIndex];
                jIndex++;
            }
            k++;
        }

        while (iIndex < n1)
        {
            list[k] = leftArray[iIndex];
            iIndex++;
            k++;
        }

        while (jIndex < n2)
        {
            list[k] = rightArray[jIndex];
            jIndex++;
            k++;
        }
    }
}