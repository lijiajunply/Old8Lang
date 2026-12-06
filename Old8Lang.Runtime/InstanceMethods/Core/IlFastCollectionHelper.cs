using System.Collections;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// IL 后端轻量化静态集合 Helper：直接操作原生 <see cref="List{T}"/> / <see cref="Dictionary{TKey,TValue}"/> / 数组，
/// 避免走 <see cref="IlNativeCollectionBridge"/> 经由 <see cref="IlValueBridge.Wrap"/> 包装成解释器值再回写的开销。
/// </summary>
public static class IlFastCollectionHelper
{
    public static int ListCount(List<object?> list) => list.Count;

    public static bool ListIsEmpty(List<object?> list) => list.Count == 0;

    public static bool ListContains(List<object?> list, object? item)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (Equals(list[i], item))
            {
                return true;
            }
        }
        return false;
    }

    public static int ListIndexOf(List<object?> list, object? item)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (Equals(list[i], item))
            {
                return i;
            }
        }
        return -1;
    }

    // 写操作与解释器/VM/NativeCollectionWriteHelper 持同一把锁（集合实例本身），
    // 否则并发 Add/Clear 时 List<T> 的 _size 读改写会丢写。
    public static void ListAdd(List<object?> list, object? item)
    {
        lock (list)
        {
            list.Add(item);
        }
    }

    public static object? ListAddAndReturn(List<object?> list, object? item)
    {
        lock (list)
        {
            list.Add(item);
        }

        return item;
    }

    public static object? ListPop(List<object?> list)
    {
        lock (list)
        {
            if (list.Count == 0)
            {
                throw new InvalidOperationException("无法从空列表弹出元素");
            }

            int last = list.Count - 1;
            var item = list[last];
            list.RemoveAt(last);
            return item;
        }
    }

    public static bool ListRemove(List<object?> list, object? item)
    {
        int idx = ListIndexOf(list, item);
        if (idx < 0) return false;
        list.RemoveAt(idx);
        return true;
    }

    public static void ListClear(List<object?> list)
    {
        lock (list)
        {
            list.Clear();
        }
    }

    public static List<object?> ListReverse(List<object?> list)
    {
        var copy = new List<object?>(list.Count);
        for (int i = list.Count - 1; i >= 0; i--)
        {
            copy.Add(list[i]);
        }
        return copy;
    }

    public static string ListJoin(List<object?> list, string separator)
    {
        if (list.Count == 0) return string.Empty;
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < list.Count; i++)
        {
            if (i > 0) sb.Append(separator);
            sb.Append(FormatElement(list[i]));
        }
        return sb.ToString();
    }

    public static object? ListFirst(List<object?> list) => list.Count > 0 ? list[0] : null;

    public static object? ListLast(List<object?> list) => list.Count > 0 ? list[^1] : null;

    public static int DictCount(Dictionary<object, object> dict) => dict.Count;

    public static bool DictIsEmpty(Dictionary<object, object> dict) => dict.Count == 0;

    public static bool DictContainsKey(Dictionary<object, object> dict, object key) => dict.ContainsKey(key);

    public static bool DictRemove(Dictionary<object, object> dict, object key) => dict.Remove(key);

    public static void DictClear(Dictionary<object, object> dict) => dict.Clear();

    public static List<object?> DictKeys(Dictionary<object, object> dict)
    {
        var keys = new List<object?>(dict.Count);
        foreach (var k in dict.Keys)
        {
            keys.Add(k);
        }
        return keys;
    }

    public static List<object?> DictValues(Dictionary<object, object> dict)
    {
        var values = new List<object?>(dict.Count);
        foreach (var v in dict.Values)
        {
            values.Add(v);
        }
        return values;
    }

    private static string FormatElement(object? item) => item switch
    {
        null => "null",
        bool b => b ? "true" : "false",
        _ => item.ToString() ?? ""
    };
}
