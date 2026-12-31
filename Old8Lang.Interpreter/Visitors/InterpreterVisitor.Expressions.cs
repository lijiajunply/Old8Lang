using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.Error;
using Old8Lang.Runtime;
using Old8Lang.Error.Enhanced;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.Runtime.Dsl;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// InterpreterVisitor - Expression 节点的 Visit 方法实现
/// </summary>
public partial class InterpreterVisitor
{
    /// <summary>
    /// 访问 LangId 节点
    /// </summary>
    public LangValueType VisitLangId(LangId node)
    {
        // 先尝试获取普通变量
        if (manager is not null)
        {
            var value = manager.GetValue(node);
            if (value is not null)
            {
                // 异步函数作为值传递时需要捕获当前作用域，否则参数工厂里看不到调用方变量。
                if (value is AsyncFuncLangValue { CapturedScope: null } valueAsyncFunc && !valueAsyncFunc.IsAsyncGenerator)
                    return (AsyncFuncLangValue)valueAsyncFunc.Accept(this);
                return value;
            }

            // 如果不是普通变量，尝试获取类或函数
            var anyValue = manager.GetAny(node);
            if (anyValue is not null)
            {
                var resolved = anyValue as LangValueType ?? throw new NameError(node.Position, node.IdName);
                if (resolved is AsyncFuncLangValue { CapturedScope: null } asyncFunc && !asyncFunc.IsAsyncGenerator)
                    return (AsyncFuncLangValue)asyncFunc.Accept(this);
                return resolved;
            }
        }

        // 如果都没有找到，检查是否是类型关键字
        var supportedTypes = new[]
            { "int", "double", "string", "bool", "char", "void", "list", "dict", "array", "dictionary", "tuple" };
        if (supportedTypes.Contains(node.IdName))
        {
            return new TypeLangValue(node.IdName);
        }

        throw new NameError(node.Position, node.IdName);
    }

    /// <summary>
    /// 访问后缀自增/自减表达式节点：返回变量的旧值，并把变量写回为新值。
    /// </summary>
    public LangValueType VisitPostfixUpdateExpression(PostfixUpdateExpression node)
    {
        var current = VisitLangId(node.Target);
        var next = PostfixUpdateRules.ComputeNext(current, node.IsIncrement, node.Position);
        next = ValidateDirectFieldWriteIfNeeded(node.Target, next, node.Position);
        manager.Set(node.Target, next);
        return current;
    }

    /// <summary>方法体内按名直写字段：只在最近绑定就是字段克隆帧且未被形参遮蔽时做即时校验。</summary>
    private LangValueType ValidateDirectFieldWriteIfNeeded(LangId id, LangValueType value, SourcePosition position)
    {
        if (manager.IsDefined("this") &&
            manager.GetValue(new LangId("this")) is AnyLangValue thisInstance &&
            manager.ParameterShadowedFields?.Contains(id.IdName) != true &&
            manager.FieldBindingScopeDepth >= 0 &&
            manager.GetBindingScopeDepth(id.IdName) == manager.FieldBindingScopeDepth)
        {
            return thisInstance.ValidateDirectFieldWrite(id.IdName, value, position);
        }

        return value;
    }

    /// <summary>
    /// 访问 Operation 节点
    /// </summary>
    public LangValueType VisitOperation(Operation node) =>
        InterpreterOperationEvaluator.Evaluate(this, manager, node);

