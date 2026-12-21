using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Execution;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Statement;

/// <summary>
/// for-in / async for-in 的循环变量绑定：单标识符直接绑定，多标识符复用同步
/// 解构赋值规则对元组/列表/数组逐项解构，非序列多标识符来源只绑定首个标识符。
/// </summary>
internal static class LoopVariableBinding
{
    /// <param name="ids">循环绑定的标识符（首个 + 附加）</param>
    /// <param name="value">本轮迭代值</param>
    /// <param name="manager">变量管理器</param>
    /// <param name="localScope">
    /// true 时绑定到当前作用域（标准 for-in 的按轮作用域，外层同名变量不变）；
    /// false 时按普通赋值向上查找（async for-in 与生成器上下文的既有语义）。
    /// </param>
    internal static void Bind(IReadOnlyList<LangId> ids, LangValueType value, VariateManager manager, bool localScope)
    {
        Action<LangId, LangValueType> assign = localScope ? manager.SetLocal : manager.Set;

        if (ids.Count == 1)
        {
            // 标准路径的单标识符元组（如字典迭代产出）必须先求值再绑定，
            // 否则绑定到的元组 ItemValues 为空，读取时会得到空元组。
            if (localScope && value is TupleLangValue singleTuple)
                singleTuple.Accept(RuntimeVisitors.CreateInterpreter(manager));

            assign(ids[0], value);
            return;
        }

        if (value is TupleLangValue or ILangList)
        {
            if (value is TupleLangValue tupleValue)
                tupleValue.Accept(RuntimeVisitors.CreateInterpreter(manager));

            // 与 `(a, b) <- 来源` 相同：先按目标个数取齐并校验，再统一写回。
            var staged = RestDestructuringRuntime.StageTupleFixed(value, ids.Count);
            for (var i = 0; i < ids.Count; i++)
            {
                if (ids[i].IdName == "_")
                    continue;
                assign(ids[i], (LangValueType)staged[i]!);
            }

            return;
        }

        assign(ids[0], value);
    }
}