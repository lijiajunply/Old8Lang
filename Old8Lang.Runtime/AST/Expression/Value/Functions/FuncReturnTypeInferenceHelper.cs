using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.AST.Expression.Value;

/// <summary>FuncLangValue 的常量表达式判定辅助。</summary>
internal static class FuncReturnTypeInferenceHelper
{
    internal static bool IsConstantExpression(LangExpression? expr)
    {
        if (expr is null) return false;

        return expr switch
        {
            IntLangValue => true,
            DoubleLangValue => true,
            StringLangValue => true,
            BoolLangValue => true,
            CharLangValue => true,
            NullLangValue => true,
            Operation op => IsConstantExpression(op.Left) && IsConstantExpression(op.Right),
            _ => false
        };
    }
}
