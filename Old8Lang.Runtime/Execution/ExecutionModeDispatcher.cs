using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;

namespace Old8Lang.Execution;

/// <summary>
/// 语言执行后端的统一入口。
/// </summary>
/// <remarks>
/// 所有宿主级调用统一经由本类进入解释执行 Visitor。
/// 所有宿主级调用必须经由本类进入对应 Visitor，避免新的调用点继续绑定到旧 AST 执行 API。
/// </remarks>
public static class ExecutionModeDispatcher
{
    /// <summary>
    /// 使用解释执行 Visitor 执行程序根节点。
    /// </summary>
    public static void Execute(BlockStatement statement, VariateManager manager)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(manager);

        using var errorScope = LangErrorRuntime.BeginHostScope();
        _ = statement.Accept(RuntimeVisitors.CreateInterpreter(manager));
    }
}
