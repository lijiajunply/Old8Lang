using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;

namespace Old8Lang.Benchmarks;

/// <summary>
/// 测试辅助扩展：把旧节点执行 API（Run/GenerateIl/LoadIlValue/OutputType）适配到 Visitor。
/// 仅用于测试工程，运行时与库代码不再提供这些入口。
/// </summary>
public static class AstLegacyExtensions
{
    extension(LangExpression expression)
    {
        public LangValueType Run(VariateManager manager) =>
            expression.Accept(new InterpreterVisitor(manager));

        public void LoadIlValue(ILGenerator ilGenerator, LocalManager local) =>
            expression.Accept(new CompilerVisitor(ilGenerator, local));

        public Type? OutputType(LocalManager local) =>
            expression.Accept(new TypeInferenceVisitor(local));
    }

    extension(OldStatement statement)
    {
        public LangValueType Run(VariateManager manager) =>
            statement.Accept(new InterpreterVisitor(manager));

        public void GenerateIl(ILGenerator ilGenerator, LocalManager local) =>
            statement.Accept(new CompilerVisitor(ilGenerator, local));
    }
}
