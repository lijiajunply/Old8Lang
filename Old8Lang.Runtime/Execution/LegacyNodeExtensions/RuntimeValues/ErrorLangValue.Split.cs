using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>ErrorLangValue 的执行辅助入口（点操作逻辑已拆至 ErrorLangValueDotAccess）。</summary>
public partial class ErrorLangValue
{
    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager) =>
        ErrorLangValueDotAccess.Execute(this, dotExpression, manager);
}
