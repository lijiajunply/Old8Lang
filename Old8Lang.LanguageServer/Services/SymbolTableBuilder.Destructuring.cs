using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.LanguageServer.Models;

namespace Old8Lang.LanguageServer.Services;

public partial class SymbolTableBuilder
{
    /// <summary>形参解构降级产生的隐藏位置形参在符号表中标记为合成绑定。</summary>
    private static bool IsSyntheticParameter(LangId parameter) =>
        parameter.IdName.StartsWith("__o8_param_", StringComparison.Ordinal);

    /// <summary>
    /// 声明降级后的元组/对象/数组解构赋值目标（含形参解构首行语句）到当前作用域。
    /// </summary>
    private bool TryDeclareExpressionDestructuringBindings(
        LangExpression leftExpression,
        SetStatement statement,
        SymbolScope scope)
    {
        switch (leftExpression)
        {
            case TupleLiteralExpression tuple:
                DeclareTupleDestructuringNames(tuple, statement, scope);
                return true;

            case Operation destructOp
                when destructOp.Left is LangId { IdName: "array_destruct" or "object_destruct" }:
            {
                var raw = destructOp.Right is LangId idText ? idText.IdName : string.Empty;
                var isObject = destructOp.Left is LangId { IdName: "object_destruct" };
                foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var trimmed = part.Trim();
                    if (isObject)
                    {
                        var colon = trimmed.IndexOf(':');
                        if (colon < 0)
                        {
                            DeclareDestructuredName(trimmed, leftExpression.Position, statement, scope);
                            continue;
                        }

                        var target = trimmed[(colon + 1)..].Trim();
                        // 对象解构的字段降级为 "字段:变量"；仅声明简单变量目标。
                        if (target.Length > 0 && target.All(ch => char.IsLetterOrDigit(ch) || ch == '_'))
                        {
                            DeclareDestructuredName(target, leftExpression.Position, statement, scope);
                        }
                    }
                    else
                    {
                        if (trimmed is not ("null" or "_"))
                        {
                            DeclareDestructuredName(trimmed, leftExpression.Position, statement, scope);
                        }
                    }
                }

                return true;
            }

            default:
                return false;
        }
    }

    private void DeclareTupleDestructuringNames(
        TupleLiteralExpression tuple,
        SetStatement statement,
        SymbolScope scope)
    {
        foreach (var element in tuple.Elements)
        {
            switch (element)
            {
                case LangId id when id.IdName != "_":
                    DeclareDestructuredName(id.IdName, id.Position, statement, scope);
                    break;
                case TupleLiteralExpression nested:
                    DeclareTupleDestructuringNames(nested, statement, scope);
                    break;
            }
        }
    }
}
