using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Interpreter;

namespace Old8Lang.Benchmarks;

/// <summary>测试辅助扩展：把旧节点执行 API（Run）适配到 Visitor。</summary>
public static class AstLegacyExtensions
{
    extension(LangExpression expression)
    {
        public LangValueType Run(VariateManager manager) =>
            expression.Accept(new InterpreterVisitor(manager));
    }

    extension(OldStatement statement)
    {
        public LangValueType Run(VariateManager manager) =>
            statement.Accept(new InterpreterVisitor(manager));
    }
}
