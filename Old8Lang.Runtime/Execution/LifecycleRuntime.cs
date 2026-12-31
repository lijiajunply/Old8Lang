using System.Reflection;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Concurrency;

namespace Old8Lang.Execution;

/// <summary>
/// 三种后端共享的清理语义：defer 执行失败与 using 资源释放。
/// </summary>
/// <remarks>
/// 契约（与解释模式一致）：
/// <list type="bullet">
/// <item>defer 语句在函数出口按 LIFO 执行；单个 defer 抛出的异常被捕获并打印到 stderr，
/// 不中断其余 defer，也不向调用方传播。</item>
/// <item>using 在块出口调用 <c>dispose</c>（或 <c>Dispose</c>）恰好一次；dispose 抛出的异常
/// 向外传播，块体已有异常时由释放异常取代（R4）。</item>
/// </list>
/// </remarks>
public static class LifecycleRuntime
{
    /// <summary>defer / dispose 执行失败时 stderr 前缀。</summary>
    public const string DeferExceptionPrefix = "Defer执行异常: ";

    /// <summary>把清理阶段捕获到的异常打印到 stderr（不传播）。</summary>
    public static void ReportDeferFailure(Exception exception)
    {
        ExecutionOutput.ErrorWriteLine(DeferExceptionPrefix + exception.Message);
    }

    /// <summary>
    /// 释放一个资源：整数资源 ID、语言层对象实例、<see cref="IDisposable"/>，
    /// 或定义了 <c>dispose</c> / <c>Dispose</c> 方法的运行时类型。
    /// </summary>
    public static void Dispose(object? resource)
    {
        if (resource is null)
        {
            return;
        }

        switch (resource)
        {
            case int resourceId:
                ResourceManager.TryDispose(resourceId);
                return;
            case AnyLangValue anyValue:
                anyValue.TryDispose();
                return;
            case Old8Lang.Runtime.IlSupport.IlClassInstance classInstance:
                if (classInstance.TryInvokeMethodValue("dispose",
                        new Old8Lang.Runtime.IlSupport.IlCallArguments([], []), out var disposeResult) ||
                    classInstance.TryInvokeMethodValue("Dispose",
                        new Old8Lang.Runtime.IlSupport.IlCallArguments([], []), out disposeResult))
                {
                    if (disposeResult is TaskLangValue taskLangValue)
                        taskLangValue.Await();
                    else if (disposeResult is Task task)
                        task.GetAwaiter().GetResult();
                    return;
                }
                return;
            case IDisposable disposable:
                disposable.Dispose();
                return;
        }

        var method = FindDisposeMethod(resource.GetType());
        if (method is null)
            return;
        try
        {
            method.Invoke(resource, null);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        }
    }

    /// <summary>按 <c>dispose</c> → <c>Dispose</c> 的顺序查找无参实例方法。</summary>
    public static MethodInfo? FindDisposeMethod(Type type) =>
        type.GetMethod("dispose", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
        ?? type.GetMethod("Dispose", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
}

/// <summary>
/// 一次函数调用内的延迟动作栈（LIFO）。IL 后端在函数出口统一调用 <see cref="RunAll"/>。
/// </summary>
/// <remarks>
/// 动作以 <see cref="Delegate"/> 形式保存：编译期在 defer 语句处生成零参闭包（按引用捕获
/// 局部变量的共享单元），因此循环内每次注册都会压入一个独立动作，且执行时读到的是
/// 变量执行时的值。
/// </remarks>
public sealed class DeferredStack
{
    private readonly Stack<Delegate> _actions = new();

    /// <summary>注册一个延迟动作。</summary>
    public void Push(Delegate action) => _actions.Push(action);

    /// <summary>
    /// 按 LIFO 顺序执行全部延迟动作。单个动作抛出的异常被捕获并打印，其余动作继续执行。
    /// </summary>
    public void RunAll()
    {
        while (_actions.Count > 0)
        {
            var action = _actions.Pop();
            try
            {
                action.DynamicInvoke();
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                LifecycleRuntime.ReportDeferFailure(ex.InnerException);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                LifecycleRuntime.ReportDeferFailure(ex);
            }
        }
    }
}