    /// <summary>
    /// 访问 FunctionCallExpression 节点
    /// </summary>
    public LangValueType VisitFunctionCallExpression(FunctionCallExpression node)
    {
        if (CallSpreadRuntime.HasSpread(node.Arguments))
        {
            var expanded = ExpandSpreadArguments(node.Arguments);
            var copy = new FunctionCallExpression(node.FunctionExpression, expanded, node.NamedArguments, node.Position)
            {
                Initializers = node.Initializers
            };
            return VisitFunctionCallExpression(copy);
        }

        if (node.FunctionExpression is LangId distinctId &&
            Old8Lang.TypeSystem.TypeAliasRuntime.IsDistinctTypeName(distinctId.IdName) &&
            IsUnresolvedName(distinctId.IdName))
        {
            var distinctArgs = node.Arguments.Select(argument => argument.Accept(this)).ToList();
            Old8Lang.TypeSystem.TypeAliasRuntime.TryCreateDistinct(distinctId.IdName, distinctArgs,
                node.Position, out var distinctResult);
            return distinctResult;
        }

        if (node.FunctionExpression is LangId builtinId &&
            LangErrorTypes.IsConstructible(builtinId.IdName) &&
            IsUnresolvedName(builtinId.IdName))
        {
            return ConstructBuiltinError(builtinId.IdName, node.Arguments, node.NamedArguments, node.Position);
        }

        // 1. 运行函数表达式获取函数对象
        // 对于简单标识符调用，尝试使用函数引用缓存（仅缓存非闭包函数）
        LangValueType functionValue;
        if (node.FunctionExpression is LangId langId)
        {
            var name = langId.IdName;
            if (manager.TryGetCachedFunction(name, out var cachedFunction))
            {
                functionValue = cachedFunction;
            }
            else
            {
                functionValue = node.FunctionExpression.Accept(this);
                // 只缓存非闭包、非泛型的顶层函数（闭包每次调用外层函数时会重新创建）
                if (functionValue is FuncLangValue { IsGeneric: false, CapturedScope: null } topLevelFunc)
                {
                    manager.CacheFunctionReference(name, topLevelFunc);
                }
            }
        }
        else
        {
            functionValue = node.FunctionExpression.Accept(this);
        }

        // 2. 检查获取到的是否为函数（含异步函数值 / 异步 Lambda）
        if (functionValue is AsyncFuncLangValue asyncFunc)
        {
            var callableAsync = asyncFunc.CapturedScope is not null && !asyncFunc.IsAsyncGenerator
                ? asyncFunc
                : (AsyncFuncLangValue)asyncFunc.Accept(this);
            return ShouldTraceUserCalls()
                ? InvokeUserFunction(ResolveFunctionName(node, callableAsync), node.Position,
                    () => callableAsync.RunAsync(manager, node.Arguments))
                : callableAsync.RunAsync(manager, node.Arguments);
        }

        if (functionValue is not FuncLangValue func)
        {
            throw new InvalidOperationError(node, $"表达式 '{node.FunctionExpression}' 的结果不是函数，无法调用");
        }

        // 3. 如果是泛型函数且未实例化，尝试自动推断类型参数
        if (func is { IsGeneric: true, TypeArgumentMapping: null })
        {
            // 尝试从参数推断类型
            if (manager.Interpreter is null)
            {
                throw new InvalidOperationError(node, "无法执行泛型类型推断：解释器未初始化");
            }

            var typeAnnotationManager = manager.Interpreter.TypeAnnotationManager;
            var inference = new GenericTypeInference(typeAnnotationManager);
            var inferredTypes = inference.InferFunctionTypeArguments(func, node.Arguments, manager, node.Position);

            if (inferredTypes is not null)
            {
                // 使用推断出的类型实例化泛型函数
                var instantiatedFunc = func.InstantiateGeneric(inferredTypes, typeAnnotationManager, manager);

                // 调用实例化后的函数（需要处理命名参数）
                return ShouldTraceUserCalls()
                    ? InvokeUserFunction(ResolveFunctionName(node, instantiatedFunc), node.Position,
                        () => instantiatedFunc.Run(manager, node.Arguments, node.NamedArguments, node.Position))
                    : instantiatedFunc.Run(manager, node.Arguments, node.NamedArguments, node.Position);
            }
            else
            {
                // 无法推断类型，抛出错误
                throw new InvalidOperationError(node,
                    $"无法推断泛型函数 '{func.Id?.IdName}' 的类型参数，请使用显式类型参数调用：{func.Id?.IdName}<类型>(...)");
            }
        }

        // 4. 调用函数，传入位置参数和命名参数
        var result = ShouldTraceUserCalls()
            ? InvokeUserFunction(ResolveFunctionName(node, func), node.Position,
                () => func.Run(manager, node.Arguments, node.NamedArguments, node.Position))
            : func.Run(manager, node.Arguments, node.NamedArguments, node.Position);
        return ApplyObjectInitializers(node.Initializers, result);
    }

