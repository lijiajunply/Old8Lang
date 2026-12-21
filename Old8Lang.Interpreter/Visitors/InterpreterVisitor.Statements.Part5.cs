using Old8Lang.AST.Expression;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Runtime;
using Old8Lang.AsyncGeneration;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.ExternProviders;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.ModuleSystem.Core;
using Old8Lang.TypeSystem;
using System.Reflection;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Visitor;

partial class InterpreterVisitor
{
    /// <summary>
    /// 在生成器上下文中执行 C 风格 for 循环（基于路径保存初始化状态与循环变量，支持任意位置 yield 与嵌套 for）。
    /// </summary>
    private void RunForWithGeneratorContext(ForStatement node)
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

                    var initValue = node.Init.Value.Accept(this);
                    manager.Set(loopVarId, initValue);
                }
                else
                {
                    node.Init.Accept(this);
                }

                context.LoopStates[loopPath] = 1;
            }

            while (true)
            {
                Old8Lang.Execution.ExecutionCancellation.ThrowIfRequested();
                manager.ControlFlowManager.ResetCurrentState();

                // 若正从当前迭代体内的 yield 恢复，跳过条件判断直接继续执行循环体剩余语句
                if (!isResumingBody)
                {
                    var varExpr = node.Condition.Accept(this);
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

                node.Block.Accept(this);

                // 遇到 yield：保持循环状态与当前循环变量值，等下次恢复后再完成本次迭代与递增
                if (context.HasYielded)
                {
                    context.LoopStates[loopPath] = 1;
                    return;
                }

                // 遇到 return 或生成器提前完成
                if (manager.IsReturn || context.IsCompleted)
                {
                    CleanupForGeneratorState(context, loopPath, loopVarId, shadowCacheKey);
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
                    node.Operation.Accept(this);
                    context.ExecutionPath = "";
                    continue;
                }

                // 本次迭代体执行完毕：执行循环增量，并清空恢复路径以进入下一轮完整执行
                node.Operation.Accept(this);
                context.ExecutionPath = "";
            }

            CleanupForGeneratorState(context, loopPath, loopVarId, shadowCacheKey);
            context.ExecutionPath = "";
        }
        finally
        {
            context.PathStack.Pop();
            manager.ControlFlowManager.PopState();
        }
    }

}
