using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Syntax;
using Old8Lang.Error;
using Old8Lang.AsyncGeneration;
using Old8Lang.Interpreter;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>
/// ForInStatement 的执行/编译辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
internal static partial class ForInStatementRuntimeExtensions
{
    /// <summary>
    /// 标准 for-in 循环（非生成器）
    /// </summary>
    internal static void RunStandard(this ForInStatement node, VariateManager manager)
    {
        manager.AddChildren();
        // 与 C 风格 for 保持一致：循环变量绑定在本轮作用域，闭包按轮次捕获
        manager.BeginIterationScope();
        // 压入新的控制流状态
        manager.ControlFlowManager.PushState();

        try
        {
            // 直接范围字面量作为来源时按计数迭代，不物化整个数组；
            // 端点/步长/数量校验沿用 RangeLangValue 的同一套规则且在循环体之前完成。
            if (node.Ids.Count == 1 && node.Expression is RangeLiteralExpression directRange)
            {
                RunDirectRange(node, manager, directRange);
                return;
            }

            var value = node.Expression.Accept(RuntimeVisitors.CreateInterpreter(manager));

            // 处理异步生成器对象（异步流）
            if (value is AsyncGeneratorLangValue asyncGenerator)
            {
                // 异步生成器迭代逻辑：提前退出或异常时释放（Dispose 会运行语言 finally）
                try
                {
                while (true)
                {
                    // 在每次循环迭代开始时重置控制流标志
                    manager.ControlFlowManager.ResetCurrentState();

                    // 运行异步生成器，获取下一个值（同步等待）
                    asyncGenerator.Accept(RuntimeVisitors.CreateInterpreter(manager));

                    // 检查异步生成器是否已完成
                    if (asyncGenerator.State == AsyncGeneratorLangValue.AsyncGeneratorState.Completed)
                    {
                        break;
                    }

                    // 检查异步生成器是否处于Suspended状态，表示有值生成
                    if (asyncGenerator.State == AsyncGeneratorLangValue.AsyncGeneratorState.Suspended)
                    {
                        // 使用asyncGenerator.NextValue作为当前值
                        var currentValue = asyncGenerator.NextValue;

                        if (currentValue is not null && currentValue is not VoidLangValue)
                        {
                            // 赋值给标识符
                            manager.SetLocal(node.Id, currentValue);

                            // 执行循环体
                            node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                            // 处理 return
                            if (manager.IsReturn)
                            {
                                break;
                            }

                            // 处理break
                            if (manager.ControlFlowManager.BreakFlag)
                            {
                                manager.ControlFlowManager.BreakFlag = false;
                                break;
                            }

                            // 处理continue
                            if (manager.ControlFlowManager.ContinueFlag)
                            {
                                manager.ControlFlowManager.ContinueFlag = false;
                            }
                        }
                    }
                }
                }
                finally
                {
                    if (asyncGenerator.State != AsyncGeneratorLangValue.AsyncGeneratorState.Completed)
                    {
                        asyncGenerator.Dispose();
                    }
                }
            }
            // 处理AsyncStreamLangValue（也是异步生成器的包装）
            else if (value is AsyncStreamLangValue asyncStream)
            {
                // 异步流迭代逻辑：提前退出或异常时释放
                try
                {
                while (true)
                {
                    // 在每次循环迭代开始时重置控制流标志
                    manager.ControlFlowManager.ResetCurrentState();

                    // 运行异步流，获取下一个值（同步等待）
                    asyncStream.Accept(RuntimeVisitors.CreateInterpreter(manager));

                    // 检查异步流是否已完成
                    if (asyncStream.State == AsyncGeneratorLangValue.AsyncGeneratorState.Completed)
                    {
                        break;
                    }

                    // 检查异步流是否处于Suspended状态，表示有值生成
                    if (asyncStream.State == AsyncGeneratorLangValue.AsyncGeneratorState.Suspended)
                    {
                        // 使用asyncStream.NextValue作为当前值
                        var currentValue = asyncStream.NextValue;

                        if (currentValue is not null && currentValue is not VoidLangValue)
                        {
                            // 赋值给标识符
                            manager.SetLocal(node.Id, currentValue);

                            // 执行循环体
                            node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                            // 处理 return
                            if (manager.IsReturn)
                            {
                                break;
                            }

                            // 处理break
                            if (manager.ControlFlowManager.BreakFlag)
                            {
                                manager.ControlFlowManager.BreakFlag = false;
                                break;
                            }

                            // 处理continue
                            if (manager.ControlFlowManager.ContinueFlag)
                            {
                                manager.ControlFlowManager.ContinueFlag = false;
                            }
                        }
                    }
                }
                }
                finally
                {
                    if (asyncStream.State != AsyncGeneratorLangValue.AsyncGeneratorState.Completed)
                    {
                        asyncStream.Dispose();
                    }
                }
            }
            // 处理生成器对象
            else if (value is GeneratorLangValue generator)
            {
                // 生成器迭代逻辑：提前退出或异常时中止并运行语言 finally
                try
                {
                while (true)
                {
                     // 在每次循环迭代开始时重置控制流标志
                    manager.ControlFlowManager.ResetCurrentState();

                    // 运行生成器，获取下一个值
                    generator.Accept(RuntimeVisitors.CreateInterpreter(manager));

                    // 检查生成器是否已完成
                    if (generator.State == GeneratorLangValue.GeneratorState.Completed)
                    {
                        break;
                    }

                    // 检查生成器是否处于Suspended状态，表示有值生成
                    if (generator.State == GeneratorLangValue.GeneratorState.Suspended)
                    {
                        // 使用generator.NextValue作为当前值
                        var currentValue = generator.NextValue;

                        if (currentValue is not null && currentValue is not VoidLangValue)
                        {
                            // 赋值给标识符
                            // 多个标识符的情况，只赋值给第一个
                            manager.SetLocal(node.Id, currentValue);

                            // 执行循环体
                            node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                            // 处理 return
                            if (manager.IsReturn)
                            {
                                break;
                            }

                            // 处理break
                            if (manager.ControlFlowManager.BreakFlag)
                            {
                                manager.ControlFlowManager.BreakFlag = false;
                                break;
                            }

                            // 处理continue
                            if (manager.ControlFlowManager.ContinueFlag)
                            {
                                manager.ControlFlowManager.ContinueFlag = false;
                            }
                        }
                        else
                        {
                            // 如果返回 VoidLangValue，生成器已完成
                            break;
                        }
                    }
                    else
                    {
                        // 如果既不是Completed也不是Suspended，则退出循环
                        break;
                    }
                }
                }
                finally
                {
                    if (generator.State != GeneratorLangValue.GeneratorState.Completed)
                    {
                        generator.Dispose();
                    }
                }
            }
            // 处理普通列表对象
            else if (value is ILangList oldList)
            {
                foreach (var idValue in oldList.GetItems())
                {
                    if (node.Ids.Count == 1)
                    {
                        // 单个标识符的情况：迭代元素若是元组（例如字典迭代产出的键值对），
                        // 必须先求值再绑定，否则绑定到的元组 ItemValues 为空，读取时会得到空元组
                        if (idValue is TupleLangValue singleTuple)
                        {
                            singleTuple.Accept(RuntimeVisitors.CreateInterpreter(manager));
                        }

                        manager.SetLocal(node.Id, idValue);
                    }
                    else
                    {
                        // 多个标识符的情况，处理键值对
                        if (idValue is TupleLangValue tupleValue)
                        {
                            // 运行元组，获取实际值
                            tupleValue.Accept(RuntimeVisitors.CreateInterpreter(manager));

                            // 字典键值对，赋值给多个标识符
                            var values = tupleValue.GetItems().ToList();

                            for (var i = 0; i < node.Ids.Count && i < values.Count; i++)
                            {
                                manager.SetLocal(node.Ids[i], values[i]);
                            }
                        }
                        else
                        {
                            // 不是键值对，只赋值给第一个标识符
                            manager.SetLocal(node.Id, idValue);
                        }
                    }

                    // 执行循环体
                    node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                    // 处理 return
                    if (manager.IsReturn)
                    {
                        break;
                    }

                    // 处理break
                    if (manager.ControlFlowManager.BreakFlag)
                    {
                        manager.ControlFlowManager.BreakFlag = false;
                        break;
                    }

                    // 处理continue
                    if (manager.ControlFlowManager.ContinueFlag)
                    {
                        manager.ControlFlowManager.ContinueFlag = false;
                    }
                }
            }
            else
            {
                throw new TypeError(node, "IOldList或GeneratorLangValue", value.GetType().Name);
            }
        }
        finally
        {
            // 弹出当前控制流状态
            manager.ControlFlowManager.PopState();
            manager.RemoveChildren();
        }
    }
    /// <summary>
    /// 直接范围字面量作为 for-in 来源时的计数循环：只求值端点与步长，
    /// 不分配元素数组；绑定类型（整数/字符）、迭代顺序与循环体控制流同原路径。
    /// </summary>
    private static void RunDirectRange(ForInStatement node, VariateManager manager, RangeLiteralExpression range)
    {
        var visitor = RuntimeVisitors.CreateInterpreter(manager);
        var start = (range.Start?.Accept(visitor) as ILiteralSyntax)?.LiteralValue;
        var end = (range.End?.Accept(visitor) as ILiteralSyntax)?.LiteralValue;
        var step = range.Step is null ? 1 : (range.Step.Accept(visitor) as IntLangValue)?.Value;
        var plan = RangeLangValue.CreatePlan(start, end, step, range.IncludeStart, range.IncludeEnd, range.Position);

        var offset = (long)(range.IncludeStart ? 0 : plan.Step);
        for (var index = 0L; index < plan.Count; index++, offset += plan.Step)
        {
            var number = (int)(plan.Start + plan.Direction * offset);
            LangValueType current = plan.IsChar
                ? new CharLangValue((char)number)
                : new IntLangValue(number);
            manager.SetLocal(node.Id, current);

            node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

            if (manager.IsReturn)
            {
                break;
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
    }

    /// <summary>
    /// 生成器上下文中的 for-in 循环（新架构）
    /// </summary>
    internal static void RunWithGeneratorContext(this ForInStatement node, VariateManager manager)
    {
        // 不要在这里调用 AddChildren()，生成器需要跨yield保持所有变量状态
        manager.ControlFlowManager.PushState();

        var context = manager.GeneratorContext!;

        try
        {
            // 检查是否有缓存的生成器（从 yield 恢复）
            {
                var loopPath = context.GetCurrentPath() + "/for-in";
                var cacheKey = loopPath + "/generator";
                if (context.AsyncStreamCache.TryGetValue(cacheKey, out var cachedObj) && cachedObj is GeneratorLangValue cachedGenerator)
                {
                    // 从缓存恢复，直接使用缓存的生成器，不重新执行 expression
                    node.RunStandardGenerator(manager, cachedGenerator, context);
                    return;
                }
            }

            // 首次执行，运行表达式获取值
            var value = node.Expression.Accept(RuntimeVisitors.CreateInterpreter(manager));

            // 对于生成器和异步生成器，保持原有逻辑（它们自己管理状态）
            if (value is AsyncGeneratorLangValue asyncGenerator)
            {
                node.RunStandardAsyncGenerator(manager, asyncGenerator);
                return;
            }

            if (value is AsyncStreamLangValue asyncStream)
            {
                node.RunStandardAsyncStream(manager, asyncStream);
                return;
            }

            if (value is GeneratorLangValue generator)
            {
                node.RunStandardGenerator(manager, generator, context);
                return;
            }

            // 处理普通列表：需要支持从上次 yield 位置恢复
            if (value is ILangList oldList)
            {
                var items = oldList.GetItems().ToList();

                // 获取当前循环路径
                var loopPath = context.GetCurrentPath() + "/for-in";

                // 从循环状态中恢复起始索引
                int startIndex = 0;
                bool isResumingLoop = false;
                if (context.LoopStates.TryGetValue(loopPath, out var savedIndex))
                {
                    startIndex = savedIndex;
                    isResumingLoop = true;
                }

                // 将循环路径压栈
                context.PathStack.Push("/for-in");

                try
                {
                    // 从 startIndex 开始迭代
                    for (int i = startIndex; i < items.Count; i++)
                    {
                        manager.ControlFlowManager.ResetCurrentState();

                        // 检查是否有子循环状态存在
                        var childLoopPrefix = loopPath + "/";
                        var hasChildLoopState = context.LoopStates.Keys.Any(k => k.StartsWith(childLoopPrefix));

                        // 如果没有子循环状态，说明这是新的迭代，清除之前可能残留的子循环状态
                        // 如果有子循环状态，说明是从子循环恢复，保持状态
                        if (!hasChildLoopState)
                        {
                            var childKeysToRemove = context.LoopStates.Keys.Where(k => k.StartsWith(childLoopPrefix)).ToList();
                            foreach (var key in childKeysToRemove)
                            {
                                context.LoopStates.Remove(key);
                            }
                        }

                        var idValue = items[i];

                        // 设置循环变量
                        if (node.Ids.Count == 1)
                        {
                            manager.Set(node.Id, idValue);
                        }
                        else
                        {
                            if (idValue is TupleLangValue tupleValue)
                            {
                                tupleValue.Accept(RuntimeVisitors.CreateInterpreter(manager));
                                var values = tupleValue.GetItems().ToList();
                                for (var j = 0; j < node.Ids.Count && j < values.Count; j++)
                                {
                                    manager.Set(node.Ids[j], values[j]);
                                }
                            }
                            else
                            {
                                manager.Set(node.Id, idValue);
                            }
                        }

                        // 清除 ExecutionPath，让新的迭代能够完整执行
                        // 关键修复：只有在从当前迭代内部的 yield 恢复时才保持 ExecutionPath
                        // 如果 ExecutionPath 指向上一次迭代的语句，必须清除，否则会导致语句被错误跳过
                        bool isResumingFromCurrentIteration = isResumingLoop && i == startIndex && !string.IsNullOrEmpty(context.ExecutionPath);

                        if (!isResumingFromCurrentIteration)
                        {
                            // 新迭代或首次进入：清除 ExecutionPath，让所有语句正常执行
                            // 但如果有子循环状态，保持 ExecutionPath 以便子循环恢复
                            if (!hasChildLoopState)
                            {
                                context.ExecutionPath = "";
                            }
                        }
                        // else: 从当前迭代内部的 yield 恢复，保持 ExecutionPath

                        // 执行循环体
                        node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                        // 检查是否遇到 yield
                        if (context.HasYielded)
                        {
                            // 保存当前迭代位置，以便从 yield 后继续执行
                            context.LoopStates[loopPath] = i;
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
                        }
                    }

                    // 循环完成，清除当前循环及其所有子循环的状态
                    var keysToRemove = context.LoopStates.Keys.Where(k => k == loopPath || k.StartsWith(loopPath + "/")).ToList();
                    foreach (var key in keysToRemove)
                    {
                        context.LoopStates.Remove(key);
                    }

                    // 循环正常完成，清除 ExecutionPath，以便外层 BlockStatement 能继续执行后续语句
                    context.ExecutionPath = "";
                }
                finally
                {
                    // 弹出循环路径
                    context.PathStack.Pop();
                }
            }
            else
            {
                throw new TypeError(node, "IOldList或GeneratorLangValue", value.GetType().Name);
            }
        }
        finally
        {
            manager.ControlFlowManager.PopState();
        }
    }
    /// <summary>
    /// 在生成器上下文中处理异步生成器（保持原有逻辑）
    /// </summary>
    private static void RunStandardAsyncGenerator(this ForInStatement node, VariateManager manager, AsyncGeneratorLangValue asyncGenerator)
    {
        var context = manager.GeneratorContext!;
        var suspended = false;
        try
        {
            while (true)
            {
                manager.ControlFlowManager.ResetCurrentState();
                asyncGenerator.Accept(RuntimeVisitors.CreateInterpreter(manager));

                if (asyncGenerator.State == AsyncGeneratorLangValue.AsyncGeneratorState.Completed)
                {
                    break;
                }

                if (asyncGenerator.State == AsyncGeneratorLangValue.AsyncGeneratorState.Suspended)
                {
                    var currentValue = asyncGenerator.NextValue;

                    if (currentValue is not null and not VoidLangValue)
                    {
                        manager.Set(node.Id, currentValue);
                        node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                        if (context.HasYielded)
                        {
                            suspended = true;
                            return;
                        }

                        if (manager.IsReturn)
                        {
                            break;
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
                }
            }
        }
        finally
        {
            if (!suspended &&
                asyncGenerator.State != AsyncGeneratorLangValue.AsyncGeneratorState.Completed)
            {
                asyncGenerator.Dispose();
            }
        }
    }
    /// <summary>
    /// 在生成器上下文中处理异步流（保持原有逻辑）
    /// </summary>
    private static void RunStandardAsyncStream(this ForInStatement node, VariateManager manager, AsyncStreamLangValue asyncStream)
    {
        var context = manager.GeneratorContext!;
        var suspended = false;
        try
        {
            while (true)
            {
                manager.ControlFlowManager.ResetCurrentState();
                asyncStream.Accept(RuntimeVisitors.CreateInterpreter(manager));

                if (asyncStream.State == AsyncGeneratorLangValue.AsyncGeneratorState.Completed)
                {
                    break;
                }

                if (asyncStream.State == AsyncGeneratorLangValue.AsyncGeneratorState.Suspended)
                {
                    var currentValue = asyncStream.NextValue;

                    if (currentValue is not null and not VoidLangValue)
                    {
                        manager.Set(node.Id, currentValue);
                        node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                        if (context.HasYielded)
                        {
                            suspended = true;
                            return;
                        }

                        if (manager.IsReturn)
                        {
                            break;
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
                }
            }
        }
        finally
        {
            if (!suspended &&
                asyncStream.State != AsyncGeneratorLangValue.AsyncGeneratorState.Completed)
            {
                asyncStream.Dispose();
            }
        }
    }
    /// <summary>
    /// 在生成器上下文中处理同步生成器（新架构：支持嵌套生成器状态保存）
    /// </summary>
    private static void RunStandardGenerator(this ForInStatement node, VariateManager manager, GeneratorLangValue generatorValue, GeneratorExecutionContext context)
    {
        // 获取当前循环路径
        var loopPath = context.GetCurrentPath() + "/for-in";

        // 尝试从缓存中恢复生成器（如果是从 yield 恢复）
        GeneratorLangValue generator;
        var cacheKey = loopPath + "/generator";
        if (context.AsyncStreamCache.TryGetValue(cacheKey, out var cachedObj) && cachedObj is GeneratorLangValue cachedGenerator)
        {
            // 使用缓存的生成器实例
            generator = cachedGenerator;
        }
        else
        {
            // 第一次执行，使用传入的生成器并缓存
            generator = generatorValue;
            context.AsyncStreamCache[cacheKey] = generator;
        }

        // 将循环路径压栈
        context.PathStack.Push("/for-in");

        var suspended = false;

        // 外层从本循环体内部的 yield 恢复时，内层生成器保持上次产出的值，
        // 不能再推进一次；循环变量已由局部变量恢复。
        var resumingInsideIteration = !string.IsNullOrEmpty(context.ExecutionPath) &&
                                      context.ExecutionPath.StartsWith(loopPath + "/");
        try
        {
            while (true)
            {
                manager.ControlFlowManager.ResetCurrentState();

                if (resumingInsideIteration)
                {
                    resumingInsideIteration = false;
                }
                else
                {
                    // 新的迭代：清除指向已完成迭代的恢复路径，
                    // 避免循环体语句被 BlockStatement 的恢复逻辑跳过。
                    if (!string.IsNullOrEmpty(context.ExecutionPath) && !context.HasYielded)
                    {
                        context.ExecutionPath = "";
                    }

                    // 调用生成器的 Run 方法获取下一个值
                    generator.Accept(RuntimeVisitors.CreateInterpreter(manager));

                    if (generator.State == GeneratorLangValue.GeneratorState.Completed)
                    {
                        // 生成器完成，从缓存中移除
                        context.AsyncStreamCache.Remove(cacheKey);
                        break;
                    }

                    if (generator.State != GeneratorLangValue.GeneratorState.Suspended)
                    {
                        // 如果既不是Completed也不是Suspended，则退出循环
                        context.AsyncStreamCache.Remove(cacheKey);
                        break;
                    }

                    var currentValue = generator.NextValue;

                    if (currentValue is null || currentValue is VoidLangValue)
                    {
                        // 如果返回 VoidLangValue，生成器已完成
                        context.AsyncStreamCache.Remove(cacheKey);
                        break;
                    }

                    manager.Set(node.Id, currentValue);
                }

                node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                // 检查外部生成器是否 yield
                if (context.HasYielded)
                {
                    // 外部生成器 yield 了，需要保存当前状态并退出
                    // 生成器已经在缓存中，下次恢复时会继续
                    suspended = true;
                    return;
                }

                // 外层生成器 return：循环必须退出并释放内层生成器
                if (manager.IsReturn)
                {
                    break;
                }

                if (manager.ControlFlowManager.BreakFlag)
                {
                    manager.ControlFlowManager.BreakFlag = false;
                    // Break 时也要清除缓存
                    context.AsyncStreamCache.Remove(cacheKey);
                    break;
                }

                if (manager.ControlFlowManager.ContinueFlag)
                {
                    manager.ControlFlowManager.ContinueFlag = false;
                }
            }
        }
        finally
        {
            // 挂起（外层 yield）时保留内层生成器与缓存；真正退出时中止并运行其 finally
            if (!suspended)
            {
                if (generator.State != GeneratorLangValue.GeneratorState.Completed)
                {
                    generator.Dispose();
                }

                context.AsyncStreamCache.Remove(cacheKey);
            }

            // 弹出循环路径
            context.PathStack.Pop();
        }
    }
}