    private LangValueType ApplyObjectInitializers(List<ObjectInitializerMember>? initializers, LangValueType result)
    {
        if (result is not AnyLangValue instance) return result;
        if (initializers is not { Count: > 0 })
        {
            instance.ValidateRequiredProperties();
            return result;
        }

        instance.BeginObjectInitialization();
        try
        {
            foreach (var member in initializers)
            {
                var value = member.Value.Accept(this);
                instance.SetField(member.Name, value, manager, member.Position);
            }
        }
        finally
        {
            instance.EndObjectInitialization();
        }

        instance.ValidateRequiredProperties();
        return result;
    }

    private static string ResolveFunctionName(FunctionCallExpression node, LangValueType functionValue)
    {
        if (node.FunctionExpression is LangId id && !string.IsNullOrWhiteSpace(id.IdName))
        {
            return id.IdName;
        }

        return functionValue switch
        {
            FuncLangValue func when func.Id is { IdName.Length: > 0 } => func.Id.IdName,
            AsyncFuncLangValue asyncFunc when asyncFunc.Id is { IdName.Length: > 0 } => asyncFunc.Id.IdName,
            _ => "<lambda>"
        };
    }

    /// <summary>
    /// 无调试探针、也未开启详细性能监控时为 false：调用点直接执行，避免为每次调用分配闭包。
    /// </summary>
    private bool ShouldTraceUserCalls()
    {
        if (manager.DebugHook is not null || manager.Interpreter?.DebugHook is not null)
        {
            return true;
        }

        return manager.Interpreter?.PerformanceMonitor is { DetailedMonitoringEnabled: true };
    }

