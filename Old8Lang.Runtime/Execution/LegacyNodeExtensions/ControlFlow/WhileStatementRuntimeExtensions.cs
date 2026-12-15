using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Statement;

/// <summary>
/// WhileStatement 的解释执行辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
internal static class WhileStatementRuntimeExtensions
{
    /// <summary>
    /// 使用新架构运行（基于路径的状态恢复）
    /// </summary>
    /// <param name="node">while 语句</param>
    /// <param name="manager">变量管理器</param>
    internal static void RunWithGeneratorContext(this WhileStatement node, VariateManager manager)
    {
        manager.ControlFlowManager.PushState();
        var context = manager.GeneratorContext!;

        // 获取当前循环路径
        var loopPath = context.GetCurrentPath() + "/while";

        // 从循环状态中恢复起始迭代次数（仅用于跟踪）
        int iterationCount = 0;
        if (context.LoopStates.TryGetValue(loopPath, out var savedIteration))
        {
            iterationCount = savedIteration;
        }

        // 将循环路径压栈
        context.PathStack.Push("/while");

        try
        {
            // 标准 while 循环
            while (true)
            {
                // 重置控制流状态
                manager.ControlFlowManager.ResetCurrentState();

                // 获取条件表达式的值
                bool conditionResult = EvaluateCondition(node, manager);

                // 如果条件为 false，退出循环
                if (!conditionResult)
                {
                    break;
                }

                // 执行循环体
                node.Block.Accept(RuntimeVisitors.CreateInterpreter(manager));

                // 检查是否遇到 yield
                if (context.HasYielded)
                {
                    // 保存当前迭代次数
                    context.LoopStates[loopPath] = iterationCount;
                    return;
                }

                // 处理 return 或生成器完成
                if (manager.IsReturn || context.IsCompleted)
                {
                    return;
                }

                // 处理 break
                if (manager.ControlFlowManager.BreakFlag)
                {
                    manager.ControlFlowManager.BreakFlag = false;
                    break;
                }

                // 处理 continue
                if (manager.ControlFlowManager.ContinueFlag)
                {
                    manager.ControlFlowManager.ContinueFlag = false;
                    continue;
                }

                // 循环体执行完毕，进入下一次迭代前清除ExecutionPath
                // 这确保下一次迭代能够完整执行
                context.ExecutionPath = "";
                iterationCount++;
            }

            // 循环完成，清除循环状态
            context.LoopStates.Remove(loopPath);
        }
        finally
        {
            // 弹出循环路径
            context.PathStack.Pop();
            manager.ControlFlowManager.PopState();
        }
    }

    /// <summary>
    /// 求值循环条件并要求布尔结果；生成器上下文与标准路径共用。
    /// </summary>
    private static bool EvaluateCondition(WhileStatement node, VariateManager manager)
    {
        var value = node.Condition.Accept(RuntimeVisitors.CreateInterpreter(manager));
        if (value is not BoolLangValue varBool)
        {
            throw new TypeError(node, "期望布尔类型", $"实际得到了 {value.GetType().Name}");
        }

        return varBool.Value;
    }

    /// <summary>
    /// 标准 while 循环（非生成器）
    /// </summary>
    /// <param name="node">while 语句</param>
    /// <param name="manager">变量管理器</param>
    internal static void RunStandard(this WhileStatement node, VariateManager manager)
    {
        // 循环体与 if / for 一样是独立块作用域：
        // 体内首次声明的变量属于循环作用域（整轮循环共享，循环结束后不可见），
        // 对已有外层变量的赋值仍然写穿（manager.Set 先向上查找已有绑定）。
        manager.AddChildren();
        // 压入新的控制流状态
        manager.ControlFlowManager.PushState();

        try
        {
            // 标准 while 循环
            while (true)
            {
                ExecutionCancellation.ThrowIfRequested();
                // 获取条件表达式的值
                bool conditionResult = EvaluateCondition(node, manager);
                // 注意：不要在这里调用 ReturnToPool()，因为表达式可能会重用这个对象
                // 如果在这里归还到池并重置，下次迭代时可能会得到错误的值

                // 如果条件为 false，退出循环
                if (!conditionResult)
                {
                    break;
                }

                // 记录循环迭代（性能监控）
                manager.Interpreter?.PerformanceMonitor?.RecordLoopIteration();

                // 执行循环体
                node.Block.Accept(RuntimeVisitors.CreateInterpreter(manager));

                // 处理 return：循环体内 return 后必须立刻退出循环，避免无限循环
                if (manager.IsReturn)
                {
                    break;
                }

                // 处理 break
                if (manager.ControlFlowManager.BreakFlag)
                {
                    manager.ControlFlowManager.BreakFlag = false;
                    break;
                }

                // 处理 continue
                if (manager.ControlFlowManager.ContinueFlag)
                {
                    manager.ControlFlowManager.ContinueFlag = false;
                }
            }
        }
        finally
        {
            // 弹出当前控制流状态
            manager.ControlFlowManager.PopState();
            // 退出循环块作用域：体内声明不泄漏到循环之后
            manager.RemoveChildren();
        }
    }
}
