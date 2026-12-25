using System.Collections;
using System.Globalization;

namespace Old8Lang.GuiLib;

/// <summary>
/// 状态值的规范化、复制与比较。集合统一保存为 <c>List&lt;object?&gt;</c> 和 <c>Dictionary&lt;object, object?&gt;</c>
/// </summary>
internal static class GuiStateValue
{
    private const int MaxDepth = 32;

    public const string Requirement = "必须是字符串、布尔、有限数值，或由它们与 null 组成的列表、字典（最多嵌套 32 层）";

    /// <summary>
    /// 校验并复制一个值；顶层不允许 null，超出嵌套上限或含有其他类型时返回 <c>false</c>
    /// </summary>
    public static bool TryNormalize(object? value, out object normalized, out GuiValueKind kind)
    {
        normalized = string.Empty;
        kind = value switch
        {
            string => GuiValueKind.String,
            bool => GuiValueKind.Bool,
            IDictionary => GuiValueKind.Dictionary,
            IList => GuiValueKind.List,
            _ => GuiValueKind.Number
        };
        if (value is null || (kind == GuiValueKind.Number && !IsNumber(value)) || !TryCopy(value, 0, out var copy))
        {
            return false;
        }

        normalized = copy!;
        return true;
    }

    /// <summary>复制已规范化的值；标量不可变，直接返回</summary>
    public static object Copy(object value) => TryCopy(value, 0, out var copy) ? copy! : value;

    /// <summary>按内容比较；整数与浮点按数值比较</summary>
    public static bool AreEqual(object? first, object? second) => (first, second) switch
    {
        (List<object?> a, List<object?> b) =>
            a.Count == b.Count && !a.Where((item, index) => !AreEqual(item, b[index])).Any(),
        (Dictionary<object, object?> a, Dictionary<object, object?> b) =>
            a.Count == b.Count && a.All(entry => b.TryGetValue(entry.Key, out var other) && AreEqual(entry.Value, other)),
        _ when IsNumber(first) && IsNumber(second) && first!.GetType() != second!.GetType() =>
            Convert.ToDouble(first, CultureInfo.InvariantCulture).Equals(Convert.ToDouble(second, CultureInfo.InvariantCulture)),
        _ => Equals(first, second)
    };

    private static bool TryCopy(object? value, int depth, out object? copy)
    {
        copy = value;
        switch (value)
        {
            case null or string or bool or char:
                return true;
            case IDictionary dictionary when depth < MaxDepth:
                var entries = new Dictionary<object, object?>(dictionary.Count);
                foreach (DictionaryEntry entry in dictionary)
                {
                    if (entry.Key is IEnumerable and not string || !TryCopy(entry.Key, depth + 1, out var key) ||
                        !TryCopy(entry.Value, depth + 1, out var item))
                    {
                        return false;
                    }

                    entries[key!] = item;
                }

                copy = entries;
                return true;
            case IList list when depth < MaxDepth:
                var items = new List<object?>(list.Count);
                foreach (var element in list)
                {
                    if (!TryCopy(element, depth + 1, out var item))
                    {
                        return false;
                    }

                    items.Add(item);
                }

                copy = items;
                return true;
            default:
                return IsNumber(value);
        }
    }

    private static bool IsNumber(object? value) =>
        value is sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal &&
        double.IsFinite(Convert.ToDouble(value, CultureInfo.InvariantCulture));
}
