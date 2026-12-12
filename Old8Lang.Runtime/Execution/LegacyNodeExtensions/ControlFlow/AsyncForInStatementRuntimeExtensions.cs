using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>
/// AsyncForInStatement 的执行/编译辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
internal static partial class AsyncForInStatementRuntimeExtensions
{
    /// <summary>
    /// 标准异步 for-in 循环（非生成器）
    /// </summary>
    internal static void RunStandard(this AsyncForInStatement node, VariateManager manager)
    {
        manager.AddChildren();
        // 压入新的控制流状态
        manager.ControlFlowManager.PushState();

        try
        {
            var value = node.Expression.Accept(RuntimeVisitors.CreateInterpreter(manager));

            // 处理 TaskLangValue - await 任务并获取结果
            if (value is TaskLangValue taskValue)
            {
                // Await 任务获取结果
                value = taskValue.Await();
            }

            // 处理 AsyncStreamLangValue
            if (value is AsyncStreamLangValue asyncStream)
            {
                // 异步流迭代逻辑
                var streamCompleted = false;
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
                            streamCompleted = true;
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
                                if (node.Ids.Count == 1)
                                {
                                    manager.Set(node.Id, currentValue);
                                }
                                else
                                {
                                    // 多个标识符的情况，处理键值对
                                    if (currentValue is TupleLangValue tupleValue)
                                    {
                                        // 运行元组，获取实际值
                                        tupleValue.Accept(RuntimeVisitors.CreateInterpreter(manager));

                                        // 字典键值对，赋值给多个标识符
                                        var values = tupleValue.GetItems().ToList();

                                        for (int i = 0; i < node.Ids.Count && i < values.Count; i++)
                                        {
                                            manager.Set(node.Ids[i], values[i]);
                                        }
                                    }
                                    else
                                    {
                                        // 不是键值对，只赋值给第一个标识符
                                        manager.Set(node.Id, currentValue);
                                    }
                                }

                                // 执行循环体
                                node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                                // return 立即退出循环并经 Close 回收内部枚举器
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
                catch
                {
                    // 已有异常优先：先尽力关闭内部枚举器，清理错误不得遮蔽原异常
                    try
                    {
                        asyncStream.Close();
                    }
                    catch
                    {
                        // 原异常优先
                    }

                    throw;
                }

                if (!streamCompleted)
                {
                    // 提前 break/return：释放跨 yield 缓存的内部枚举器（取消并等待在途工作）
                    asyncStream.Close();
                }
            }
            // 处理异步生成器对象
            else if (value is AsyncGeneratorLangValue asyncGenerator)
            {
                // 异步生成器迭代逻辑
                var generatorCompleted = false;
                try
                {
                    while (true)
                    {
                        // 在每次循环迭代开始时重置控制流标志
                        manager.ControlFlowManager.ResetCurrentState();

                        // 异步运行生成器，获取下一个值的 Task
                        var nextValueTask = asyncGenerator.RunAsync(manager);

                        // 等待 Task 完成并获取值
                        nextValueTask.Await();

                        // 检查生成器是否已完成
                        if (asyncGenerator.State == AsyncGeneratorLangValue.AsyncGeneratorState.Completed)
                        {
                            generatorCompleted = true;
                            break;
                        }

                        // 检查生成器是否处于Suspended状态，表示有值生成
                        if (asyncGenerator.State == AsyncGeneratorLangValue.AsyncGeneratorState.Suspended)
                        {
                            // 使用asyncGenerator.NextValue作为当前值
                            var currentValue = asyncGenerator.NextValue;

                            if (currentValue is not null && !(currentValue is VoidLangValue))
                            {
                                // 赋值给标识符
                                if (node.Ids.Count == 1)
                                {
                                    manager.Set(node.Id, currentValue);
                                }
                                else
                                {
                                    // 多个标识符的情况，处理键值对
                                    if (currentValue is TupleLangValue tupleValue)
                                    {
                                        // 运行元组，获取实际值
                                        tupleValue.Accept(RuntimeVisitors.CreateInterpreter(manager));

                                        // 字典键值对，赋值给多个标识符
                                        var values = tupleValue.GetItems().ToList();

                                        for (int i = 0; i < node.Ids.Count && i < values.Count; i++)
                                        {
                                            manager.Set(node.Ids[i], values[i]);
                                        }
                                    }
                                    else
                                    {
                                        // 不是键值对，只赋值给第一个标识符
                                        manager.Set(node.Id, currentValue);
                                    }
                                }

                                // 执行循环体
                                node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                                // return 立即退出循环并经 Close 回收内部枚举器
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
                catch
                {
                    // 已有异常优先：先尽力关闭内部枚举器，清理错误不得遮蔽原异常
                    try
                    {
                        asyncGenerator.Close();
                    }
                    catch
                    {
                        // 原异常优先
                    }

                    throw;
                }

                if (!generatorCompleted)
                {
                    // 提前 break/return：释放跨 yield 缓存的内部枚举器（取消并等待在途工作）
                    asyncGenerator.Close();
                }
            }
            // 处理普通生成器对象（向后兼容）
            else if (value is GeneratorLangValue generator)
            {
                try
                {
                    // 使用同步的 for-in 逻辑
                    while (true)
                    {
                        manager.ControlFlowManager.ResetCurrentState();

                        generator.Accept(RuntimeVisitors.CreateInterpreter(manager));

                        if (generator.State == GeneratorLangValue.GeneratorState.Completed)
                        {
                            break;
                        }

                        if (generator.State == GeneratorLangValue.GeneratorState.Suspended)
                        {
                            var currentValue = generator.NextValue;

                            if (currentValue is not null && !(currentValue is VoidLangValue))
                            {
                                if (node.Ids.Count == 1)
                                {
                                    manager.Set(node.Id, currentValue);
                                }
                                else
                                {
                                    if (currentValue is TupleLangValue tupleValue)
                                    {
                                        tupleValue.Accept(RuntimeVisitors.CreateInterpreter(manager));
                                        var values = tupleValue.GetItems().ToList();

                                        for (int i = 0; i < node.Ids.Count && i < values.Count; i++)
                                        {
                                            manager.Set(node.Ids[i], values[i]);
                                        }
                                    }
                                    else
                                    {
                                        manager.Set(node.Id, currentValue);
                                    }
                                }

                                node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                                if (manager.ControlFlowManager.BreakFlag)
                                {
                                    manager.ControlFlowManager.BreakFlag = false;
                                    break;
                                }
                            }
                        }
                    }
                }
                finally
                {
                    // 提前 break/return 或异常退出：中止生成器并执行其语言 finally
                    // （已完成时 Dispose 为空操作，不会重复执行 finally）。
                    generator.Dispose();
                }
            }
            // 处理异步序列对象（任何 IAsyncSequenceProvider，含解释器侧 AsyncSequenceLangValue）
            else if (value is IAsyncSequenceProvider asyncProvider)
            {
                var enumerator = asyncProvider.EnumerateAsync(CancellationToken.None).GetAsyncEnumerator();
                try
                {
                    while (true)
                    {
                        manager.ControlFlowManager.ResetCurrentState();
                        if (!enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult())
                        {
                            break;
                        }

                        var idValue = enumerator.Current as LangValueType
                                      ?? LangValueType.ObjToValue(enumerator.Current, node.Position);
                        if (node.Ids.Count == 1)
                        {
                            manager.Set(node.Id, idValue);
                        }
                        else if (idValue is TupleLangValue tupleValue)
                        {
                            tupleValue.Accept(RuntimeVisitors.CreateInterpreter(manager));
                            var values = tupleValue.GetItems().ToList();

                            for (int i = 0; i < node.Ids.Count && i < values.Count; i++)
                            {
                                manager.Set(node.Ids[i], values[i]);
                            }
                        }
                        else
                        {
                            manager.Set(node.Id, idValue);
                        }

                        node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                        // return 必须立刻退出循环：仍由 finally 释放枚举器，
                        // 否则会继续消费来源并吞掉外层函数的返回。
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
                finally
                {
                    enumerator.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
            }
            // 处理普通列表对象
            else if (value is ILangList oldList)
            {
                foreach (var idValue in oldList.GetItems())
                {
                    manager.ControlFlowManager.ResetCurrentState();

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

                            for (int i = 0; i < node.Ids.Count && i < values.Count; i++)
                            {
                                manager.Set(node.Ids[i], values[i]);
                            }
                        }
                        else
                        {
                            manager.Set(node.Id, idValue);
                        }
                    }

                    node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                    if (manager.ControlFlowManager.BreakFlag)
                    {
                        manager.ControlFlowManager.BreakFlag = false;
                        break;
                    }
                }
            }
            else
            {
                throw new TypeError(node,
                    "ILangList、GeneratorLangValue、AsyncGeneratorLangValue、AsyncStreamLangValue 或 TaskLangValue",
                    value.GetType().Name);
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
    /// 生成器上下文中的异步 for-in 循环
    /// </summary>
    internal static void RunWithGeneratorContext(this AsyncForInStatement node, VariateManager manager)
    {
        // 不要在这里调用 AddChildren()！
        // 异步 for-in 循环的变量应该在外层作用域中
        manager.ControlFlowManager.PushState();

        var context = manager.GeneratorContext!;

        try
        {
            // 获取当前循环路径，用于缓存异步流实例
            var loopPath = context.GetCurrentPath() + "/async-for-in";

            // 尝试从缓存中获取异步流实例
            LangValueType? value = null;
            if (context.AsyncStreamCache.TryGetValue(loopPath, out var cachedValue))
            {
                value = cachedValue as LangValueType;
            }

            // 如果缓存中没有，则evaluate表达式并缓存
            if (value is null)
            {
                value = node.Expression.Accept(RuntimeVisitors.CreateInterpreter(manager));

                // 处理 TaskLangValue - await 任务并获取结果
                if (value is TaskLangValue taskValue)
                {
                    value = taskValue.Await();
                }

                // 缓存异步流、异步生成器或异步序列实例
                if (value is AsyncStreamLangValue || value is AsyncGeneratorLangValue
                    || value is IAsyncSequenceProvider)
                {
                    context.AsyncStreamCache[loopPath] = value;
                }

                // 同步生成器的迭代状态本身就保存在实例里，跨外层 yield 恢复时必须复用同一实例，
                // 不能像普通列表那样每次重新求值（重新求值会从头发送，也可能拿到新实例）。
                if (value is GeneratorLangValue)
                {
                    context.AsyncStreamCache[loopPath] = value;
                }
            }

            // 处理同步生成器：逐次推进实例，跨外层 yield 恢复时从缓存实例继续
            if (value is GeneratorLangValue syncGenerator)
            {
                node.RunGeneratorContextSyncGenerator(manager, syncGenerator, context, loopPath);
                return;
            }

            // 处理 AsyncStreamLangValue
            if (value is AsyncStreamLangValue asyncStream)
            {
                node.RunGeneratorContextAsyncStream(manager, asyncStream, context, loopPath);
                return;
            }

            // 处理 AsyncGeneratorLangValue
            if (value is AsyncGeneratorLangValue asyncGenerator)
            {
                node.RunGeneratorContextAsyncGenerator(manager, asyncGenerator, context, loopPath);
                return;
            }

            // 处理异步序列对象（IAsyncSequenceProvider）：逐项消费并支持跨 yield 恢复，
            // 不能退化到 ILangList.GetItems() 一次性阻塞取全部。
            if (value is IAsyncSequenceProvider asyncProvider)
            {
                node.RunGeneratorContextAsyncSequence(manager, asyncProvider, context, loopPath);
                return;
            }

            // 处理普通列表对象：需要支持从上次 yield 位置恢复
            if (value is ILangList oldList)
            {
                node.RunGeneratorContextList(manager, oldList, context);
                return;
            }

            throw new TypeError(node,
                "ILangList、GeneratorLangValue、AsyncGeneratorLangValue、AsyncStreamLangValue 或 TaskLangValue",
                value.GetType().Name);
        }
        finally
        {
            manager.ControlFlowManager.PopState();
        }
    }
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
                if (currentValue is null || currentValue is VoidLangValue)
                {
                    continue;
                }

                if (node.Ids.Count == 1)
                {
                    manager.Set(node.Id, currentValue);
                }
                else if (currentValue is TupleLangValue tupleValue)
                {
                    tupleValue.Accept(RuntimeVisitors.CreateInterpreter(manager));
                    var values = tupleValue.GetItems().ToList();
                    for (var i = 0; i < node.Ids.Count && i < values.Count; i++)
                    {
                        manager.Set(node.Ids[i], values[i]);
                    }
                }
                else
                {
                    manager.Set(node.Id, currentValue);
                }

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

    /// <summary>
    /// 在生成器上下文中迭代异步序列（IAsyncSequenceProvider）。
    /// 枚举器缓存在上下文中，yield 返回时保留（不释放），恢复后从同一枚举器继续；
    /// 循环正常结束、break 或异常时释放枚举器。
    /// </summary>
    private static void RunGeneratorContextAsyncSequence(
        this AsyncForInStatement node,
        VariateManager manager,
        IAsyncSequenceProvider provider,
        AsyncGeneration.GeneratorExecutionContext context,
        string loopPath)
    {
        var loopStateKey = loopPath + "/state";
        var enumeratorKey = loopPath + "/async-enumerator";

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

        var keepEnumerator = false;
        try
        {
            while (true)
            {
                manager.ControlFlowManager.ResetCurrentState();

                IAsyncEnumerator<object?> enumerator;
                if (context.AsyncStreamCache.TryGetValue(enumeratorKey, out var cached)
                    && cached is IAsyncEnumerator<object?> cachedEnumerator)
                {
                    enumerator = cachedEnumerator;
                }
                else
                {
                    enumerator = provider.EnumerateAsync(CancellationToken.None).GetAsyncEnumerator();
                    context.AsyncStreamCache[enumeratorKey] = enumerator;
                }

                if (!enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult())
                {
                    break;
                }

                var currentValue = enumerator.Current as LangValueType
                                   ?? LangValueType.ObjToValue(enumerator.Current, node.Position);

                if (node.Ids.Count == 1)
                {
                    manager.Set(node.Id, currentValue);
                }
                else if (currentValue is TupleLangValue tupleValue)
                {
                    tupleValue.Accept(RuntimeVisitors.CreateInterpreter(manager));
                    var values = tupleValue.GetItems().ToList();
                    for (int i = 0; i < node.Ids.Count && i < values.Count; i++)
                    {
                        manager.Set(node.Ids[i], values[i]);
                    }
                }
                else
                {
                    manager.Set(node.Id, currentValue);
                }

                node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                if (context.HasYielded)
                {
                    context.LoopStates[loopStateKey] = 1;
                    context.ExecutionPath = loopPath;
                    keepEnumerator = true;
                    return;
                }

                // 生成器体内 return：立即退出循环，由 finally 释放枚举器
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

            context.ExecutionPath = "";
        }
        finally
        {
            if (!keepEnumerator)
            {
                if (context.AsyncStreamCache.Remove(enumeratorKey, out var cached)
                    && cached is IAsyncEnumerator<object?> enumerator)
                {
                    enumerator.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }

                context.AsyncStreamCache.Remove(loopPath);
                context.LoopStates.Remove(loopStateKey);
            }

            context.PathStack.Pop();
        }
    }

    /// <summary>
    /// 在生成器上下文中迭代异步流
    /// 异步流自己管理状态，可以跨yield保持状态
    ///
    /// 关键设计：当循环体yield时，我们保存当前的执行路径，
    /// 但将ExecutionPath修改为指向async-for语句本身，
    /// 这样下次恢复时会重新进入这个方法继续循环
    /// </summary>
    private static void RunGeneratorContextAsyncStream(this AsyncForInStatement node, VariateManager manager, AsyncStreamLangValue asyncStream,
        AsyncGeneration.GeneratorExecutionContext context, string loopPath)
    {
        // 使用 LoopStates 来追踪循环状态
        // 0: 循环正在进行中
        // 1: 循环从yield恢复，需要继续下一次迭代
        var loopStateKey = loopPath + "/state";

        // 检查是否从yield恢复
        bool resumingFromYield = context.LoopStates.TryGetValue(loopStateKey, out var state) && state == 1;

        if (context.LoopStates.TryAdd(loopStateKey, 0))
        {
            // 首次进入循环，清除ExecutionPath避免干扰
            context.ExecutionPath = "";
        }
        else if (resumingFromYield)
        {
            // 从yield恢复，重置状态为正常迭代
            context.LoopStates[loopStateKey] = 0;
            // 清除ExecutionPath，让循环体能够正常执行
            context.ExecutionPath = "";
        }

        // 将循环路径压栈
        context.PathStack.Push("/async-for-in");

        try
        {
            // 标准异步流迭代，在生成器上下文中
            while (true)
            {
                manager.ControlFlowManager.ResetCurrentState();

                asyncStream.Accept(RuntimeVisitors.CreateInterpreter(manager));

                if (asyncStream.State == AsyncGeneratorLangValue.AsyncGeneratorState.Completed)
                {
                    // 异步流完成，清除缓存和状态
                    context.AsyncStreamCache.Remove(loopPath);
                    context.LoopStates.Remove(loopStateKey);
                    break;
                }

                if (asyncStream.State == AsyncGeneratorLangValue.AsyncGeneratorState.Suspended)
                {
                    var currentValue = asyncStream.NextValue;

                    if (currentValue is not null && !(currentValue is VoidLangValue))
                    {
                        // 设置循环变量
                        if (node.Ids.Count == 1)
                        {
                            manager.Set(node.Id, currentValue);
                        }
                        else
                        {
                            if (currentValue is TupleLangValue tupleValue)
                            {
                                tupleValue.Accept(RuntimeVisitors.CreateInterpreter(manager));
                                var values = tupleValue.GetItems().ToList();
                                for (int i = 0; i < node.Ids.Count && i < values.Count; i++)
                                {
                                    manager.Set(node.Ids[i], values[i]);
                                }
                            }
                            else
                            {
                                manager.Set(node.Id, currentValue);
                            }
                        }

                        node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                        // 如果循环体中发生了yield，我们需要：
                        // 1. 标记循环状态为"从yield恢复"
                        // 2. 修改ExecutionPath指向async-for语句，而不是循环体内部
                        // 这样下次恢复时会重新进入这个方法继续循环
                        if (context.HasYielded)
                        {
                            // 标记为从yield恢复状态
                            context.LoopStates[loopStateKey] = 1;
                            // 将ExecutionPath设置为async-for-in语句的路径
                            // 这样下次恢复时会重新调用RunWithGeneratorContext -> RunGeneratorContextAsyncStream
                            context.ExecutionPath = loopPath;
                            return;
                        }

                        // 生成器体内 return：立即退出循环并回收内层异步流
                        if (manager.IsReturn)
                        {
                            context.AsyncStreamCache.Remove(loopPath);
                            context.LoopStates.Remove(loopStateKey);
                            asyncStream.Close();
                            break;
                        }

                        if (manager.ControlFlowManager.BreakFlag)
                        {
                            manager.ControlFlowManager.BreakFlag = false;
                            // 清除缓存和状态
                            context.AsyncStreamCache.Remove(loopPath);
                            context.LoopStates.Remove(loopStateKey);
                            // 提前 break：内层异步流不再消费，关闭其内部枚举器
                            asyncStream.Close();
                            break;
                        }

                        if (manager.ControlFlowManager.ContinueFlag)
                        {
                            manager.ControlFlowManager.ContinueFlag = false;
                        }
                    }
                }
            }

            // 循环正常完成，清除ExecutionPath
            context.ExecutionPath = "";
        }
        catch
        {
            // 已有异常优先：先尽力关闭内层异步流，清理错误不得遮蔽原异常
            try
            {
                asyncStream.Close();
            }
            catch
            {
                // 原异常优先
            }

            throw;
        }
        finally
        {
            // 弹出循环路径
            context.PathStack.Pop();
        }
    }
    /// <summary>
    /// 在生成器上下文中迭代异步生成器
    /// 与异步流类似，需要在 yield 后能够恢复执行
    /// </summary>
    private static void RunGeneratorContextAsyncGenerator(this AsyncForInStatement node, VariateManager manager, AsyncGeneratorLangValue asyncGenerator,
        AsyncGeneration.GeneratorExecutionContext context, string loopPath)
    {
        // 使用 LoopStates 来追踪循环状态
        // 0: 循环正在进行中
        // 1: 循环从yield恢复，需要继续下一次迭代
        var loopStateKey = loopPath + "/state";

        // 检查是否从yield恢复
        bool resumingFromYield = context.LoopStates.TryGetValue(loopStateKey, out var state) && state == 1;

        if (context.LoopStates.TryAdd(loopStateKey, 0))
        {
            // 首次进入循环，清除ExecutionPath避免干扰
            context.ExecutionPath = "";
        }
        else if (resumingFromYield)
        {
            // 从yield恢复，重置状态为正常迭代
            context.LoopStates[loopStateKey] = 0;
            // 清除ExecutionPath，让循环体能够正常执行
            context.ExecutionPath = "";
        }

        // 将循环路径压栈
        context.PathStack.Push("/async-for-in");

        // 保存外层的 GeneratorContext，暂时清除以避免嵌套冲突
        var outerContext = manager.GeneratorContext;
        try
        {
            // 内层异步生成器应该在非生成器模式下运行
            manager.GeneratorContext = null;

            while (true)
            {
                manager.ControlFlowManager.ResetCurrentState();

                var nextValueTask = asyncGenerator.RunAsync(manager);
                nextValueTask.Await();

                if (asyncGenerator.State == AsyncGeneratorLangValue.AsyncGeneratorState.Completed)
                {
                    // 异步生成器完成，清除缓存和状态
                    context.AsyncStreamCache.Remove(loopPath);
                    context.LoopStates.Remove(loopStateKey);
                    break;
                }

                if (asyncGenerator.State == AsyncGeneratorLangValue.AsyncGeneratorState.Suspended)
                {
                    var currentValue = asyncGenerator.NextValue;

                    if (currentValue is not null && !(currentValue is VoidLangValue))
                    {
                        // 恢复外层的 GeneratorContext，以便执行循环体
                        manager.GeneratorContext = outerContext;

                        try
                        {
                            // 设置循环变量
                            if (node.Ids.Count == 1)
                            {
                                manager.Set(node.Id, currentValue);
                            }
                            else
                            {
                                if (currentValue is TupleLangValue tupleValue)
                                {
                                    tupleValue.Accept(RuntimeVisitors.CreateInterpreter(manager));
                                    var values = tupleValue.GetItems().ToList();
                                    for (int i = 0; i < node.Ids.Count && i < values.Count; i++)
                                    {
                                        manager.Set(node.Ids[i], values[i]);
                                    }
                                }
                                else
                                {
                                    manager.Set(node.Id, currentValue);
                                }
                            }

                            node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                            // 如果循环体中发生了yield，我们需要：
                            // 1. 标记循环状态为"从yield恢复"
                            // 2. 修改ExecutionPath指向async-for语句，而不是循环体内部
                            // 这样下次恢复时会重新进入这个方法继续循环
                            if (context.HasYielded)
                            {
                                // 标记为从yield恢复状态
                                context.LoopStates[loopStateKey] = 1;
                                // 将ExecutionPath设置为async-for-in语句的路径
                                // 这样下次恢复时会重新调用RunWithGeneratorContext -> RunGeneratorContextAsyncGenerator
                                context.ExecutionPath = loopPath;
                                return;
                            }

                            if (manager.IsReturn)
                            {
                                // 生成器体内 return：立即退出循环并回收内层异步生成器
                                context.AsyncStreamCache.Remove(loopPath);
                                context.LoopStates.Remove(loopStateKey);
                                asyncGenerator.Close();
                                break;
                            }

                            if (manager.ControlFlowManager.BreakFlag)
                            {
                                manager.ControlFlowManager.BreakFlag = false;
                                // 清除缓存和状态
                                context.AsyncStreamCache.Remove(loopPath);
                                context.LoopStates.Remove(loopStateKey);
                                // 提前 break：内层异步生成器不再消费，关闭其内部枚举器
                                asyncGenerator.Close();
                                break;
                            }

                            if (manager.ControlFlowManager.ContinueFlag)
                            {
                                manager.ControlFlowManager.ContinueFlag = false;
                            }
                        }
                        finally
                        {
                            // 清除 GeneratorContext 以继续迭代内层生成器
                            manager.GeneratorContext = null;
                        }
                    }
                }
            }

            // 循环正常完成，清除ExecutionPath
            context.ExecutionPath = "";
        }
        catch
        {
            // 已有异常优先：先尽力关闭内层异步生成器，清理错误不得遮蔽原异常
            try
            {
                asyncGenerator.Close();
            }
            catch
            {
                // 原异常优先
            }

            throw;
        }
        finally
        {
            // 恢复外层的 GeneratorContext
            manager.GeneratorContext = outerContext;
            // 弹出循环路径
            context.PathStack.Pop();
        }
    }
    /// <summary>
    /// 在生成器上下文中迭代普通列表（新架构）
    /// </summary>
    private static void RunGeneratorContextList(this AsyncForInStatement node, VariateManager manager, ILangList oldList,
        AsyncGeneration.GeneratorExecutionContext context)
    {
        var items = oldList.GetItems().ToList();

        // 获取当前循环路径
        var loopPath = context.GetCurrentPath() + "/async-for-in";

        // 从循环状态中恢复起始索引
        int startIndex = 0;
        if (context.LoopStates.TryGetValue(loopPath, out var savedIndex))
        {
            startIndex = savedIndex;
        }

        // 将循环路径压栈
        context.PathStack.Push("/async-for-in");

        try
        {
            for (int i = startIndex; i < items.Count; i++)
            {
                manager.ControlFlowManager.ResetCurrentState();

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

                // 执行循环体
                node.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));

                // 检查是否遇到 yield
                if (context.HasYielded)
                {
                    // 保存当前循环位置（下次从下一个元素开始）
                    context.LoopStates[loopPath] = i + 1;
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

            // 循环完成，清除循环状态
            context.LoopStates.Remove(loopPath);
        }
        finally
        {
            // 弹出循环路径
            context.PathStack.Pop();
        }
    }
}
