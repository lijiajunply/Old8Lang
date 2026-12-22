using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.AsyncGeneration;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Visitor;

/// <summary>解释器生成器上下文中的 C 风格 for 循环执行与循环状态清理。</summary>
internal static class GeneratorForLoopRunner
{
    internal static void Run(InterpreterVisitor visitor, VariateManager manager, ForStatement node)
    {
        var context = manager.GeneratorContext!;
        var loopPath = context.GetCurrentPath() + "/for";
        var isResuming = context.LoopStates.ContainsKey(loopPath);
        var isResumingBody = isResuming &&
                             !string.IsNullOrEmpty(context.ExecutionPath) &&
                             context.ExecutionPath.StartsWith(loopPath + "/", StringComparison.Ordinal);
        var loopVarId = node.Init.Id;
        var shadowCacheKey = loopVarId is not null ? $"{loopPath}::shadow::{loopVarId.IdName}" : null;

        manager.ControlFlowManager.PushState();
        context.PathStack.Push("/for");

        try
        {
            // 仅在首次进入循环时执行初始化，恢复时沿用已保存的循环变量状态
            if (!isResuming)
            {
                if (loopVarId is not null)
                {
                    var existingOuter = manager.GetValue(loopVarId);
                    if (existingOuter is not null && shadowCacheKey is not null)
                    {
                        context.AsyncStreamCache[shadowCacheKey] = existingOuter;
                    }

                    var initValue = node.Init.Value.Accept(visitor);
                    manager.Set(loopVarId, initValue);
                }
                else
                {
                    node.Init.Accept(visitor);
                }

                context.LoopStates[loopPath] = 1;
            }

            while (true)
            {
                ExecutionCancellation.ThrowIfRequested();
                manager.ControlFlowManager.ResetCurrentState();

                // 若正从当前迭代体内的 yield 恢复，跳过条件判断直接继续执行循环体剩余语句
                if (!isResumingBody)
                {
                    var varExpr = node.Condition.Accept(visitor);
                    bool condResult;
                    if (varExpr is BoolLangValue value)
                    {
                        condResult = value.Value;
                        value.ReturnToPool();
                    }
                    else
                    {
                        throw new TypeError(node, "期望布尔类型", $"实际得到了 {varExpr.GetType().Name}");
                    }

                    if (!condResult)
                    {
                        break;
                    }
                }

                manager.Interpreter?.PerformanceMonitor?.RecordLoopIteration();

                node.Block.Accept(visitor);

                // 遇到 yield：保持循环状态与当前循环变量值，等下次恢复后再完成本次迭代与递增
                if (context.HasYielded)
                {
                    context.LoopStates[loopPath] = 1;
                    return;
                }

                // 遇到 return 或生成器提前完成
                if (manager.IsReturn || context.IsCompleted)
                {
                    CleanupForGeneratorState(manager, context, loopPath, loopVarId, shadowCacheKey);
                    return;
                }

                isResumingBody = false;

                if (manager.ControlFlowManager.BreakFlag)
                {
                    manager.ControlFlowManager.BreakFlag = false;
                    break;
                }

                if (manager.ControlFlowManager.ContinueFlag)
                {
                    manager.ControlFlowManager.ContinueFlag = false;
                    node.Operation.Accept(visitor);
                    context.ExecutionPath = "";
                    continue;
                }

                // 本次迭代体执行完毕：执行循环增量，并清空恢复路径以进入下一轮完整执行
                node.Operation.Accept(visitor);
                context.ExecutionPath = "";
            }

            CleanupForGeneratorState(manager, context, loopPath, loopVarId, shadowCacheKey);
            context.ExecutionPath = "";
        }
        finally
        {
            context.PathStack.Pop();
            manager.ControlFlowManager.PopState();
        }
    }

    private static void CleanupForGeneratorState(
        VariateManager manager,
        GeneratorExecutionContext context,
        string loopPath,
        LangId? loopVarId,
        string? shadowCacheKey)
    {
        context.LoopStates.Remove(loopPath);
        if (loopVarId is not null &&
            shadowCacheKey is not null &&
            context.AsyncStreamCache.TryGetValue(shadowCacheKey, out var outerValObj))
        {
            if (outerValObj is LangValueType outerVal)
            {
                manager.Set(loopVarId, outerVal);
            }

            context.AsyncStreamCache.Remove(shadowCacheKey);
        }
    }
}
