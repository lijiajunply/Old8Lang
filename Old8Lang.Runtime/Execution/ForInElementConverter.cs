using System.Collections;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Execution;

/// <summary>
/// for-in 元素适配：字符串的非泛型枚举（CharEnumerator）产生装箱 char，
/// 转成单字符 string 以对齐解释器语义；其它来源保持原值。
/// </summary>
/// <remarks>
/// 动态来源（静态类型 object）无法在编译期确定是否在迭代字符串，
/// 因此以运行期枚举器类型识别来源，只转换字符串迭代产生的 char。
/// </remarks>
public static class ForInElementConverter
{
    public static object? ConvertDynamicElement(object? element, object? enumerator)
    {
        return enumerator is CharEnumerator && element is char c ? c.ToString() : element;
    }

    /// <summary>
    /// 多标识符 for-in（<c>for a, b in pairs</c>）的逐项解构：元组元素按序号取项；
    /// 其余元素只把整体交给第一个标识符，序号超出元组项数时该变量不承接值。
    /// 与解释器「多标识符仅对元组逐项赋值」的语义保持一致。
    /// </summary>
    public static object? ExtractLoopItem(object? element, int index)
    {
        switch (element)
        {
            case ITuple tuple:
                return index >= 0 && index < tuple.Length ? tuple[index] : null;
            case TupleLangValue tupleValue:
                return index >= 0 && index < tupleValue.ItemValues.Count
                    ? tupleValue.ItemValues[index]
                    : null;
            default:
                return index == 0 ? element : null;
        }
    }
}
