using System.Collections;
using System.Globalization;
using Old8Lang.Execution;
using Old8Lang.AST.Expression;
using Old8Lang.Error;

namespace Old8Lang.Runtime;

/// <summary>
/// 虚拟机模式下的值显示格式化器。
/// </summary>
/// <remarks>
/// 虚拟机里的集合是原生 <c>List&lt;object?&gt;</c> / <c>object[]</c> /
/// <c>Dictionary&lt;object, object?&gt;</c>，直接 <c>ToString()</c> 会把
/// <c>System.Collections.Generic.List`1[System.Object]</c> 这类 .NET 类型名打印给使用者。
/// 解释器侧走 <see cref="LangValueType.ToDisplayString"/>，这里给出同一口径的实现，
/// 供 <c>PrintLine</c> / <c>Print</c> / <c>Error</c> / <c>ToStr()</c> 共用，
/// 保证「直接打印」与「先 ToStr 再打印」结果一致。
/// </remarks>
public static class VMValueFormatter
{
    /// <summary>
    /// 把一个运行期值格式化成语言侧的显示文本
    /// </summary>
    public static string ToDisplayString(object? value)
    {
        if (value == null)
        {
            return "null";
        }

        if (Old8Lang.Error.Enhanced.BusinessErrorRuntime.GetMessage(value) is { } businessMessage)
        {
            return businessMessage;
        }

        // 被 catch 到的语言异常与解释器侧的 ErrorLangValue.ToDisplayString 一致：
        // 只显示给使用者看的首行信息，不泄露 Old8Lang.Error.NameError: 之类的前缀与堆栈。
        if (value is Old8Lang.Error.Old8Exception old8Exception)
        {
            return old8Exception.FriendlyMessage;
        }

        // 枚举与解释器/虚拟机内部的 EnumLangValue 一致按底层整数显示；
        // CLR 的 Enum.ToString() 会给成员名（Green），那是 as string 的行为。
        if (value is System.Enum enumValue)
        {
            return Convert.ToInt64(enumValue, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
        }

        // double 与解释器 DoubleLangValue.ToString 同口径：InvariantCulture 最短往返格式。
        // 整数值不带小数点（1.0 -> 1），超大/超小值使用科学计数法（9.223372036854776E+18），
        // 不再用 "F0" 把大数摊成整数字符串（会给出 9223372036854775808 这类错位尾数，
        // 并把 1E-09 这类小数压成 0）。
        if (value is double d)
        {
            return d.ToString(CultureInfo.InvariantCulture);
        }

        if (value is long l) return l.ToString();
        if (value is int i) return i.ToString();
        if (value is bool b) return b ? "true" : "false";
        if (value is char c) return c.ToString();
        if (value is string str) return str;

        // 语言错误当值使用时只显示裸消息：不带类型名前缀，也不带错误码/时间/请求 ID 等装饰。
        if (value is Old8Exception error)
        {
            return error.FriendlyMessage;
        }

        // 集合与元组：递归格式化（元素里的字符串带引号，与解释器一致）
        if (value is Dictionary<object, object?> dict)
        {
            return "{" + string.Join(", ", dict.Select(kvp =>
                $"{FormatValueForDisplay(kvp.Key)}: {FormatValueForDisplay(kvp.Value)}")) + "}";
        }

        if (value is IDictionary anyDictionary)
        {
            var parts = new List<string>();
            foreach (DictionaryEntry entry in anyDictionary)
                parts.Add($"{FormatValueForDisplay(entry.Key)}: {FormatValueForDisplay(entry.Value)}");
            return "{" + string.Join(", ", parts) + "}";
        }

        if (value is object?[] array)
        {
            return "[" + string.Join(", ", array.Select(FormatValueForDisplay)) + "]";
        }

        if (value is List<object?> list)
        {
            return "[" + string.Join(", ", list.Select(FormatValueForDisplay)) + "]";
        }

        // Range / Range() 返回的是原生 int[] 这类强类型集合，元素不是 object，
        // 上面的 List<object?> / object?[] 分支匹配不到，会落到 ToString() 打印成
        // System.Int32[]。这里按语言格式递归格式化，与解释器一致。
        if (value is Array typedArray)
        {
            return "[" + string.Join(", ", typedArray.Cast<object?>().Select(FormatValueForDisplay)) + "]";
        }

        if (value is System.Collections.IList typedList)
        {
            return "[" + string.Join(", ", typedList.Cast<object?>().Select(FormatValueForDisplay)) + "]";
        }

        if (value is NamedTupleValue namedTuple)
        {
            return FormatNamedParts(namedTuple.Elements, namedTuple.Names);
        }

        if (IsTuple(value))
        {
            return FormatTuple((Tuple<object?, object?>)value);
        }

        // IL 模式的元组是原生 ValueTuple（以及元组切片/字典键值对产出的 ValueTuple）。
        // 不按 ITuple 展开会落到 value.ToString()：字符串元素不带引号，
        // 与解释器/VM 的 ("a", 1) 显示口径不一致。
        if (value is System.Runtime.CompilerServices.ITuple nativeTuple)
        {
            var parts = new List<string>();
            for (var index = 0; index < nativeTuple.Length; index++)
            {
                parts.Add(FormatValueForDisplay(nativeTuple[index]));
            }

            return "(" + string.Join(", ", parts) + ")";
        }

        // 对于 Task 类型（System.Threading.Tasks.Task）
        if (value is Task task)
        {
            return task.Status switch
            {
                TaskStatus.Created => "Task(Status: Created)",
                TaskStatus.WaitingForActivation => "Task(Status: WaitingForActivation)",
                TaskStatus.WaitingToRun => "Task(Status: WaitingToRun)",
                TaskStatus.Running => "Task(Status: Running)",
                TaskStatus.RanToCompletion => "Task(Status: Completed)",
                TaskStatus.Canceled => "Task(Status: Canceled)",
                TaskStatus.Faulted =>
                    $"Task(Status: Faulted, Exception: {task.Exception?.GetBaseException().Message ?? "Unknown"})",
                _ => "Task(Status: Unknown)"
            };
        }

        // 对于 Thread 类型（System.Threading.Thread）
        if (value is Thread thread)
        {
            var status = thread.IsAlive ? "Alive" : "Stopped";
            return $"Thread(Id: {thread.ManagedThreadId}, Status: {status})";
        }

        // 对于 CancellationToken 类型
        if (value is CancellationToken token)
        {
            return token.IsCancellationRequested
                ? "CancellationToken(Canceled)"
                : "CancellationToken(Active)";
        }

        // 对于 Enum 类型
        if (value.GetType().IsEnum)
        {
            return value.ToString() ?? "Enum";
        }

        // 对于 LangValueType，使用 ToDisplayString
        if (value is LangValueType langValue)
        {
            return langValue.ToDisplayString();
        }

        // 对于其他类型，使用默认的 ToString
        return value.ToString() ?? "null";
    }

    /// <summary>
    /// 格式化集合元素用于显示（递归处理嵌套集合）
    /// </summary>
    public static string FormatValueForDisplay(object? value)
    {
        if (value == null)
        {
            return "null";
        }

        // 字符串需要加引号
        if (value is string str)
        {
            return $"\"{str}\"";
        }

        // bool 使用小写
        if (value is bool b)
        {
            return b ? "true" : "false";
        }

        if (value is int i) return i.ToString();
        if (value is long l) return l.ToString();
        if (value is char c) return c.ToString();

        // 语言错误值作为集合元素时也只显示原始消息（口径同 ToDisplayString）。
        if (value is Old8Exception languageError)
        {
            return languageError.OriginalMessage;
        }

        // double 格式化：与 ToDisplayString 同一口径（InvariantCulture 最短往返格式）
        if (value is double d)
        {
            return d.ToString(CultureInfo.InvariantCulture);
        }

        // 递归处理嵌套集合（强类型数组 / 非 object 元素的 List<T> 同样要按语言格式展开）
        if (value is Dictionary<object, object?> || value is IDictionary || value is NamedTupleValue ||
            value is object?[] || value is List<object?> ||
            IsTuple(value) || value is System.Runtime.CompilerServices.ITuple ||
            value is Array || value is System.Collections.IList)
        {
            return ToDisplayString(value);
        }

        // 语言错误当值使用时只显示裸消息（与 ToStr 一致）
        if (value is Old8Exception error)
        {
            return error.FriendlyMessage;
        }

        // LangValueType 使用 ToDisplayString
        if (value is LangValueType langValue)
        {
            return langValue.ToDisplayString();
        }

        return value.ToString() ?? "null";
    }

    /// <summary>
    /// 是否是虚拟机用来表示元组的嵌套 <c>Tuple&lt;object?, object?&gt;</c>
    /// </summary>
    private static bool IsTuple(object value)
    {
        var type = value.GetType();
        return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Tuple<,>);
    }

