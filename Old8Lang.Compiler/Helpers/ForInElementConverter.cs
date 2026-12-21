using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Execution;

/// <summary>
/// for-in 元素适配的共享工具。
/// </summary>
/// <remarks>
/// 字符串迭代（<see cref="System.CharEnumerator"/>）产出的装箱 char 不再改写成单字符
/// string：语言层 Char 值在 IL 模式里就是原生 char（<c>IlValueBridge.Wrap</c> 还原为
/// CharLangValue），与解释器、VM 的循环元素类型一致。
/// </remarks>
public static class ForInElementConverter
{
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
