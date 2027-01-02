using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.AST.Visitor;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 异步函数值类型
/// 表示一个异步函数，可以被调用并返回 TaskLangValue
/// </summary>
public class AsyncFuncLangValue : ImportInfo
{
    public readonly LangId? Id;
    public readonly List<LangId>? Ids;
    internal readonly BlockStatement BlockStatement;

    // 闭包环境：捕获的作用域
    public VariateManager? CapturedScope { get; internal init; }

    /// <summary>
    /// 获取捕获的作用域（用于模块导入等场景）
    /// </summary>
    internal VariateManager? GetCapturedScope() => CapturedScope;

    // 默认参数值缓存
    internal Dictionary<int, LangValueType>? CachedDefaultValues { get; set; }

    /// <summary>
    /// 异步函数形参中的 `_` 一律是弃元：不建立绑定、不可读取。
    /// </summary>
    internal bool UsesDiscardLambdaParameters =>
        Ids is { Count: >= 1 } && Ids.Any(id => id.IdName == "_");

    /// <summary>
    /// 指定位置的参数是否为异步函数的弃元参数。
    /// </summary>
    internal bool IsDiscardLambdaParameter(int index) =>
        UsesDiscardLambdaParameters && Ids![index].IdName == "_";

    /// <summary>
    /// 文档注释内容
    /// 存储通过 /// 语法编写的异步函数文档注释（结构化）
    /// </summary>
    public DocCommentInfo? DocComment { get; set; }

    /// <summary>
    /// 装饰器列表
    /// 存储应用于此异步函数的装饰器（从上到下的顺序）
    /// </summary>
    public List<FunctionDecorator>? Decorators { get; set; }

    /// <summary>
    /// 构造函数
    /// </summary>
    public AsyncFuncLangValue(
        LangId? id,
        List<LangId>? ids,
        BlockStatement blockStatement,
        SourcePosition position = default)
        : base(position)
    {
        Id = id;
        Ids = ids;
        BlockStatement = blockStatement;
    }

    /// <summary>接口中只有签名、没有实现体的异步方法声明。</summary>
    public bool IsDeclarationOnly { get; init; }

    /// <summary>
    /// 创建只替换装饰器列表的异步函数副本，不修改按语法节点缓存的原始函数值。
    /// </summary>
    internal AsyncFuncLangValue WithDecorators(List<FunctionDecorator>? decorators) =>
        new(Id, Ids, BlockStatement, Position)
        {
            CapturedScope = CapturedScope,
            CachedDefaultValues = CachedDefaultValues,
            DocComment = DocComment,
            Decorators = decorators,
            IsDeclarationOnly = IsDeclarationOnly
        };

    /// <summary>
    /// 检查函数是否是异步生成器函数（包含yield语句）
    /// </summary>
    internal bool IsAsyncGenerator => ContainsYieldStatement(BlockStatement);

    /// <summary>
    /// 递归检查语句是否包含yield语句
    /// </summary>
    internal bool ContainsYieldStatement(OldStatement stmt)
    {
        if (stmt is YieldStatement)
            return true;

        // 检查块语句中的子语句
        for (int i = 0; i < stmt.Count; i++)
        {
            var child = stmt[i];
            if (child is not null && ContainsYieldStatement(child))
                return true;
        }

        return false;
    }

    /// <summary>把位置参数和命名参数按异步函数形参顺序重排，并补全默认值。</summary>
    internal List<LangExpression> ReorderArgumentsWithNamedParameters(
        List<LangExpression> positionalArgs, List<NamedArgument> namedArgs, SourcePosition callPosition)
    {
        if (Ids is null || Ids.Count == 0)
        {
            if (namedArgs.Count > 0)
                throw new ArgumentError(callPosition,
                    $"异步函数 '{Id?.IdName ?? "匿名函数"}' 不接受任何参数，但提供了命名参数");
            return positionalArgs;
        }

        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var named in namedArgs)
        {
            if (!seenNames.Add(named.Name))
                throw new ArgumentError(named.Position, $"命名参数 '{named.Name}' 重复指定");
        }

        var slots = new LangExpression?[Ids.Count];
        var filled = new bool[Ids.Count];
        for (var i = 0; i < positionalArgs.Count; i++)
        {
            if (i >= Ids.Count)
                throw new ArgumentError(callPosition,
                    $"异步函数 '{Id?.IdName ?? "匿名函数"}' 期望最多 {Ids.Count} 个参数，但位置参数提供了 {positionalArgs.Count} 个");
            slots[i] = positionalArgs[i];
            filled[i] = true;
        }

        foreach (var named in namedArgs)
        {
            var index = -1;
            for (var i = 0; i < Ids.Count; i++)
            {
                if (Ids[i].IdName != named.Name) continue;
                index = i;
                break;
            }

            if (index < 0)
                throw new ArgumentError(named.Position, $"异步函数 '{Id?.IdName ?? "匿名函数"}' 没有名为 '{named.Name}' 的参数");
            if (filled[index])
                throw new ArgumentError(named.Position, $"参数 '{named.Name}' 已经通过位置参数提供，不能重复指定");
            slots[index] = named.Value;
            filled[index] = true;
        }

