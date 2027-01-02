using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.AsyncGeneration;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// InterpreterVisitor - Statement 节点的 Visit 方法实现
/// </summary>
public partial class InterpreterVisitor
{
    /// <summary>
    /// 访问 ExtensionDeclaration 节点
    /// </summary>
    public LangValueType VisitExtensionDeclaration(ExtensionDeclaration node)
    {

        // 确保实例方法系统已初始化
        InstanceMethodInitializer.EnsureInitialized();

        // 获取目标类型：内置类型映射到包装类型，用户类按类名登记
        var targetType = ExtensionDeclarationRuntimeExtensions.ResolveTargetType(node.TargetTypeName);
        string? targetClassName = null;
        if (targetType == null)
        {
            if (ExtensionDeclarationRuntimeExtensions.IsUserClassTarget(node.TargetTypeName, manager))
            {
                // 用户类实例在解释器（AnyLangValue）与 IL（LangObject 子类）中没有统一的
                // CLR 实例类型，按语言类名登记，由实例调用点在类自身没有同名方法时回退解析。
                targetClassName = node.TargetTypeName;
                targetType = typeof(LangValueType);
            }
            else
            {
                throw new InvalidOperationError(node, $"无法找到类型 '{node.TargetTypeName}'");
            }
        }

        // 注册每个扩展方法
        foreach (var method in node.GetExtensionMethods())
        {
            // 创建扩展方法包装器
            var extensionMethod = new ExtensionMethodWrapper(
                targetType,
                method,
                manager,
                node.TargetGenericParameters,
                targetClassName
            );

            // 注册到当前会话的扩展方法作用域（不污染进程级全局注册表）
            if (targetClassName is null)
            {
                manager.Extensions.Register(extensionMethod);
            }
            else
            {
                manager.Extensions.RegisterForClass(targetClassName, extensionMethod);
            }
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 BreakStatement 节点
    /// </summary>
    public LangValueType VisitBreakStatement(BreakStatement node)
    {
        // 迁移自 BreakStatement.Run()
        manager.ControlFlowManager.BreakFlag = true;
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 ContinueStatement 节点
    /// </summary>
    public LangValueType VisitContinueStatement(ContinueStatement node)
    {
        // 迁移自 ContinueStatement.Run()
        manager.ControlFlowManager.ContinueFlag = true;
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 IfStatement 节点
    /// </summary>
    public LangValueType VisitIfStatement(IfStatement node)
    {
        // 迁移自 IfStatement.Run()
        var r = true;

        // 保存原始的 IsFunc 状态
        var originalIsFunc = manager.IsFunc;

        try
        {
            // 处理 if 块
            manager.AddChildren();
            // 在 if 语句块中，临时禁用函数上下文，允许修改外部变量
            manager.IsFunc = false;

            try
            {
                // 访问 ifChildBlock（直接调用其逻辑，因为 IfChild 不支持 Visitor）
                var ifChild = node[0] as IfChild;
                if (ifChild is not null && r)
                {
                    var predicate = ifChild.Condition.Accept(this);
                    if (predicate is not BoolLangValue conditionBool)
                    {
                        // if 条件必须是布尔值：与 while / for 条件一致，不做隐式真值转换
                        throw new TypeError(ifChild.Condition, "布尔类型", predicate.GetType().Name,
                            "if 条件必须是布尔类型");
                    }

                    if (conditionBool.Value)
                    {
                        ifChild.Block.Accept(this);
                        r = false;
                    }
                }

                manager.CaptureCurrentScopeForTryElse();
            }
            finally
            {
                manager.RemoveChildren();
            }

            // 处理 elif 块
            for (int i = 1; i < node.Count; i++)
            {
                var elifChild = node[i] as IfChild;
                if (elifChild is not null)
                {
                    manager.AddChildren();
                    // 在 elif 语句块中，临时禁用函数上下文，允许修改外部变量
                    manager.IsFunc = false;
                    try
                    {
                        if (r)
                        {
                            var predicate = elifChild.Condition.Accept(this);
                            if (predicate is not BoolLangValue elifBool)
                            {
                                throw new TypeError(elifChild.Condition, "布尔类型", predicate.GetType().Name,
                                    "elif 条件必须是布尔类型");
                            }

                            if (elifBool.Value)
                            {
                                elifChild.Block.Accept(this);
                                r = false;
                            }
                        }
                        manager.CaptureCurrentScopeForTryElse();
                    }
                    finally
                    {
                        manager.RemoveChildren();
                    }
                }
                else if (node[i] is BlockStatement elseBlock)
                {
                    // else 块与 if/elif 分支一样是独立块作用域：
                    // 体内首次声明的变量在分支结束后不可见，对已有外层变量的赋值仍然写穿。
                    if (r)
                    {
                        manager.AddChildren();
                        manager.IsFunc = false;
                        try
                        {
                            elseBlock.Accept(this);
                        }
                        finally
                        {
                            manager.CaptureCurrentScopeForTryElse();
                            manager.RemoveChildren();
                        }
                    }
                }
            }

            return new VoidLangValue();
        }
        finally
        {
            // 恢复原始的 IsFunc 状态
            manager.IsFunc = originalIsFunc;
        }
    }

    /// <summary>
    /// 访问 BlockStatement 节点
    /// </summary>
    public LangValueType VisitBlockStatement(BlockStatement node)
    {
        // 迁移自 BlockStatement.Run()
        // 检查是否有生成器上下文，决定执行模式
        if (manager.GeneratorContext is not null)
        {
            RunWithGeneratorContext(node);
        }
        else
        {
            // 标准执行模式（非生成器）
            // 先执行导入语句
            ExecuteImports(node);

            // 顺序执行所有语句
            for (int i = 0; i < node.Count; i++)
            {
                ExecutionCancellation.ThrowIfRequested();
                var statement = node[i];
                if (statement is not null)
                {
                    NotifyBeforeStatement(statement);

                    // 未迁移的节点仍使用其旧执行方法；逐节点切换到 Visitor。
                    statement.Accept(this);

                    // 检查 return 语句
                    if (manager.IsReturn)
                    {
                        return new VoidLangValue();
                    }

                    // 检查 break 和 continue 语句
                    if (manager.ControlFlowManager.BreakFlag || manager.ControlFlowManager.ContinueFlag)
                    {
                        return new VoidLangValue();
                    }
                }
            }
        }

        return new VoidLangValue();
    }

    /// <summary>
    /// 执行探针：解释模式 DAP 在此暂停，覆盖率在此计数（无探针时只有一次空判断）。
    /// </summary>
    private void NotifyBeforeStatement(OldStatement statement)
    {
        if ((manager.DebugHook ?? manager.Interpreter?.DebugHook) is { } hook)
        {
            var file = !string.IsNullOrWhiteSpace(statement.Position.FileName)
                ? statement.Position.FileName
                : manager.Path;
            hook.ShouldPauseBeforeStatement(statement, manager, file, null);
        }
    }

    private void ExecuteImports(BlockStatement node)
    {
        var pushedPending = manager.PushPendingClassDeclarations(node);
        try
        {
            foreach (var statement in node.ImportStatements)
            {
                statement.Accept(this);
            }
        }
        finally
        {
            if (pushedPending)
            {
                manager.PopPendingClassDeclarations();
            }
        }
    }

    /// <summary>
    /// 使用新架构运行（基于路径的状态恢复）
    /// </summary>
    /// <param name="node">正在执行的块语句。</param>
    private void RunWithGeneratorContext(BlockStatement node)
    {
        var context = manager.GeneratorContext!;

        // 先执行导入语句
        ExecuteImports(node);

        // 检查是否需要恢复执行
        bool isResuming = !string.IsNullOrEmpty(context.ExecutionPath);

        // 从头开始执行，使用路径匹配决定是否跳过语句
        for (int i = 0; i < node.OtherStatements.Count; i++)
        {
            var statement = node.OtherStatements[i];

            // 构建当前语句的路径
            var statementPath = $"/block[{i}]";
            context.PathStack.Push(statementPath);

            try
            {
                var currentPath = context.GetCurrentPath();

                // 如果正在恢复执行，检查是否应该跳过当前语句
                if (isResuming)
                {
                    // 如果执行路径等于当前路径+"/yield"，说明这是上次yield的位置
                    // 应该跳过这个语句，从下一个语句开始执行
                    if (context.ExecutionPath == currentPath + "/yield")
                    {
                        // Dispose 中止：在挂起点抛哨兵，让途经的 finally 正常收尾
                        if (context.AbortRequested)
                        {
                            throw new GeneratorAbortException();
                        }

                        // 清除 ExecutionPath 和恢复标志，从下一个语句开始正常执行
                        context.ExecutionPath = "";
                        isResuming = false;
                        continue;
                    }

                    // 如果执行路径不以当前路径开头，说明这个语句在恢复点之前，跳过
                    if (!context.ExecutionPath!.StartsWith(currentPath))
                    {
                        continue;
                    }
                }

                // 保存当前的 IsReturn 标志，以防止嵌套函数调用影响生成器的控制流
                var savedIsReturn = manager.IsReturn;

                // 恢复执行时会重新进入外层语句，只在首次执行时通知。
                if (!isResuming)
                {
                    NotifyBeforeStatement(statement);
                }

                // 执行语句
                statement.Accept(this);

                // 恢复 IsReturn 标志（如果语句是普通函数调用，它会设置并重置 IsReturn，但我们需要确保生成器的 IsReturn 不受影响）
                // 注意：如果语句本身是 return 语句，我们需要保留它设置的 IsReturn
                if (statement is not ReturnStatement)
                {
                    manager.IsReturn = savedIsReturn;
                }

                // 检查是否遇到yield
                if (context.HasYielded)
                {
                    return;
                }

                // 执行完语句后，如果 ExecutionPath 被清除，说明该语句已完成（比如循环结束）
                // 此时应该取消恢复模式，继续正常执行后续语句
                if (isResuming && string.IsNullOrEmpty(context.ExecutionPath))
                {
                    // 中止时不允许继续执行 yield 之后的语句，立即展开
                    if (context.AbortRequested)
                    {
                        throw new GeneratorAbortException();
                    }

                    isResuming = false;
                }

                // 检查是否遇到return或其他控制流
                if (manager.IsReturn || context.IsCompleted)
                {
                    context.IsCompleted = true;
                    return;
                }

                // 检查 break 和 continue 语句
                if (manager.ControlFlowManager.BreakFlag || manager.ControlFlowManager.ContinueFlag)
                {
                    return;
                }
            }
            finally
            {
                // 弹出当前路径
                context.PathStack.Pop();
            }
        }

        // 执行完毕，只有主函数体的 BlockStatement 才设置 IsCompleted
        // 循环体等嵌套的 BlockStatement 不应该设置 IsCompleted
        // 通过检查路径栈来判断：如果栈为空，说明是主函数体
        if (context.PathStack.Count == 0)
        {
            context.IsCompleted = true;
        }
    }

    /// <summary>
    /// 访问 WhileStatement 节点
    /// </summary>
    public LangValueType VisitWhileStatement(WhileStatement node)
    {

        // 检查是否使用新的生成器架构
        if (manager.GeneratorContext is not null)
        {
            // 新架构：标准 while 循环，生成器断点由 BlockStatement 处理
            node.RunWithGeneratorContext(manager);
        }
        else
        {
            // 标准 while 循环（非生成器）
            node.RunStandard(manager);
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 ForStatement 节点
    /// </summary>
    public LangValueType VisitForStatement(ForStatement node)
    {
        if (manager.GeneratorContext is not null)
        {
            GeneratorForLoopRunner.Run(this, manager, node);
            return new VoidLangValue();
        }

        manager.AddChildren();
        // 循环作用域按「每轮一个共享单元」捕获：闭包/惰性推导式看到的是本轮的值
        manager.BeginIterationScope();
        // 压入新的控制流状态
        manager.ControlFlowManager.PushState();

        try
        {
            // 使用 SetLocal 确保循环变量在当前作用域中创建，防止污染外层同名变量
            // 例如：外层 for i <- 0, i < 20 调用函数，函数内 for i <- 0, i < 5 不应修改外层 i
            if (node.Init.Value is ResultPropagationExpression)
            {
                // for 初始化子句的循环变量是新建局部绑定，先占位以允许Result 传播写入它；
                // 传播校验/早退由统一的赋值路径处理。
                if (node.Init.Id is { } loopId && loopId.IdName != "_")
                    manager.SetLocal(loopId, NullLangValue.Instance);
                node.Init.Accept(this);
                if (manager.IsReturn)
                    return new VoidLangValue();
            }
            else if (node.Init.Id is not null)
            {
                var initValue = node.Init.Value.Accept(this);
                manager.SetLocal(node.Init.Id, initValue);
            }
            else
            {
                node.Init.Accept(this);
            }

            // 性能优化：检测简单循环模式（可以优化的循环）
            _ = node.IsSimpleCountingLoop();

            while (true)
            {
                ExecutionCancellation.ThrowIfRequested();
                // 重置控制流状态，确保每次循环迭代开始时清除之前的break/continue标志
                manager.ControlFlowManager.ResetCurrentState();

                var varExpr = node.Condition.Accept(this);
                bool expr1;
                if (varExpr is BoolLangValue value)
                {
                    expr1 = value.Value;
                    // 优化：将临时布尔对象归还到对象池
                    value.ReturnToPool();
                }
                else
                    throw new TypeError(node, "期望布尔类型", $"实际得到了 {varExpr.GetType().Name}");

                if (expr1)
                {
                    // 记录循环迭代（性能监控）
                    manager.Interpreter?.PerformanceMonitor?.RecordLoopIteration();

                    node.Block.Accept(this);

                    // 处理 return：循环体内 return 后立刻退出循环
                    if (manager.IsReturn)
                    {
                        break;
                    }

                    // 处理yield：如果循环体中遇到yield，返回以暂停执行
                    if (manager.IsYield)
                    {
                        // 提前执行循环增量，确保生成器恢复时继续推进
                        node.Operation.Accept(this);
                        return new VoidLangValue();
                    }

                    // 处理break
                    if (manager.ControlFlowManager.BreakFlag)
                    {
                        manager.ControlFlowManager.BreakFlag = false;
                        break;
                    }

                    // 处理continue，执行循环增量操作
                    if (manager.ControlFlowManager.ContinueFlag)
                    {
                        manager.ControlFlowManager.ContinueFlag = false;
                        node.Operation.Accept(this);
                        if (manager.IsReturn)
                            break;
                        continue;
                    }

                    // 正常执行，执行循环增量操作
                    node.Operation.Accept(this);
                    if (manager.IsReturn)
                        break;
                }
                else
                    break;
            }
        }
        finally
        {
            // 弹出当前控制流状态
            manager.ControlFlowManager.PopState();
            manager.RemoveChildren();
        }

        return new VoidLangValue();
    }

}
