using Old8Lang.AST.Expression;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>
/// ForStatement 的编译期辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
internal static class ForStatementRuntimeExtensions
{
    extension(ForStatement node)
    {
        /// <summary>
        /// 检测是否为简单的计数循环（可以优化）
        /// </summary>
        internal bool IsSimpleCountingLoop()
        {
            // 简单启发式：检查是否是二元比较表达式
            return node.Condition is Operation;
        }
    }
}