        for (var i = 0; i < Ids.Count; i++)
        {
            if (filled[i]) continue;
            if (Ids[i].DefaultValue is not null)
            {
                slots[i] = Ids[i].DefaultValue;
            }
            else if (Ids[i].IsParams)
            {
                slots[i] = new ArrayLangValue(new List<LangExpression>(), elementType: null, Ids[i].Position);
            }
            else
            {
                throw new ArgumentError(callPosition,
                    $"异步函数 '{Id?.IdName ?? "匿名函数"}' 的必需参数 '{Ids[i].IdName}' (第{i + 1}个参数) 未提供值");
            }
        }

        var result = new List<LangExpression>(slots.Length);
        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i] is null)
                throw new ArgumentError(callPosition, $"内部错误：参数槽位 {i} 未被填充");
            result.Add(slots[i]!);
        }

        return result;
    }

    /// <summary>
    /// 调用异步函数，返回 Task
    /// </summary>
    /// <param name="variateManagerFunc">调用时的变量管理器</param>
    /// <param name="ids">参数表达式列表</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含异步操作的 TaskLangValue</returns>
    public TaskLangValue RunAsync(VariateManager variateManagerFunc, List<LangExpression> ids,
        CancellationToken cancellationToken = default, Action<VariateManager>? onBodyCompleted = null)
    {
        cancellationToken = Old8Lang.Execution.StructuredConcurrencyRuntime.LinkCancellationToken(cancellationToken);
        // 在调用方线程同步求值实参并克隆执行作用域，
        // 避免后台线程进入 Task.Run 后读取已被调用方线程修改或弹出的作用域栈
        var evaluatedArgs = ids
            .Select(t => t.Accept(RuntimeVisitors.CreateInterpreter(variateManagerFunc)))
            .ToList();
        var baseManager = CapturedScope ?? variateManagerFunc;
        var executionManager = baseManager.Clone();
        executionManager.AsyncCallCancellationToken = cancellationToken;

        // eager 启动：执行体在专用线程上立即开始，发起调用的线程等到
        // 「同步段结束」——首次真正阻塞的等待点或执行体完成——再返回 TaskLangValue。
        // 这样同步段副作用先于调用返回可见；已完成目标的 await 不视为挂起点。
        var startupSignal = new AsyncStartupSignal();
        var completion = new TaskCompletionSource<LangValueType>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        LangValueType ExecuteBody()
        {
            using var taskTokenScope = Old8Lang.Execution.StructuredConcurrencyRuntime.EnterTask(cancellationToken);
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            using var inheritedScopeGuard = Old8Lang.Execution.StructuredConcurrencyRuntime.SuppressInheritedScope();

            // 检查取消请求
            cancellationToken.ThrowIfCancellationRequested();

            // 参数数量检查
            if (Ids is not null && evaluatedArgs.Count > Ids.Count)
            {
                throw new ArgumentError(
                    Position,
                    $"异步函数 '{Id?.IdName ?? "anonymous"}' 期望最多 {Ids.Count} 个参数，但实际提供了 {evaluatedArgs.Count} 个参数"
                );
            }

            // 重置返回状态，确保异步函数体能够正常执行
            executionManager.IsReturn = false;

            try
            {
                // 增加递归深度
                executionManager.RecursionDepth++;

                // 入栈
                Old8Exception.PushCallStack(Id?.IdName ?? "anonymous async", Position, isAsync: true);

                // 添加新作用域
                executionManager.AddChildren();
                executionManager.IsFunc = true;

                try
                {
                    // 处理参数
                    if (Ids is not null && Ids.Count != 0)
                    {
                        // 初始化默认参数值缓存（仅在首次调用时）
                        if (CachedDefaultValues is null && Ids.Any(id => id.DefaultValue is not null))
                        {
                            InitializeDefaultValueCache(executionManager);
                        }

                        var paramValues = new List<LangValueType>(evaluatedArgs);

                        // 补全默认参数
                        for (var i = paramValues.Count; i < Ids.Count; i++)
                        {
                            // 检查取消请求
                            cancellationToken.ThrowIfCancellationRequested();

                            var id = Ids[i];
                            if (id.DefaultValue is not null)
                            {
                                // 优先使用缓存值（常量表达式）
                                paramValues.Add(CachedDefaultValues?.TryGetValue(i, out var cachedValue) == true
                                    ? cachedValue
                                    : id.DefaultValue.Accept(RuntimeVisitors.CreateInterpreter(executionManager)));
                            }
                            else
                            {
                                throw new ArgumentError(
                                    Position,
                                    $"异步函数 '{Id?.IdName ?? "anonymous"}' 的参数 '{id.IdName}' 缺少实参且没有默认值"
                                );
                            }
                        }

                        // 设置参数到作用域：形参必须绑定到本次调用的新帧，
                        // 不能用 Set（会写回外层同名变量，造成调用间串扰）
                        var parameterTypeMapping = executionManager.CurrentFunctionTypeArgumentMapping;
                        for (var i = 0; i < Ids.Count; i++)
                        {
                            if (IsDiscardLambdaParameter(i)) continue;
                            var argumentPosition = i < ids.Count && ids[i].Position.Line > 0
                                ? ids[i].Position
                                : Ids[i].Position;
                            var expectedParameterType = TypeSystem.TypeChecker.ResolveGenericTypeAnnotation(
                                Ids[i].AssumptionType, parameterTypeMapping);
                            paramValues[i] = TypeSystem.TypeChecker.ValidateAssignmentValue(
                                expectedParameterType, paramValues[i], argumentPosition,
                                $"参数 '{Ids[i].IdName}'", $"参数 '{Ids[i].IdName}' 类型不匹配");
                            executionManager.SetParameter(Ids[i], paramValues[i]);
                        }
                    }

                    // 参数设置完成后，恢复非函数上下文标志，并设置当前异步函数自身的返回类型注解
                    // （避免经 CapturedScope.Clone() 继承外层同步函数的 CurrentFunctionReturnType）
                    executionManager.IsFunc = false;
                    var originalReturnType = executionManager.CurrentFunctionReturnType;
                    var originalScopeBaseDepth = executionManager.CurrentFunctionScopeBaseDepth;
                    executionManager.CurrentFunctionReturnType = Id?.AssumptionType;
                    executionManager.CurrentFunctionScopeBaseDepth = executionManager.Scopes.Count - 1;

                    try
                    {
                        // 执行函数体
                        BlockStatement.Accept(RuntimeVisitors.CreateInterpreter(executionManager));
                    }
                    finally
                    {
                        executionManager.CurrentFunctionReturnType = originalReturnType;
                        executionManager.CurrentFunctionScopeBaseDepth = originalScopeBaseDepth;
                    }

                    // 保存返回值（在清理之前）
                    var asyncResult = executionManager.Result;
                    onBodyCompleted?.Invoke(executionManager);
                    return asyncResult;
                }
                finally
                {
                    // await using 与显式 defer 都必须在退出函数前执行，且作用域仍可见
                    executionManager.ExecuteDefers();

                    // 清理资源
                    executionManager.IsReturn = false;
                    executionManager.IsFunc = false;

                    // 移除作用域
                    executionManager.RemoveChildren();
                }
            }
            finally
            {
                executionManager.RecursionDepth--;
                Old8Exception.PopCallStack();
            }
        }

        var executionThread = new Thread(() =>
        {
            // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
            AsyncStartupContext.Active = startupSignal;
            try
            {
                completion.SetResult(ExecuteBody());
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                completion.SetCanceled(cancellationToken);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                completion.SetException(ex);
            }
            finally
            {
                // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                startupSignal.Signal();
                AsyncStartupContext.Active = null;
            }
        })
        {
            IsBackground = true,
            Name = "old8lang-async"
        };
        executionThread.Start();
        startupSignal.WaitUntilStarted();
        startupSignal.Dispose();

        // 创建 TaskLangValue 对象并设置 ExternalManager
        var taskLangValue = new TaskLangValue(completion.Task, cancellationToken, Position)
        {
            ExternalManager = CapturedScope ?? variateManagerFunc
        };
        Old8Lang.Execution.StructuredConcurrencyRuntime.RegisterTask(taskLangValue);
        return taskLangValue;
    }

    /// <summary>
    /// 初始化默认参数值缓存
    /// </summary>
    internal void InitializeDefaultValueCache(VariateManager manager)
    {
        CachedDefaultValues = new Dictionary<int, LangValueType>();

        for (int i = 0; i < Ids!.Count; i++)
        {
            var param = Ids[i];
            if (param.DefaultValue is not null && IsConstantExpression(param.DefaultValue))
            {
                var defaultValue = param.DefaultValue.Accept(RuntimeVisitors.CreateInterpreter(manager));
                CachedDefaultValues[i] = defaultValue;
            }
        }
    }

    /// <summary>
    /// 判断是否为常量表达式
    /// </summary>
    internal static bool IsConstantExpression(LangExpression? expr)
    {
        return expr switch
        {
            IntLangValue or DoubleLangValue or StringLangValue or BoolLangValue or CharLangValue => true,
            Operation op => IsConstantExpression(op.Left) && IsConstantExpression(op.Right),
            _ => false
        };
    }

    public override TResult Accept<TResult>(IVisitor<TResult> visitor)
    {
        return ((IRuntimeVisitor<TResult>)visitor).VisitAsyncFuncLangValue(this);
    }
}
