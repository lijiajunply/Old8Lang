using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Concurrency;
using Old8Lang.Execution;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Statement;

/// <summary>
/// UsingStatement 的解释执行与资源释放辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
internal static class UsingStatementRuntimeExtensions
{


    /// <summary>
    /// 释放资源（R4）：dispose/Dispose 抛出的异常原样向外传播，
    /// 块体已有异常时由释放异常取代。
    /// </summary>
    private static void DisposeResource(LangValueType resource, VariateManager manager)
    {
        switch (resource)
        {
            // 1. 如果是整数值（资源ID），尝试通过ResourceManager释放
            case IntLangValue intVal:
                ResourceManager.TryDispose(intVal.Value);
                return;
            // 2. 如果是 AnyLangValue（用户自定义类实例），尝试调用 dispose/Dispose 方法
            case AnyLangValue anyValue:
                anyValue.TryDispose(manager);
                return;
            // 3. 如果实现了IDisposable接口，直接调用Dispose
            case IDisposable disposable:
                disposable.Dispose();
                return;
        }

        var disposeMethod = LifecycleRuntime.FindDisposeMethod(resource.GetType());
        if (disposeMethod is null)
            return;
        try
        {
            disposeMethod.Invoke(resource, null);
        }
        catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        }
    }
    extension(UsingStatement node)
    {
        /// <summary>
        /// 生成器上下文模式执行
        /// </summary>
        internal void RunWithGeneratorContext(VariateManager manager)
        {
            var context = manager.GeneratorContext!;
            var currentPath = context.GetCurrentPath();
            var usingPath = currentPath + "/using_block";
            var cacheKey = "__using_resource__" + usingPath;

            // 只有在 yield 之后恢复且保存的执行路径确实穿过本 using 块时才走恢复分支；
            // 首次进入不能伪造 ExecutionPath，否则内部 Block 会把整个 using 块误判为恢复而跳过。
            bool isResumingFromUsingBlock = !string.IsNullOrEmpty(context.ExecutionPath) &&
                                            (context.ExecutionPath == usingPath ||
                                             context.ExecutionPath.StartsWith(usingPath + "/", StringComparison.Ordinal));

            if (isResumingFromUsingBlock)
            {
                LangValueType? resource = null;
                if (context.AsyncStreamCache.TryGetValue(cacheKey, out var cached) && cached is LangValueType cachedResource)
                {
                    resource = cachedResource;
                }
                else if (node.VariableName is not null)
                {
                    resource = manager.GetValue(new LangId(node.VariableName));
                }

                context.PathStack.Push("/using_block");
                try
                {
                    node.BlockStatement.Accept(RuntimeVisitors.CreateInterpreter(manager));
                }
                finally
                {
                    context.PathStack.Pop();
                    if (!context.HasYielded)
                    {
                        if (resource is not null) DisposeResource(resource, manager);
                        context.AsyncStreamCache.Remove(cacheKey);
                    }
                }

                return;
            }

            // 首次进入 using 语句
            var createdResource = node.ResourceExpression.Accept(RuntimeVisitors.CreateInterpreter(manager));
            if (node.VariableName is not null)
            {
                manager.Set(new LangId(node.VariableName), createdResource);
            }

            if (!context.AsyncStreamCache.ContainsKey(cacheKey))
                context.AsyncStreamCache[cacheKey] = createdResource;

            context.PathStack.Push("/using_block");
            try
            {
                node.BlockStatement.Accept(RuntimeVisitors.CreateInterpreter(manager));
            }
            finally
            {
                context.PathStack.Pop();
                if (!context.HasYielded)
                {
                    DisposeResource(createdResource, manager);
                    context.AsyncStreamCache.Remove(cacheKey);
                }
            }
        }

        /// <summary>
        /// 标准模式执行（非生成器）：using 块创建独立块作用域（CMD-018）。
        /// </summary>
        internal void RunStandard(VariateManager manager)
        {
            // 1. 执行资源表达式
            var resource = node.ResourceExpression.Accept(RuntimeVisitors.CreateInterpreter(manager));

            // 资源变量声明在 using 外层作用域（using 结束后仍可访问并观察到已释放状态）；
            // 只有 using 块体本身引入独立块作用域（CMD-018）。
            if (node.VariableName is not null)
            {
                manager.Set(new LangId(node.VariableName), resource);
            }

            manager.AddChildren();
            try
            {
                try
                {
                    // 2. 执行using块
                    node.BlockStatement.Accept(RuntimeVisitors.CreateInterpreter(manager));
                }
                finally
                {
                    // 3. 自动调用 Dispose（释放异常向外传播）
                    DisposeResource(resource, manager);
                }
            }
            finally
            {
                manager.RemoveChildren();
            }
        }
    }
}
