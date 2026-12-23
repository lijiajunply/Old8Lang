using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

internal static partial class AsyncForInStatementRuntimeExtensions
{
    /// <summary>
    /// 在生成器上下文中迭代同步生成器：实例缓存在上下文里，外层 <c>yield</c> 后从同一实例继续推进，
    /// 正常完成、break 或异常退出时释放实例并执行生成器的语言 <c>finally</c>。
    /// </summary>
    private static void RunGeneratorContextSyncGenerator(
        this AsyncForInStatement node,
        VariateManager manager,
        GeneratorLangValue generator,
        AsyncGeneration.GeneratorExecutionContext context,
        string loopPath)
    {
        var loopStateKey = loopPath + "/state";

        // 与异步流/异步生成器分支一致：首次进入或从循环体 yield 恢复时清除执行路径，
        // 否则循环体会被当作「已执行过」而跳过 yield 语句，导致推进两次却只发出一个值。
        var resumingFromYield = context.LoopStates.TryGetValue(loopStateKey, out var state) && state == 1;
        if (context.LoopStates.TryAdd(loopStateKey, 0))
        {
            context.ExecutionPath = "";
        }
        else if (resumingFromYield)
        {
            context.LoopStates[loopStateKey] = 0;
            context.ExecutionPath = "";
        }

        context.PathStack.Push("/async-for-in");

        try
        {
            while (generator.State != GeneratorLangValue.GeneratorState.Completed)
            {
                manager.ControlFlowManager.ResetCurrentState();

                generator.Accept(RuntimeVisitors.CreateInterpreter(manager));

                if (generator.State == GeneratorLangValue.GeneratorState.Completed)
                {
                    break;
                }

                if (generator.State != GeneratorLangValue.GeneratorState.Suspended)
                {
                    continue;
                }

                var currentValue = generator.NextValue;
                if (currentValue is null or VoidLangValue)
                {
                    continue;
                }

                LoopVariableBinding.Bind(node.Ids, currentValue, manager, localScope: false);


                if (!LoopIterationFilter.ShouldRun(node, node.Filter, manager)) continue;


                node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                // 外层异步生成器在这里 yield：保留实例，恢复后从下一项继续
                if (context.HasYielded)
                {
                    // 把执行路径指回 async-for 语句本身，恢复时重新进入本方法继续推进同一实例
                    context.LoopStates[loopStateKey] = 1;
                    context.ExecutionPath = loopPath;
                    return;
                }

                if (manager.ControlFlowManager.BreakFlag)
                {
                    manager.ControlFlowManager.BreakFlag = false;
                    break;
                }

                if (manager.ControlFlowManager.ContinueFlag)
                {
                    manager.ControlFlowManager.ContinueFlag = false;
                }
            }

            generator.Dispose();
            context.AsyncStreamCache.Remove(loopPath);
            context.LoopStates.Remove(loopStateKey);
            context.ExecutionPath = "";
        }
        catch
        {
            generator.Dispose();
            context.AsyncStreamCache.Remove(loopPath);
            context.LoopStates.Remove(loopStateKey);
            throw;
        }
        finally
        {
            context.PathStack.Pop();
        }
    }
}