    /// <summary>
    /// 在调试探针存在时包住一次用户函数调用（进入/退出/耗时/分配统计）。
    /// </summary>
    private LangValueType InvokeUserFunction(string name, SourcePosition position, Func<LangValueType> invoke)
    {
        var hook = manager.DebugHook ?? manager.Interpreter?.DebugHook;
        // --perf-detailed 时也统计用户函数耗时/分配，供三模式统一的函数热点报告使用；
        // 未开启详细监控时保持零额外开销。
        var monitor = hook is null && manager.Interpreter?.PerformanceMonitor is { DetailedMonitoringEnabled: true } activeMonitor
            ? activeMonitor
            : null;

        if (hook is null && monitor is null)
        {
            return invoke();
        }

        hook?.OnFunctionEnter(name, position, manager);
        var startTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        try
        {
            return invoke();
        }
        finally
        {
            var elapsedTicks = System.Diagnostics.Stopwatch.GetTimestamp() - startTicks;
            var allocatedBytes = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);

            if (hook is not null)
            {
                hook.OnFunctionExit(name);
                hook.RecordFunctionExecution(name, elapsedTicks, allocatedBytes);
            }
            else if (monitor is not null)
            {
                var elapsedMs = (long)System.Diagnostics.Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;
                monitor.RecordFunctionCall(name, elapsedMs, allocatedBytes);
            }
        }
    }

    /// <summary>
    /// 访问 TernaryExpression 节点
    /// </summary>
    public LangValueType VisitTernaryExpression(TernaryExpression node)
    {
        // 完整迁移自 TernaryExpression.Run()
        // 执行条件判断
        var condition = node.Condition.Accept(this);
        if (condition is not BoolLangValue boolValue)
        {
            throw new TypeError(node.Position, "bool", condition.TypeToString(),
                "三元条件表达式的条件必须是Bool类型");
        }

        // 根据条件结果返回相应的表达式值
        return boolValue.Value
            ? node.TrueExpression.Accept(this)
            : node.FalseExpression.Accept(this);
    }

    /// <summary>
    /// 访问 AwaitExpression 节点
    /// </summary>
    public LangValueType VisitAwaitExpression(AwaitExpression node)
    {

        using var cleanup = node.IgnoreCancellation ? Execution.StructuredConcurrencyRuntime.EnterCleanup() : null;
        var result = node.Expression.Accept(this);

        if (result is not TaskLangValue taskValue)
        {
            throw new TypeError(
                node,
                $"await 只能用于 Task 类型，实际类型为 {result.TypeToString()}"
            );
        }

        // 统一走 AwaitAsync：已完成的任务会同步返回结果，未完成的任务会阻塞等待。
        // 这样成功、异常、取消三种情况都能正确处理。
        // 注意不要用“已完成就直接读 TaskLangValue.Result”的快速路径：
        // 任务可能在未被 await 的情况下于后台完成，那种写法会把已完成任务的结果当成 null。
        var callToken = manager.AsyncCallCancellationToken;
        try
        {
            // 首个实际挂起点：目标未完成时才放行发起 async 调用的线程（eager 启动契约）；
            // 已完成的任务继续同步执行，不把线程池排队时机当成语言顺序。
            if (!taskValue.Task.IsCompleted)
            {
                AsyncStartupContext.Signal();
            }

            var awaitTask = taskValue.AwaitAsync();
            var taskResult = !node.IgnoreCancellation && callToken.CanBeCanceled
                ? awaitTask.WaitAsync(callToken).GetAwaiter().GetResult()
                : awaitTask.GetAwaiter().GetResult();
            return taskResult;
        }
        catch (AggregateException aggEx)
        {
            // 展开聚合异常，并把宿主失败统一成可捕获的语言错误。
            var inner = aggEx.InnerException ?? aggEx;
            if (!node.IgnoreCancellation && inner is OperationCanceledException && callToken.IsCancellationRequested)
                throw inner;
            throw NormalizeAwaitException(inner, node.Position);
        }
        catch (OperationCanceledException) when (!node.IgnoreCancellation && callToken.IsCancellationRequested)
        {
            // 脚本作用域触发的取消保持原始取消语义，交由 async scope 收口。
            throw;
        }
        catch (Exception ex) when (ex is not (Old8Exception or Old8Lang.Runtime.IlSupport.LangThrownException or
            OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            throw NormalizeAwaitException(ex, node.Position);
        }
    }

    private static Exception NormalizeAwaitException(Exception exception, SourcePosition position)
    {
        if (exception is Old8Exception or Old8Lang.Runtime.IlSupport.LangThrownException) return exception;
        if (exception is OperationCanceledException canceled)
        {
            return new OperationCancelledError(position,
                string.IsNullOrWhiteSpace(canceled.Message) ? "await" : canceled.Message, canceled);
        }

        return Old8Lang.Runtime.HostTaskBridge.TranslateFault(exception, position);
    }

    /// <summary>
    /// 访问 ThrowExpression 节点：与 throw 语句共享载荷与 from 原因语义，求值即抛出、不产生正常值。
    /// </summary>
    public LangValueType VisitThrowExpression(ThrowExpression node)
    {
        var value = node.Expression.Accept(this);
        LangValueType? cause = null;
        if (node.HasExplicitCause)
        {
            cause = node.CauseExpression!.Accept(this);
        }

        throw LangErrorRuntime.CreateLanguageThrowException(value, node.Position, cause,
            node.HasExplicitCause);
    }

    /// <summary>
    /// 访问 AsyncStreamExpression 节点
    /// </summary>
    public LangValueType VisitAsyncStreamExpression(AsyncStreamExpression node)
    {

        // 创建一个异步函数来包装 async { } 块
        // 将块语句包装为异步函数：async () -> { block }
        var asyncFunc = new AsyncFuncLangValue(
            id: null,
            ids: [], // 无参数
            blockStatement: node.Block,
            position: node.Position
        );

        // 运行异步函数以捕获闭包
        // 对于包含 yield 的异步函数，Run() 会返回 AsyncGeneratorLangValue
        var result = asyncFunc.Accept(this);

        // 如果返回的是 AsyncGeneratorLangValue，直接包装为 AsyncStreamLangValue
        if (result is AsyncGeneratorLangValue asyncGen)
        {
            return new AsyncStreamLangValue(asyncGen, node.Position);
        }

        // 如果不是生成器（不包含 yield），仍然包装为 AsyncStreamLangValue
        // 但需要传递 AsyncFuncLangValue
        if (result is AsyncFuncLangValue asyncFuncValue)
        {
            return new AsyncStreamLangValue(asyncFuncValue, node.Position);
        }

        // 不应该到达这里
        throw new InvalidOperationException(
            $"Unexpected result type from AsyncFuncLangValue.Run(): {result.GetType().Name}");
    
    
    }

    /// <summary>
    /// 访问 SuperExpression 节点
    /// </summary>
    public LangValueType VisitSuperExpression(SuperExpression node)
    {

        // 获取当前实例（node）
        var currentInstance = manager.GetCurrentInstance();

        if (currentInstance is null)
        {
            throw new InvalidOperationError(node.Position, "super只能在类实例方法中使用");
        }

        // 返回一个特殊的SuperProxy对象，用于延迟解析父类成员访问
        return new SuperProxy(currentInstance, manager, node.Position);
    
    
    }

    /// <summary>
    /// 访问 ThisExpression 节点
    /// </summary>
    public LangValueType VisitThisExpression(ThisExpression node)
    {
        // 直接从变量储存器中获取名为"this"的变量
        if (manager is null)
        {
            throw new NameError(node.Position, "this");
        }

        var thisValue = manager.GetValue(new LangId("this"));
        if (thisValue is not null)
        {
            return thisValue;
        }

        // 如果没有找到，抛出NameError异常，因为this关键字只能在类的方法中使用
        throw new NameError(node.Position, "this");
    }

    /// <summary>
    /// 访问 DslExpression 节点：把原文交给当前宿主的插件目录执行。
    /// </summary>
    public LangValueType VisitDslExpression(DslExpression node)
    {
        return DslRuntimeBridge.ExecuteForManager(
            manager,
            node.DslId,
            node.Body,
            node.BodyPosition.FileName ?? "",
            node.BodyPosition.Line,
            node.BodyPosition.Column);
    }

    /// <summary>
    /// 访问 MatchExpression 节点
    /// </summary>
    public LangValueType VisitMatchExpression(MatchExpression node)
    {

        // 计算被匹配的值
        var matchValue = node.MatchValue.Accept(this);

        // 依次检查每个 case
        foreach (var matchCase in node.Cases)
        {
            // 检查是否匹配
            if (matchCase.IsMatch(matchValue, manager, out var boundValues))
            {
                // 如果有变量绑定，将值绑定到新的作用域
                if (boundValues is not null && boundValues.Count > 0)
                {
                    // 添加新的子作用域
                    manager.AddChildren();

                    // 直接在当前作用域中创建绑定变量，避免修改父作用域的同名变量
                    var currentScope = manager.Scopes[^1];
                    foreach (var (varName, varValue) in boundValues)
                    {
                        currentScope[varName] = varValue;
                    }
                }

                try
                {
                    // 执行对应的表达式并返回结果
                    return matchCase.ResultExpression.Accept(this);
                }
                finally
                {
                    // 清理变量绑定的作用域
                    if (boundValues is not null && boundValues.Count > 0)
                    {
                        manager.RemoveChildren();
                    }
                }
            }
        }

        // 如果没有任何 case 匹配，抛出错误
        throw new InvalidOperationError(node, "Match 表达式没有匹配的分支");
    
    
    }

    /// <summary>
    /// 把 <c>is</c>/<c>as</c> 右操作数的泛型实参形式（<c>Container&lt;int&gt;</c>）
    /// 解析为接口名（<c>Container</c>）。
    /// </summary>
    /// <remarks>
    /// 运行时值不保留泛型接口实现处的类型实参信息（类只声明 <c>implements Container</c>），
    /// 因此裁决为「只按接口名参与判定，实参不参与」，与不带实参的写法语义一致。
    /// 若基名不是接口（例如泛型类实例化 <c>Box&lt;int&gt;</c>）则返回 false，保持原有语义不变。
    /// </remarks>
    internal static bool TryResolveInterfaceTargetName(
        GenericInstanceExpression target, VariateManager? manager, out string interfaceName)
    {
        interfaceName = string.Empty;
        if (manager is null || target.BaseExpression is not LangId baseId)
        {
            return false;
        }

        try
        {
            if (manager.ResolveTypeTemplate(baseId.IdName) is { IsInterface: true })
            {
                interfaceName = baseId.IdName;
                return true;
            }
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 名字不存在时保持原有路径（求值右操作数并按普通类型名处理）。
        }

        return false;
    }
}
