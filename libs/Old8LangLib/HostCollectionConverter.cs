using System.Collections;
using System.Globalization;

namespace Old8LangLib;

/// <summary>
/// 把语言运行期传入的集合实参转换为模块方法需要的宿主集合类型。
/// 语言列表在宿主侧是 <see cref="List{T}"/>（<see cref="object"/>），语言字典是
/// <see cref="Dictionary{TKey,TValue}"/>（object → object）；它们不能直接强转为
/// <c>string[][]</c> / <c>Dictionary&lt;string, object&gt;</c>，必须在模块入口处显式转换。
/// </summary>
internal static class HostCollectionConverter
{
    /// <summary>
    /// 把语言二维列表转换为 <c>string[][]</c>。每个单元格按语言标量的显示形式转换：
    /// 字符串原样保留，布尔输出 <c>true</c>/<c>false</c>，数值使用不变文化，语言 null 输出空串。
    /// </summary>
    public static string[][] ToStringRows(object? data, string parameterName)
    {
        if (data is null)
            throw new ArgumentNullException(parameterName, "数据不能为空");

        if (data is string || data is not IEnumerable enumerable)
            throw new ArgumentException(
                $"{parameterName} 要求二维列表（每行一个列表），实际为 {Describe(data)}", parameterName);

        var rows = new List<string[]>();
        foreach (var row in enumerable)
        {
            if (row is null)
                throw new ArgumentException($"{parameterName} 的行不能为 null", parameterName);
            if (row is string || row is not IEnumerable cells)
                throw new ArgumentException(
                    $"{parameterName} 的每一行都必须是列表，实际行元素为 {Describe(row)}", parameterName);

            var values = new List<string>();
            foreach (var cell in cells)
                values.Add(ToCellText(cell, parameterName));
            rows.Add(values.ToArray());
        }

        return rows.ToArray();
    }

    /// <summary>
    /// 把语言字典列表转换为 <c>List&lt;Dictionary&lt;string, string&gt;&gt;</c>。
    /// 键必须是标量，值按 <see cref="ToCellText"/> 的口径转换为字符串。
    /// </summary>
    public static List<Dictionary<string, string>> ToStringKeyedRows(object? data, string parameterName)
    {
        if (data is null)
            throw new ArgumentNullException(parameterName, "数据不能为空");

        if (data is string || data is not IEnumerable enumerable)
            throw new ArgumentException(
                $"{parameterName} 要求字典列表（每行一个字典），实际为 {Describe(data)}", parameterName);

        var rows = new List<Dictionary<string, string>>();
        foreach (var row in enumerable)
        {
            if (row is null)
                throw new ArgumentException($"{parameterName} 的行不能为 null", parameterName);
            if (row is not IDictionary dictionary)
                throw new ArgumentException(
                    $"{parameterName} 的每一行都必须是字典，实际行元素为 {Describe(row)}", parameterName);

            var values = new Dictionary<string, string>();
            foreach (var key in dictionary.Keys)
                values[ToKeyText(key, parameterName)] = ToCellText(dictionary[key], parameterName);
            rows.Add(values);
        }

        return rows;
    }

    /// <summary>
    /// 把语言字典转换为模板变量表。键统一为字符串，嵌套字典递归转换为
    /// <c>Dictionary&lt;string, object&gt;</c>，以便模板的 <c>{{obj.prop}}</c> 属性访问与循环渲染可用。
    /// </summary>
    public static Dictionary<string, object>? ToTemplateVariables(object? variables, string parameterName)
    {
        if (variables is null)
            return null;

        if (variables is not IDictionary dictionary)
            throw new ArgumentException(
                $"{parameterName} 要求字典，实际为 {Describe(variables)}", parameterName);

        var result = new Dictionary<string, object>();
        foreach (var key in dictionary.Keys)
            result[ToKeyText(key, parameterName)] = NormalizeValue(dictionary[key], parameterName)!;

        return result;
    }

    private static object? NormalizeValue(object? value, string parameterName)
    {
        return value switch
        {
            null => null,
            string => value,
            IDictionary dictionary => ToTemplateVariables(dictionary, parameterName),
            IEnumerable enumerable => enumerable.Cast<object?>()
                .Select(item => NormalizeValue(item, parameterName)).ToList(),
            _ => value
        };
    }

    private static string ToCellText(object? value, string parameterName)
    {
        return value switch
        {
            null => string.Empty,
            string text => text,
            char character => character.ToString(),
            bool flag => flag ? "true" : "false",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            IEnumerable => throw new ArgumentException(
                $"{parameterName} 的单元格必须是标量值，实际为 {Describe(value)}", parameterName),
            _ => value.ToString() ?? string.Empty
        };
    }

    private static string ToKeyText(object? key, string parameterName)
    {
        if (key is null)
            throw new ArgumentException($"{parameterName} 的字典键不能为 null", parameterName);
        return ToCellText(key, parameterName);
    }

    private static string Describe(object value)
    {
        return value switch
        {
            string => "字符串",
            IDictionary => "字典",
            IEnumerable => "列表",
            _ => value.GetType().Name
        };
    }
}