    /// <summary>
    /// 格式化虚拟机元组。
    /// </summary>
    /// <remarks>
    /// 虚拟机把 <c>(1, 2, 3)</c> 编码成 <c>Tuple(1, Tuple(2, 3))</c>，直接按两个字段打印会得到
    /// <c>(1, (2, 3))</c>。有形状登记时按直接元素打印（嵌套元组保留一层括号，与解释器一致）；
    /// 未登记的元组才沿 <c>Item2</c> 展开成扁平形式（与旧的 <c>Count()</c> / 切片展平口径相同）。
    /// </remarks>
    private static string FormatTuple(Tuple<object?, object?> tuple)
    {
        if (VmTupleShape.TryGetElements(tuple, out var elements))
        {
            return TupleElementStore.TryGetNames(tuple, out var names)
                ? FormatNamedParts(elements, names)
                : "(" + string.Join(", ", elements.Select(FormatValueForDisplay)) + ")";
        }

        var parts = new List<string>();
        object? current = tuple;
        while (current is not null && IsTuple(current))
        {
            var item = (Tuple<object?, object?>)current;
            parts.Add(FormatValueForDisplay(item.Item1));
            current = item.Item2;
        }

        if (current is not null)
        {
            parts.Add(FormatValueForDisplay(current));
        }

        return "(" + string.Join(", ", parts) + ")";
    }

    private static string FormatNamedParts(IReadOnlyList<object?> elements, IReadOnlyList<string?> names)
    {
        var parts = new List<string>(elements.Count);
        for (var i = 0; i < elements.Count; i++)
        {
            var text = FormatValueForDisplay(elements[i]);
            var name = i < names.Count ? names[i] : null;
            parts.Add(string.IsNullOrEmpty(name) ? text : $"{name}: {text}");
        }
        return "(" + string.Join(", ", parts) + ")";
    }
}
