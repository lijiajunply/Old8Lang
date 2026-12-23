using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Statement;

/// <summary>for-in / async for-in 循环模式筛选与守卫：非布尔结果报 TYPE_ERROR。</summary>
internal static class LoopIterationFilter
{
    internal static bool ShouldRun(OldStatement node, LangExpression? filter, VariateManager manager)
    {
        if (filter is null) return true;
        var result = filter.Accept(RuntimeVisitors.CreateInterpreter(manager));
        if (result is not BoolLangValue boolValue)
        {
            throw new TypeError(node, "期望布尔类型", $"实际得到了 {result.GetType().Name}");
        }

        return boolValue.Value;
    }
}
