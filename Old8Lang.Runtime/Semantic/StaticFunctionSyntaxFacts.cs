using Old8Lang.AST;
using Old8Lang.AST.Statement;

namespace Old8Lang.Semantic;

/// <summary>
/// 只根据函数体语法判断是否包含 <c>yield</c>。遍历口径与运行期 FuncLangValue 的
/// ContainsYieldStatement 一致：检查语句子节点，不进入嵌套函数声明或表达式内部。
/// </summary>
internal static class StaticFunctionSyntaxFacts
{
    public static bool ContainsYield(OldStatement? statement)
    {
        if (statement is null) return false;
        if (statement is YieldStatement) return true;

        // TryStatement 的子块通过公开属性访问，与运行期口径保持一致。
        if (statement is TryStatement tryStatement)
        {
            if (ContainsYield(tryStatement.TryBlock)) return true;
            foreach (var clause in tryStatement.CatchClauses)
            {
                if (ContainsYield(clause.Body)) return true;
            }

            if (tryStatement.ElseBlock is not null && ContainsYield(tryStatement.ElseBlock)) return true;
            if (tryStatement.FinallyBlock is not null && ContainsYield(tryStatement.FinallyBlock)) return true;
            return false;
        }

        var count = statement.Count;
        for (var index = 0; index < count; index++)
        {
            var child = statement[index];
            if (child is not null && ContainsYield(child)) return true;
        }

        return false;
    }
}
