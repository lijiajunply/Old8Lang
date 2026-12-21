using Old8Lang.AST.Expression;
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
using Old8Lang.Compiler.Helpers;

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
                Old8Lang.Execution.ExecutionCancellation.ThrowIfRequested();
                var statement = node[i];
                if (statement is not null)
                {
                    // 调试探针：解释模式 DAP 在此暂停（无探针时零开销）。
                    if ((manager.DebugHook ?? manager.Interpreter?.DebugHook) is { } debugHook)
                    {
                        var hookFile = !string.IsNullOrWhiteSpace(statement.Position.FileName)
                            ? statement.Position.FileName
                            : manager.Path;
                        debugHook.ShouldPauseBeforeStatement(statement, manager, hookFile, null);
                    }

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
            RunForWithGeneratorContext(node);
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
            if (node.Init.Id is not null)
            {
                var initValue = node.Init.Value.Accept(this);
                manager.SetLocal(node.Init.Id, initValue);
            }
            else
            {
                node.Init.Accept(this);
            }

            // 性能优化：检测简单循环模式（可以优化的循环）
            bool isSimpleLoop = node.IsSimpleCountingLoop();

            while (true)
            {
                Old8Lang.Execution.ExecutionCancellation.ThrowIfRequested();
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
                        continue;
                    }

                    // 正常执行，执行循环增量操作
                    node.Operation.Accept(this);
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

    private void CleanupForGeneratorState(
        AsyncGeneration.GeneratorExecutionContext context,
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

    /// <summary>
    /// 访问 ForInStatement 节点
    /// </summary>
    public LangValueType VisitForInStatement(ForInStatement node)
    {

        // 检查是否在生成器上下文中
        if (manager.GeneratorContext is not null)
        {
            node.RunWithGeneratorContext(manager);
        }
        else
        {
            node.RunStandard(manager);
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 按当前泛型类型参数映射替换注解中的类型参数（T -> int）。
    /// 非泛型上下文或没有映射时原样返回。
    /// </summary>
    private string? ResolveGenericAnnotation(string? annotation)
    {
        if (string.IsNullOrEmpty(annotation))
            return annotation;

        if (manager.CurrentFunctionTypeArgumentMapping is not { Count: > 0 } mapping)
            return annotation;

        // const 只是只读标记，真正的类型约束在其后，替换时保留前缀
        if (annotation.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            return "const " + FuncLangValue.ReplaceGenericTypeParameters(annotation["const".Length..].Trim(), mapping);

        return FuncLangValue.ReplaceGenericTypeParameters(annotation, mapping);
    }

    /// <summary>
    /// 访问 SetStatement 节点
    /// </summary>
    public LangValueType VisitSetStatement(SetStatement node)
    {

        var result = node.Value.Accept(this);

        // 带剩余捕获的数组解构：[head, ..tail] <- 来源
        if (node.DestructuringPattern is { } destructuring)
            return ExecuteRestDestructuring(node, destructuring, result);

        // 弃元赋值：`_` 永远只是弃元，只求值、不创建也不覆盖任何绑定。
        if (node.Id is LangId { IdName: "_" })
        {
            return new VoidLangValue();
        }

        var tuplePattern = node.LeftExpression switch
        {
            TupleLiteralExpression syntax => syntax.Elements,
            TupleLangValue legacy => (IReadOnlyList<LangExpression>)legacy.Elements,
            _ => null
        };
        if (tuplePattern is not null)
        {
            // 先按模式递归取齐并校验所有元素，再统一写回：长度不足时目标保持原值。
            var pending = new List<(LangId Id, LangValueType Value)>();
            void Collect(IReadOnlyList<LangExpression> pattern, LangValueType value)
            {
                var staged = RestDestructuringRuntime.StageTupleFixed(value, pattern.Count, node);
                for (var i = 0; i < pattern.Count; i++)
                {
                    switch (pattern[i])
                    {
                        case LangId id:
                            if (id.IdName == "_")
                            {
                                break; // 弃元：跳过绑定，元素访问仍执行
                            }

                            pending.Add((id, (LangValueType)staged[i]!));
                            break;
                        case TupleLiteralExpression nested:
                            Collect(nested.Elements, (LangValueType)staged[i]!);
                            break;
                        case TupleLangValue nested:
                            Collect(nested.Elements, (LangValueType)staged[i]!);
                            break;
                        default:
                            throw new InvalidOperationError(node, "元组解构赋值只支持变量名和嵌套元组");
                    }
                }
            }

            Collect(tuplePattern, result);
            foreach (var (id, value) in pending)
            {
                manager.Set(id, value);
            }

            return new VoidLangValue();
        }

        // 检查是否为首次赋值
        if (node.Id is not null)
        {
            var isInitialAssignment = !manager.IsDefined(node.Id.IdName);

            // 泛型特化后函数体内局部变量注解里的类型参数要换成实际类型（T -> int），否则会拿未替换的注解校验实际值
            var declaredType = ResolveGenericAnnotation(node.Id.AssumptionType);

            // 如果有类型注解，进行类型检查
            if (!string.IsNullOrEmpty(declaredType))
            {
                // 注解为 dict 的空字面量 `{}` 按空字典解释（与 IL 的静态判定一致）。
                result = TypeChecker.CoerceEmptyCollectionLiteral(declaredType, node.Value, result);
                result = TypeChecker.ValidateVariableAssignment(declaredType, result, node, node.Id.IdName, isInitialAssignment);
            }
            else if (!isInitialAssignment)
            {
                // 没有类型注解但是修改已存在的变量，检查是否为 const 变量
                if (TypeChecker.IsConstVariable(node.Id.IdName))
                {
                    throw new TypeError(node, "any", TypeChecker.GetLangValueType(result),
                        $"不能修改 const 变量 '{node.Id.IdName}'");
                }
            }
        }

        // 处理嵌套索引访问赋值：array[0][0] <- value
        if (Runtime.LiteralCollectionRuntimeFactory.TryCreateNestedIndex(node.LeftExpression, out var nestedIndexAccess))
        {
            // 运行基础表达式，获取容器对象
            var baseResult = nestedIndexAccess.BaseExpression.Accept(this);

            // 获取嵌套索引值
            var nestedIndexValue = nestedIndexAccess.NestedIndex.Accept(this);

            // 检查基础结果是否支持索引访问
            if (baseResult is ILangList baseCollection)
            {
                baseCollection.Set(nestedIndexValue, result);
                return new VoidLangValue();
            }

            throw new InvalidOperationError(node, $"不支持的嵌套索引赋值类型: {baseResult.GetType().Name}");
        }

        // 处理成员访问赋值：node.name <- value, person.name <- value
        if (node.LeftExpression is Operation operation)
        {
            // 处理数组解构赋值：[a, b] <- [1, 2]
            if (operation is { Left: LangId { IdName: "array_destruct" }, Opera: LangTokenType.LeftBracket })
            {
                // 从字符串中解析解构的标识符列表
                var identifiersStr = operation.Right?.ToString() ??
                                     throw new InvalidOperationError(node, "数组解构赋值需要有效的标识符列表");

                // 解析标识符列表字符串，格式："a,b,null"
                var identStrs = identifiersStr.Split(',');

                // 先把元素全部取齐再写回：长度不足时抛语言错误，任何目标都保持原值。
                var staged = RestDestructuringRuntime.StageArrayFixed(result, identStrs.Length, node);

                for (var i = 0; i < identStrs.Length; i++)
                {
                    var identStr = identStrs[i].Trim();
                    // "null" 是空槽/弃元占位，跳过绑定
                    if (identStr is "null" or "" or "_") continue;
                    manager.Set(new LangId(identStr), (LangValueType)staged[i]!);
                }

                return new VoidLangValue();
            }

            // 处理对象解构赋值：{name, age} <- person
            if (operation is { Left: LangId { IdName: "object_destruct" }, Opera: LangTokenType.LeftBrace })
            {
                // 从字符串中解析解构的属性列表
                var propertiesStr = operation.Right?.ToString() ??
                                    throw new InvalidOperationError(node, "对象解构赋值需要有效的属性列表");

                // 解析属性列表字符串，格式："name,age,id:userId"
                var propStrs = propertiesStr.Split(',');

                if (result is AnyLangValue { Metadata.IsRecord: true } recordValue)
                {
                    var stagedRecordTargets = new List<(string Name, LangValueType Value)>();
                    foreach (var propStr in propStrs)
                    {
                        var propStrTrimmed = propStr.Trim();
                        var parts = propStrTrimmed.Split(':');
                        var propName = parts[0].Trim();
                        var aliasName = parts.Length > 1 ? parts[1].Trim() : propName;
                        if (!RecordRuntime.TryGetRecordField(recordValue, propName, out var recordFieldValue))
                            throw new NameError(node, propName);
                        if (aliasName != "_")
                            stagedRecordTargets.Add((aliasName, (LangValueType)recordFieldValue!));
                    }

                    foreach (var (aliasName, recordFieldValue) in stagedRecordTargets)
                        manager.Set(new LangId(aliasName), recordFieldValue);
                    return new VoidLangValue();
                }

                // 获取右侧对象值
                if (result is not AnyLangValue objectValue)
                {
                    throw new TypeError(node, "对象解构赋值右侧必须是对象类型");
                }

                // 执行解构赋值
                foreach (var propStr in propStrs)
                {
                    var propStrTrimmed = propStr.Trim();
                    if (propStrTrimmed.Contains(":"))
                    {
                        // 处理带别名的对象解构：name: newName
                        var parts = propStrTrimmed.Split(':');
                        var propName = parts[0].Trim();
                        var aliasName = parts[1].Trim();

                        // 获取属性值
                        if (objectValue.InstanceData.TryGetValue(propName, out var propValue))
                        {
                            // 弃元：显式别名目标为 `_` 时跳过绑定
                            if (aliasName == "_") continue;
                            // 执行赋值
                            manager.Set(new LangId(aliasName), propValue);
                        }
                        else
                        {
                            throw new NameError(node, propName);
                        }
                    }
                    else
                    {
                        // 处理基本对象解构：name
                        var propName = propStrTrimmed;

                        // 获取属性值
                        if (objectValue.InstanceData.TryGetValue(propName, out var propValue))
                        {
                            // 执行赋值
                            manager.Set(new LangId(propName), propValue);
                        }
                        else
                        {
                            throw new NameError(node, propName);
                        }
                    }
                }

                return new VoidLangValue();
            }

            // 检查是否是 DOT 操作（成员访问或嵌套索引）
            if (operation.Opera == LangTokenType.Dot)
            {
                // 首先检查是否是嵌套索引赋值：matrix[0][1] <- value
                // 左侧应该是LangListItem（第一层索引），右侧应该是索引表达式
                if (operation.Right is { } finalIndex && Runtime.LiteralCollectionRuntimeFactory.TryCreateIndex(operation.Left, out var outerListItem))
                {
                    // 获取外层索引的值：matrix[0] 返回内层数组
                    var outerCollectionValue = manager.GetValue(outerListItem.ListId);
                    var outerIndexValue = outerListItem.Key.Accept(this);

                    if (outerCollectionValue is ArrayLangValue outerArray)
                    {
                        // 获取内层数组
                        var innerArray = outerArray.Get(outerIndexValue as IntLangValue ??
                                                        throw new TypeError(node, "IntLangValue",
                                                            outerIndexValue.GetType().Name));

                        // 检查内层数组是否是ILangList类型
                        if (innerArray is ILangList innerListCollection)
                        {
                            // 获取最终索引
                            var finalIndexValue = finalIndex.Accept(this);

                            // 设置内层数组的元素
                            innerListCollection.Set(finalIndexValue, result);
                            return new VoidLangValue();
                        }
                    }
                    else if (outerCollectionValue is ListLangValue outerList)
                    {
                        // 获取内层数组
                        var innerArray = outerList.Get(outerIndexValue as IntLangValue ??
                                                       throw new TypeError(node, "IntLangValue",
                                                           outerIndexValue.GetType().Name));

                        // 检查内层数组是否是ILangList类型
                        if (innerArray is ILangList innerListCollection)
                        {
                            // 获取最终索引
                            var finalIndexValue = finalIndex.Accept(this);

                            // 设置内层数组的元素
                            innerListCollection.Set(finalIndexValue, result);
                            return new VoidLangValue();
                        }
                    }
                }

                // 处理 ClassName.staticField <- value 形式的静态字段赋值
                if (operation is { Left: LangId className, Right: LangId staticMemberName })
                {
                    // 获取类类型
                    if (manager.GetAny(className) is TypeTemplate classType)
                    {
                        // 设置静态字段值
                        classType.SetStaticMember(staticMemberName.IdName, result, manager);
                        return new VoidLangValue();
                    }
                }

                // 处理泛型类体内 Counter<T>.count <- value 形式的静态字段赋值：
                // 静态存储由原始模板与全部特化共享，按类原名解析即可。
                if (operation is
                    {
                        Left: GenericInstanceExpression
                        {
                            BaseExpression: LangId genericClassName,
                            CallArguments: null
                        },
                        Right: LangId genericMemberName
                    })
                {
                    if (manager.GetAny(genericClassName) is TypeTemplate genericClassType)
                    {
                        genericClassType.SetStaticMember(genericMemberName.IdName, result, manager);
                        return new VoidLangValue();
                    }
                }

                // 处理 node.member <- value 形式的赋值
                if (operation is { Left: LangId { IdName: "this" }, Right: LangId memberName })
                {
                    // 查找当前实例 - 支持 V1 和 V2
                    var thisValue = manager.GetValue(new LangId("this"));

                    if (thisValue is AnyLangValue anyValue)
                    {
                        // V2 架构：直接使用 SetField
                        anyValue.SetField(memberName.IdName, result, manager);
                        return new VoidLangValue();
                    }

                    // 如果没有找到，可能是在init方法中，此时需要检查manager.IsFunc标志
                    if (manager.IsFunc)
                    {
                        // 在init方法中，当前实例应该是manager中的 node
                        if (thisValue is AnyLangValue anyValueInit)
                        {
                            // V2 架构
                            anyValueInit.SetField(memberName.IdName, result, manager);
                            return new VoidLangValue();
                        }

                        throw new NameError(node, "this");
                    }
                }
                // 处理普通对象成员访问：person.name <- value
                else if (operation is { Left: { } leftExpr, Right: LangId memberNameObj })
                {
                    // 获取左侧对象的值
                    var leftValue = leftExpr.Accept(this);
                    if (leftValue is AnyLangValue anyObjV2)
                    {
                        anyObjV2.SetField(memberNameObj.IdName, result, manager);
                        return new VoidLangValue();
                    }
                    // super.field <- value：与 super.field 读取同口径，先判父类存在（批次 47）。
                    if (leftValue is SuperProxy superProxy)
                    {
                        superProxy.SetParentMember(memberNameObj.IdName, result, manager);
                        return new VoidLangValue();
                    }
                    // null 接收者的成员写入必须是错误；静默成功会掩盖空引用（R08）。
                    if (leftValue is NullLangValue)
                    {
                        throw new NullReferenceError(node, memberNameObj.IdName);
                    }
                    // 错误对象的成员只读：赋值一律按语言 ATTRIBUTE_ERROR 拒绝，
                    // 与 VM/IL 的成员写入口径一致；Data 字典内容仍可正常修改。
                    if (leftValue is ErrorLangValue errorValueObj)
                    {
                        throw new AttributeError(memberNameObj.Position, memberNameObj.IdName,
                            errorValueObj.Body.TypeName);
                    }
                    // 处理内置类型（ThreadLangValue 等）的属性设置
                    else if (leftValue is ThreadLangValue threadValue)
                    {
                        switch (memberNameObj.IdName)
                        {
                            case "IsBackground":
                                if (result is BoolLangValue boolValue)
                                {
                                    threadValue.IsBackground = boolValue.Value;
                                    return new VoidLangValue();
                                }

                                throw new TypeError(node, "bool", result.TypeToString());
                            case "Name":
                                if (result is StringLangValue stringValue)
                                {
                                    threadValue.Name = stringValue.Value;
                                    return new VoidLangValue();
                                }

                                throw new TypeError(node, "string", result.TypeToString());
                            case "Priority":
                                if (result is IntLangValue intValue)
                                {
                                    threadValue.Priority = intValue.Value;
                                    return new VoidLangValue();
                                }

                                throw new TypeError(node, "int", result.TypeToString());
                            default:
                                throw new AttributeError(leftValue, memberNameObj.IdName, "Thread");
                        }
                    }
                }
            }
        }
        // 处理切片赋值：array[start:end] <- values
        else if (node.LeftExpression is SliceExpression or SliceLangValue)
        {
            var sliceValue = node.LeftExpression is SliceExpression syntax
                ? Runtime.LiteralCollectionRuntimeFactory.CreateSlice(syntax)
                : (SliceLangValue)node.LeftExpression;
            return ApplySliceAssignment(node, sliceValue.Id.Accept(this), sliceValue.Start, sliceValue.End,
                sliceValue.Step, result);
        }
        // 处理嵌套切片赋值：matrix[0][start:end] <- values
        else if (node.LeftExpression is NestedSliceExpression nestedSlice)
        {
            return ApplySliceAssignment(node, nestedSlice.Target.Accept(this), nestedSlice.Start, nestedSlice.End,
                nestedSlice.Step, result);
        }
        // 处理索引访问赋值：array[index] <- value, list[index] <- value, dict[key] <- value
        else if (Runtime.LiteralCollectionRuntimeFactory.TryCreateIndex(node.LeftExpression, out var listItem))
        {
            // 获取集合对象
            var collectionValue = manager.GetValue(listItem.ListId);

            // 元组不可变：与 IL（编译期）/VM（运行期）统一为 TYPE_ERROR。
            if (collectionValue is TupleLangValue)
            {
                throw new TypeError(node, "无法对类型 Tuple 执行索引赋值");
            }

            // 获取索引或键
            var indexValue = listItem.Key.Accept(this);

            // 检查是否是 AnyLangValue（类实例）且定义了 _setitem 方法
            if (collectionValue is AnyLangValue anyValue)
            {
                var setitemMethods = anyValue.Metadata.MethodTable.LookupMethod("_setitem");
                if (setitemMethods is not null && setitemMethods.Count > 0)
                {
                    // 创建一个 Instance 表达式来调用 _setitem 方法
                    var setitemCall = new Instance(
                        new LangId("_setitem"),
                        [indexValue, result],
                        [],
                        node.Position
                    );

                    // 通过 Dot 操作调用方法
                    anyValue.Dot(setitemCall, manager);
                    return new VoidLangValue();
                }

                throw new InvalidOperationError(node, $"类型 '{anyValue.ClassId.IdName}' 不支持索引赋值（未定义 _setitem 方法）");
            }

            // 检查集合是否是ILangList类型，如果是则调用其Set方法
            if (collectionValue is ILangList listCollection)
            {
                listCollection.Set(indexValue, result);
                return new VoidLangValue();
            }
        }

        // 处理普通变量赋值：name <- value
        if (node.Id is not null && !string.IsNullOrEmpty(node.Id.IdName))
        {
            // 方法体内按名直写字段：先按字段注解校验再写入执行作用域，
            // 否则错误要等到方法结束同步字段时才抛出，包住该赋值的 try/catch 捕获不到（G1）。
            // 只有当该名字最近的绑定恰好落在字段克隆帧时才校验：
            // 方法形参、内层 lambda/嵌套函数的形参或局部遮蔽字段时跳过。
            if (manager.IsDefined("this") &&
                manager.GetValue(new LangId("this")) is AnyLangValue thisInstance &&
                manager.ParameterShadowedFields?.Contains(node.Id.IdName) != true &&
                manager.FieldBindingScopeDepth >= 0 &&
                manager.GetBindingScopeDepth(node.Id.IdName) == manager.FieldBindingScopeDepth)
            {
                thisInstance.ValidateDirectFieldWrite(node.Id.IdName, result, node.Position);
            }

            manager.Set(node.Id, result);
        }
    
    
        return new VoidLangValue();
    }

    /// <summary>
    /// 对已求值的集合执行切片赋值，供直接切片与嵌套切片共用。
    /// 区间语义（负索引、裁剪、start&gt;end 交换）由 <see cref="ILangList.SetSlice"/> 负责。
    /// </summary>
    private LangValueType ApplySliceAssignment(SetStatement node, LangValueType collectionValue,
        LangExpression? startExpr, LangExpression? endExpr, LangExpression? stepExpr, LangValueType result)
    {
        if (collectionValue is not ILangList listCollection)
        {
            throw new InvalidOperationError(node,
                $"类型 '{collectionValue.GetType().Name}' 不支持切片赋值操作");
        }

        var length = listCollection.GetLength();
        var start1 = startExpr?.Accept(new InterpreterVisitor(manager));
        var end1 = endExpr?.Accept(new InterpreterVisitor(manager));
        var step1 = stepExpr?.Accept(new InterpreterVisitor(manager));

        var stepValue = step1?.GetValue<int>() ?? 1;

        if (stepValue == 0)
            throw new InvalidOperationError(node, "切片步长不能为0");

        if (stepValue != 1)
        {
            throw new InvalidOperationError(node,
                "切片赋值不支持步长参数。如果需要使用步长，请使用循环逐个赋值");
        }

        var startValue = start1?.GetValue<int>() ?? 0;
        var endValue = end1?.GetValue<int>() ?? length;

        IEnumerable<LangValueType> valuesList;
        if (result is ILangList resultList)
        {
            valuesList = resultList.GetItems();
        }
        else
        {
            throw new TypeError(node, "ILangList", result.GetType().Name,
                "切片赋值的右侧必须是列表、数组或其他可迭代类型");
        }

        listCollection.SetSlice(startValue, endValue, valuesList);
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 DelStatement 节点
    /// </summary>
    public LangValueType VisitDelStatement(DelStatement node)
    {
        manager.DeleteVariable(node.Id);
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 ReturnStatement 节点
    /// </summary>
    public LangValueType VisitReturnStatement(ReturnStatement node)
    {

        var result = node.Expression.Accept(this);

        // 如果当前函数有返回类型注解，进行类型检查和转换
        if (!string.IsNullOrEmpty(manager.CurrentFunctionReturnType))
        {
            var functionName = "anonymous";
            if (manager.GetValue(new LangId("this")) is AnyLangValue anyValue)
            {
                functionName = anyValue.ClassId.IdName;
            }
            // 使用新的带转换的验证方法，传递泛型类型参数映射
            result = TypeChecker.ValidateAndConvertReturnType(
                manager.CurrentFunctionReturnType,
                result,
                node,
                functionName,
                manager.CurrentFunctionTypeArgumentMapping);
        }

        manager.Result = result;
        manager.IsReturn = true;

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 ThrowStatement 节点
    /// </summary>
    public LangValueType VisitThrowStatement(ThrowStatement node)
    {
        if (node.IsBare)
        {
            throw LangErrorRuntime.CreateRethrowException(node.Position);
        }

        var value = node.Expression!.Accept(this);
        LangValueType? cause = null;
        if (node.HasExplicitCause)
        {
            cause = node.CauseExpression!.Accept(this);
        }

        throw LangErrorRuntime.CreateLanguageThrowException(value, node.Position, cause,
            node.HasExplicitCause);
    }

    /// <summary>
    /// 访问 FuncInit 节点
    /// </summary>
    public LangValueType VisitFuncInit(FuncInit node)
    {

        // 验证 params 参数的合法性
        node.ValidateParamsParameter();

        // 检查函数是否已存在（只有当函数名、参数数量、参数类型和返回类型都相同时才视为重复）
        // 但对于来自不同模块的函数，允许重复（它们可能通过别名导入）
        // 在函数内部定义的函数（嵌套函数）不检查重复，因为每次调用外层函数都会重新定义
        var funcValue = node.GetFuncValue();
        var funcId = funcValue.Id;
        if (funcId is not null && !manager.IsFunc)
        {
            var existingFunc = manager.ImportInfos.FirstOrDefault(info =>
                info is FuncLangValue func &&
                func.Id?.IdName == funcId.IdName &&
                func.Ids?.Count == funcValue.Ids?.Count &&
                func.Ids?.Zip(funcValue.Ids!, (a, b) => a.AssumptionType == b.AssumptionType).All(x => x) == true &&
                func.Id?.AssumptionType == funcId.AssumptionType);

            // 只有当存在完全相同的函数，并且正在导入栈为空时（即在主文件中重复定义），才报错
            // 如果导入栈不为空，说明是在导入的模块中定义函数，允许不同模块的同名函数共存
            if (existingFunc is not null && manager.ImportStack.Count == 0)
            {
                // 同一声明节点被重复执行（例如对同一棵 AST 热重跑）：注册结果已经存在，
                // 跳过重注册即可，不算重复定义。
                if (existingFunc is FuncLangValue existingFuncValue
                    && ReferenceEquals(existingFuncValue.BlockStatement, funcValue.BlockStatement))
                {
                    return new VoidLangValue();
                }

                throw new DuplicateNameError(node, funcId.IdName, "函数");
            }
        }

        // 不立即应用装饰器，而是保留装饰器信息
        // 装饰器将在函数第一次被调用时应用（延迟应用）
        // 这样可以确保装饰器可以访问全局变量
        var finalFunc = funcValue;

        // 如果函数还没有捕获作用域，并且当前在模块导入上下文中（ImportStack不为空），
        // 则捕获当前作用域，以便函数能访问模块中导入的符号
        if (finalFunc.GetCapturedScope() is null && manager.ImportStack.Count > 0)
        {
            // 创建带有捕获作用域的函数副本
            finalFunc = new FuncLangValue(
                finalFunc.Id,
                finalFunc.Ids ?? [],
                finalFunc.BlockStatement,
                finalFunc.GenericParameters,
                finalFunc.Position,
                finalFunc.Id is null) // IsLambda
            {
                CapturedScope = manager.Clone(),
                DocComment = finalFunc.DocComment,
                Decorators = finalFunc.Decorators,
                TypeArgumentMapping = finalFunc.TypeArgumentMapping,
                Contract = finalFunc.Contract,
                OwnerContract = finalFunc.OwnerContract,
                ContractSyntax = finalFunc.ContractSyntax
            };
        }

        // 嵌套具名函数与 lambda 一样需要捕获定义时的外层作用域：
        // 逃逸后经委托调用仍能读写外层局部变量；外层帧存活时直接在其上执行，写回对外层可见。
        if (manager.IsFunc && finalFunc.Id is not null && finalFunc.GetCapturedScope() is null
            && !finalFunc.ContainsYieldStatement(finalFunc.BlockStatement))
        {
            var canUseHomeFrame = manager.ScopeTokens.Count == manager.Scopes.Count;
            finalFunc = new FuncLangValue(
                finalFunc.Id,
                finalFunc.Ids ?? [],
                finalFunc.BlockStatement,
                finalFunc.GenericParameters,
                finalFunc.Position,
                finalFunc.Id is null)
            {
                CapturedScope = manager.Clone(),
                CapturedHomeManager = canUseHomeFrame ? manager : null,
                CapturedHomeTokens = canUseHomeFrame ? manager.ScopeTokens.ToArray() : null,
                CapturedHomeThreadId = Environment.CurrentManagedThreadId,
                CapturedFrame = canUseHomeFrame && manager.Scopes.Count > 1 ? manager.CaptureFrame() : null,
                DocComment = finalFunc.DocComment,
                Decorators = finalFunc.Decorators,
                TypeArgumentMapping = finalFunc.TypeArgumentMapping,
                Contract = finalFunc.Contract,
                OwnerContract = finalFunc.OwnerContract,
                ContractSyntax = finalFunc.ContractSyntax
            };
        }

        // 注册函数
        // 在函数内部定义的嵌套函数：添加到当前作用域（函数返回时自动清理）
        // 在顶层定义的函数：添加到 ImportInfosList（全局可见）
        if (manager.IsFunc && finalFunc.Id is not null)
        {
            manager.SetLocal(finalFunc.Id, finalFunc);
        }
        else
        {
            // 顶层具名函数记录定义环境：调用时只从全局帧派生作用域，
            // 不把调用者的局部变量带进函数体（与 IL/VM 的词法绑定一致）。
            if (finalFunc.Id is not null && finalFunc.GetCapturedScope() is null && finalFunc.DeclaringManager is null)
            {
                finalFunc = new FuncLangValue(
                    finalFunc.Id,
                    finalFunc.Ids ?? [],
                    finalFunc.BlockStatement,
                    finalFunc.GenericParameters,
                    finalFunc.Position,
                    finalFunc.IsLambda)
                {
                    DeclaringManager = manager,
                    DocComment = finalFunc.DocComment,
                    Decorators = finalFunc.Decorators,
                    TypeArgumentMapping = finalFunc.TypeArgumentMapping,
                    CachedDefaultValues = finalFunc.CachedDefaultValues,
                    Contract = finalFunc.Contract,
                    OwnerContract = finalFunc.OwnerContract,
                    ContractSyntax = finalFunc.ContractSyntax
                };
            }

            manager.AddClassAndFunc(finalFunc);
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 AsyncFuncInit 节点
    /// </summary>
    public LangValueType VisitAsyncFuncInit(AsyncFuncInit node)
    {

        // 检查函数重复声明
        var asyncFuncValue = node.GetAsyncFuncValue();
        var asyncFuncId = asyncFuncValue.Id;
        if (asyncFuncId is not null)
        {
            var existingFunc = manager.ImportInfos.FirstOrDefault(info =>
                info is AsyncFuncLangValue func &&
                func.Id?.IdName == asyncFuncId.IdName &&
                func.Ids?.Count == asyncFuncValue.Ids?.Count);

            if (existingFunc is not null)
            {
                // 与同步函数一致：同一声明节点被重复执行时按幂等处理。
                if (existingFunc is AsyncFuncLangValue existingAsyncFunc
                    && ReferenceEquals(existingAsyncFunc.BlockStatement, asyncFuncValue.BlockStatement))
                {
                    return new VoidLangValue();
                }

                throw new DuplicateNameError(
                    node,
                    asyncFuncId.IdName,
                    "异步函数"
                );
            }
        }

        // 应用装饰器（如果有）
        var originalAsyncFunc = asyncFuncValue;
        var finalFunc = AsyncFuncInitRuntimeExtensions.ApplyDecorators(originalAsyncFunc, manager);

        // 装饰器返回的异步 Lambda 没有函数名，需要重新绑定原函数名并保留其闭包作用域
        if (originalAsyncFunc.Id is not null && finalFunc.Id?.IdName != originalAsyncFunc.Id.IdName)
        {
            finalFunc = new AsyncFuncLangValue(
                originalAsyncFunc.Id,
                finalFunc.Ids,
                finalFunc.BlockStatement,
                finalFunc.Position)
            {
                CapturedScope = finalFunc.CapturedScope,
                Decorators = originalAsyncFunc.Decorators,
                DocComment = originalAsyncFunc.DocComment
            };
        }

        // 添加到导入信息列表
        manager.AddClassAndFunc(finalFunc);

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 ClassInit 节点
    /// </summary>
    public LangValueType VisitClassInit(ClassInit node)
    {
        var template = ResolveClassTemplateForInterpreter(node);

        // 在声明处捕获直接父类模板：隔离模块导入后宿主作用域不一定能看到
        // 模块内部导入的父类，后续继承链与 super 仍应解析到声明处的父类。
        if (!string.IsNullOrEmpty(template.ParentClassName) && template.DirectParentTemplate is null &&
            manager.ResolveTypeTemplate(template.ParentClassName) is TypeTemplate resolvedParent)
        {
            template.DirectParentTemplate = resolvedParent;
        }

        // 注册类型到类型注解系统（使用已完成冒号分类的模板）
        template.RegisterTypeToTypeSystem();

        // 首先注册所有嵌套类
        RegisterNestedClassesFromTemplate(template);

        // 检查类是否已存在
        var existingClass = manager.GetAny(new LangId(template.ClassName));

        if (existingClass is not null)
        {
            throw new DuplicateNameError(node, template.ClassName, "类");
        }

        RegisterBusinessErrorClass(template);

        // 立即将类添加到ImportInfos中，以便在类定义内部访问
        manager.AddClassAndFunc(template);

        // 注册类型到全局反射注册表（用于反射功能）
        TypeTemplate.RegisterType(template.ClassName, template);

        return new VoidLangValue();
    }

    private TypeTemplate ResolveClassTemplateForInterpreter(ClassInit node)
    {
        if (!ClassSyntaxRuntimeFactory.ContainsColonInheritance(node.Syntax))
        {
            return node.GetTypeTemplate();
        }

        var classified = ClassInheritanceClassifier.Classify(
            node.Syntax,
            ResolveInheritableSymbolForInterpreter);

        return ClassSyntaxRuntimeFactory.CreateResolved(
            node.Syntax,
            classified,
            ResolveClassTemplateForInterpreter);
    }

    private ResolvedInheritableSymbol ResolveInheritableSymbolForInterpreter(string name)
    {
        if (ClassInheritanceClassifier.IsBuiltinNonInheritableName(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
        }

        if (manager.ResolveTypeTemplate(name) is TypeTemplate existingTemplate)
        {
            var kind = existingTemplate.IsInterface
                ? InheritableSymbolKind.Interface
                : existingTemplate.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                existingTemplate.ClassName,
                existingTemplate.IsGeneric,
                existingTemplate.GenericParameters?.Count ?? 0);
        }

        if (manager.TryGetPendingClassSyntax(name, out var pendingSyntax) && pendingSyntax is not null)
        {
            var kind = pendingSyntax.IsInterface
                ? InheritableSymbolKind.Interface
                : pendingSyntax.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                pendingSyntax.ClassName,
                pendingSyntax.GenericParameters is { Count: > 0 },
                pendingSyntax.GenericParameters?.Count ?? 0);
        }

        if (manager.GetValue(new LangId(name)) is not null)
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
        }

        if (LangErrorTypes.IsSubclassable(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.Class, name);
        }

        return new ResolvedInheritableSymbol(InheritableSymbolKind.Unknown, name);
    }

    private void RegisterBusinessErrorClass(TypeTemplate template)
    {
        if (template.IsMixin || template.IsInterface)
            return;

        var parentName = template.ParentClassName;
        if (string.IsNullOrWhiteSpace(parentName))
            return;

        BusinessErrorInfo? parentInfo = null;
        if (manager.ResolveTypeTemplate(parentName) is TypeTemplate parentTemplate)
        {
            if (!BusinessErrorRuntime.TryGetInfo(parentTemplate, out parentInfo))
                return;
        }
        else if (!LangErrorTypes.IsSubclassable(parentName) ||
                 manager.GetValue(new LangId(parentName)) is not null)
        {
            return;
        }

        var members = new List<(string Name, SourcePosition Position)>();
        foreach (var (memberId, _) in template.Variates)
            members.Add((memberId.IdName, memberId.Position.Line > 0 ? memberId.Position : template.Position));
        foreach (var (memberId, _) in template.StaticVariates)
            members.Add((memberId.IdName, memberId.Position.Line > 0 ? memberId.Position : template.Position));
        BusinessErrorRuntime.ValidateReservedMembers(template.ClassName, members);

        var hasExplicitInit = false;
        var initPosition = template.Position;
        foreach (var (memberId, memberExpr) in template.Variates)
        {
            if (memberId.IdName == "init")
            {
                hasExplicitInit = true;
                initPosition = memberId.Position.Line > 0 ? memberId.Position : template.Position;
                _ = memberExpr;
                break;
            }
        }

        BusinessErrorRuntime.Register(
            template.ClassName,
            template,
            parentName,
            hasExplicitInit,
            initPosition,
            name => manager.ResolveTypeTemplate(name) is TypeTemplate parent &&
                BusinessErrorRuntime.TryGetInfo(parent, out var info)
                ? info
                : null,
            name => manager.ResolveTypeTemplate(name) is not null || manager.GetValue(new LangId(name)) is not null);
    }

    private void RegisterNestedClassesFromTemplate(TypeTemplate template)
    {
        foreach (var (_, memberExpr) in template.Variates)
        {
            if (memberExpr is TypeTemplate nestedTemplate)
            {
                nestedTemplate.RegisterTypeToTypeSystem();
                RegisterNestedClassesFromTemplate(nestedTemplate);
                manager.AddClassAndFunc(nestedTemplate);
            }
        }

        foreach (var (_, memberExpr) in template.StaticVariates)
        {
            if (memberExpr is TypeTemplate nestedTemplate)
            {
                nestedTemplate.RegisterTypeToTypeSystem();
                RegisterNestedClassesFromTemplate(nestedTemplate);
                manager.AddClassAndFunc(nestedTemplate);
            }
        }
    }

    /// <summary>
    /// 访问 SwitchStatement 节点
    /// </summary>
    public LangValueType VisitSwitchStatement(SwitchStatement node)
    {

        var switchValue = node.SwitchExpression.Accept(this);

        foreach (var oldCase in node.SwitchCaseList)
        {
            var caseValue = oldCase.Expression.Accept(this);
            bool isMatch;

            // 处理范围匹配：如果 caseValue 是数组，检查 switchValue 是否在数组中
            if (caseValue is ArrayLangValue arrayValue)
            {
                isMatch = arrayValue.GetItems().Any(item => switchValue.Equal(item));
            }
            // 普通相等匹配
            else
            {
                isMatch = switchValue.Equal(caseValue);
            }

            if (isMatch)
            {
                oldCase.BlockStatement.Accept(this);

                // 如果case块中执行了return语句，直接返回
                if (manager.IsReturn)
                {
                    return new VoidLangValue();
                }

                // 如果case块中执行了break，保留break标志（让它能够跳出外层循环）
                if (manager.ControlFlowManager.BreakFlag)
                {
                    return new VoidLangValue();
                }

                // 如果case块中执行了continue，保留continue标志（让外层循环处理）
                if (manager.ControlFlowManager.ContinueFlag)
                {
                }

                return new VoidLangValue();
            }
        }

        node.DefaultBlockStatement?.Accept(this);

        // default块中的break和continue保持原样，不需要特殊处理
        // break和continue标志会被保留，让外层循环处理
    
    
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 CaseStatement 节点
    /// </summary>
    public LangValueType VisitCaseStatement(CaseStatement node)
    {
        node.BlockStatement.Accept(this);
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 TryStatement 节点
    /// </summary>
    public LangValueType VisitTryStatement(TryStatement node)
    {

        // 检查是否在生成器上下文中
        if (manager.GeneratorContext is not null)
        {
            node.RunWithGeneratorContext(manager);
        }
        else
        {
            node.RunStandard(manager);
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 YieldStatement 节点
    /// </summary>
    public LangValueType VisitYieldStatement(YieldStatement node)
    {

        // 计算yield表达式的值
        var yieldValue = node.YieldExpression.Accept(this);

        // 通过生成器上下文设置yield值和标志
        var genContext = manager.GeneratorContext;
        if (genContext is not null)
        {
            genContext.CurrentValue = yieldValue;
            genContext.HasYielded = true;

            // 保存当前执行路径与活跃异常处理器，以便下次从这里恢复
            genContext.ExecutionPath = genContext.GetCurrentPath() + "/yield";
            genContext.ErrorHandlerSnapshot = LangErrorRuntime.CaptureHandlerSnapshot();
        }
        else
        {
            // 如果在非生成器上下文中使用yield，设置全局标志（用于兼容旧代码）
            manager.Result = yieldValue;
            manager.IsYield = true;
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 ImportStatement 节点
    /// </summary>
    public LangValueType VisitImportStatement(ImportStatement node)
    {

        var moduleName = node.ImportString;

        // 动态导入处理
        if (node.IsDynamicImport)
        {
            node.HandleDynamicImport(manager);
            return new VoidLangValue();
        }

        // 懒导入处理
        if (node.IsLazy)
        {
            node.HandleLazyImport(manager);
            return new VoidLangValue();
        }

        var symbolAliases = node.Specifiers
            .Where(item => item.Name != item.Alias)
            .ToDictionary(item => item.Name, item => item.Alias);

        var options = new ImportOptions
        {
            IsFromClause = node.FromClause,
            ModuleAlias = node.ModuleAlias,
            ImportSpecifiers = node.Specifiers.Select(item => item.Name).ToList(),
            SymbolAliases = symbolAliases.Count > 0 ? symbolAliases : null,
            IsLazy = node.IsLazy,
            IsSelective = node.IsSelective
        };

        var result = ImportStatementRuntimeExtensions.ModuleService.ImportModule(moduleName, manager, options);

        if (!result.IsSuccess)
        {
            if (result.Error is not null)
            {
                throw result.Error;
            }

            // 使用 ModuleResolutionResult 提供详细错误信息
            if (result.ResolutionResult is not null)
            {
                throw new ImportError(node, moduleName, result.ResolutionResult);
            }

            throw new ImportError(node, moduleName, "模块导入失败");
        }
    
    
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 NativeStatement 节点
    /// </summary>
    public LangValueType VisitNativeStatement(NativeStatement node)
    {

        // 使用 DllPathResolver 查找 DLL 路径
        string path;
        try
        {
            path = DllPathResolver.ResolveDllPath(
                node.DllName,
                null, // 不再使用 importPath
                manager.Path,
                manager.StandardLibraries);
        }
        catch (FileNotFoundException ex)
        {
            // 包装异常，添加源代码位置信息
            throw new ImportError(node.Position, $"导入原生库失败：\n{ex.Message}");
        }

        // 加载程序集并获取类型：默认加载上下文按规范路径复用，避免同类型出现两份程序集身份
        Assembly assembly;
        try
        {
            assembly = Old8Lang.Execution.NativeAssemblyLoader.Load(path);
        }
        catch (Exception ex)
        {
            throw new ImportError(node.Position, $"加载 DLL 文件失败：{path}\n错误：{ex.Message}");
        }

        var type = assembly.GetType($"{node.DllName}.{node.ClassName}");

        if (!string.IsNullOrEmpty(node.Name))
        {
            type = assembly.GetType($"{node.Name}.{node.ClassName}");
            if (type is null)
            {
                type = Type.GetType($"{node.Name}.{node.ClassName}");
                if (type is null)
                    throw new TypeError(node, $"找不到类型 {node.Name}.{node.ClassName}");
            }

            manager.AddClassAndFunc(new NativeStaticAny(node.ClassName, type));
            return new VoidLangValue();
        }

        if (!string.IsNullOrEmpty(node.MethodName))
        {
            var methodInfo = type?.GetMethod(node.MethodName);
            if (methodInfo is null) throw new InvalidOperationError(node, $"找不到方法 {node.MethodName} 在 {node.ClassName} 类中");
            if (string.IsNullOrEmpty(node.NativeName))
                node.NativeName = node.MethodName;
            var func = new FuncLangValue(node.NativeName, methodInfo, node.GetFuncValue());
            manager.AddClassAndFunc(func);
            return new VoidLangValue();
        }

        // 处理批量导入所有方法：native "DllName" ClassName *
        if (node.ImportAll)
        {
            var methods = type?.GetMethods(BindingFlags.Public | BindingFlags.Static);
            if (methods is null || methods.Length == 0)
            {
                throw new InvalidOperationError(node, $"类 {node.ClassName} 中没有找到公共静态方法");
            }

            foreach (var method in methods)
            {
                // 过滤掉 Object 基类的方法
                if (method.DeclaringType == typeof(object))
                    continue;

                var func = new FuncLangValue(method.Name, method);
                manager.AddClassAndFunc(func);
            }

            return new VoidLangValue();
        }

        // 处理选择性导入多个方法：native "DllName" ClassName { Method1, Method2 }
        if (node.MethodList is { Count: > 0 })
        {
            foreach (var methodName in node.MethodList)
            {
                var methodInfo = type?.GetMethod(methodName);
                if (methodInfo is null)
                {
                    throw new InvalidOperationError(node, $"找不到方法 {methodName} 在 {node.ClassName} 类中");
                }

                var func = new FuncLangValue(methodName, methodInfo);
                manager.AddClassAndFunc(func);
            }

            return new VoidLangValue();
        }

        // 处理类导入（支持别名）：native "DllName" ClassName 或 native "DllName" ClassName as Alias
        var registerName = !string.IsNullOrEmpty(node.ClassAlias) ? node.ClassAlias : node.ClassName;
        var nativeClass = new NativeAnyLangValue(node.DllName, node.ClassName, path, registerName);
        var importInfo = (ImportInfo)nativeClass.Accept(this);
        manager.AddClassAndFunc(importInfo);
    
    
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 AsyncForInStatement 节点
    /// </summary>
    public LangValueType VisitAsyncForInStatement(AsyncForInStatement node)
    {

        // 检查是否在生成器上下文中
        if (manager.GeneratorContext is not null)
        {
            node.RunWithGeneratorContext(manager);
        }
        else
        {
            node.RunStandard(manager);
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 DeferStatement 节点
    /// </summary>
    public LangValueType VisitDeferStatement(DeferStatement node)
    {

        // defer语句不立即执行，而是注册到defer栈中
        // 由函数执行器负责在函数返回前执行
        manager.RegisterDefer(node.Statement);

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 SelectStatement 节点
    /// </summary>
    public LangValueType VisitSelectStatement(SelectStatement node)
    {

        // 检查是否在生成器上下文中
        if (manager.GeneratorContext is not null)
        {
            node.RunWithGeneratorContext(manager);
        }
        else
        {
            node.RunStandard(manager);
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 EnumInit 节点
    /// </summary>
    public LangValueType VisitEnumInit(EnumInit node)
    {

        // 检查枚举是否已存在
        var existingEnum = manager.GetAny(new LangId(node.EnumName));
        if (existingEnum is not null)
        {
            throw new DuplicateNameError(node, node.EnumName, "枚举");
        }

        // 计算枚举成员的实际值
        var enumValues = new Dictionary<string, int>();
        int currentValue = 0;

        foreach (var (memberName, memberValueExpr) in node.Members)
        {
            if (memberValueExpr is not null)
            {
                // 有显式赋值，计算表达式的值
                var result = memberValueExpr.Accept(this);
                if (result is IntLangValue intValue)
                {
                    currentValue = intValue.Value;
                }
                else
                {
                    throw new SyntaxError(node.Position, $"枚举成员 '{memberName}' 的值必须是整数");
                }
            }

            // 检查成员名是否重复
            if (!enumValues.TryAdd(memberName, currentValue))
            {
                throw new DuplicateNameError(node, memberName, "枚举成员");
            }

            currentValue++; // 下一个未赋值的成员值自动递增
        }

        // 创建枚举模板并注册
        var enumTemplate = new EnumTemplate(node.EnumName, enumValues, node.Position);
        manager.AddClassAndFunc(enumTemplate);

        // 注册枚举类型到类型系统
        try
        {
            TypeChecker.RegisterEnumType(node.EnumName, enumValues.Keys.ToList());
        }
        catch
        {
            // 类型注册失败不影响枚举定义的正常执行
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 ExternStatement 节点
    /// </summary>
    public LangValueType VisitExternStatement(ExternStatement node)
    {

        // 使用工厂创建对应的提供者
        var provider = ExternProviderFactory.CreateProvider(node.ExternType);

        // 委托给提供者执行
        provider.LoadFunctions(node.DllName, node.Functions, node.DefaultCallingConvention, manager);

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 FileHeaderDirective 节点
    /// </summary>
    public LangValueType VisitFileHeaderDirective(FileHeaderDirective node)
    {
        // 文件头指令在解释器模式下不需要执行
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 UsingStatement 节点
    /// </summary>
    public LangValueType VisitUsingStatement(UsingStatement node)
    {

        // 检查是否在生成器上下文中
        if (manager.GeneratorContext is not null)
        {
            node.RunWithGeneratorContext(manager);
        }
        else
        {
            node.RunStandard(manager);
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 FuncRunStatement 节点（表达式语句）
    /// </summary>
    public LangValueType VisitFuncRunStatement(FuncRunStatement node)
    {
        // 迁移自 FuncRunStatement.Run()
        node.Expression?.Accept(this);
        return new VoidLangValue();
    }

    /// <summary>
    /// 执行带剩余捕获的数组解构：先校验长度并暂存元素与 tail，再从左到右写入目标。
    /// </summary>
    private LangValueType ExecuteRestDestructuring(SetStatement node, ArrayDestructuringPattern pattern,
        LangValueType value)
    {
        var items = value switch
        {
            ListLangValue list => list.Values.ToList(),
            ArrayLangValue array => array.RunResult.ToList(),
            _ => throw new TypeError(node, "数组解构赋值右侧必须是数组或列表类型")
        };

        var fixedCount = pattern.Targets.Count;
        if (items.Count < fixedCount)
        {
            throw new InvalidOperationError(node,
                $"数组解构赋值元素不足：需要至少 {fixedCount} 个，实际 {items.Count} 个");
        }

        ListLangValue? tail = null;
        if (!pattern.Rest.IsDiscard)
            tail = new ListLangValue(items.Skip(fixedCount).ToList());

        for (var i = 0; i < fixedCount; i++)
        {
            var target = pattern.Targets[i];
            if (target.IsDiscard)
                continue;
            manager.Set(new LangId(target.Name), items[i]);
        }

        if (tail is not null)
            manager.Set(new LangId(pattern.Rest.Name), tail);

        return new VoidLangValue();
    }
}
