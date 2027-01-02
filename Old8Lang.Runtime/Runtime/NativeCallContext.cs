using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Testing;

namespace Old8Lang.Runtime;

/// <summary>
/// 已绑定的脚本回调：由各执行后端根据当前函数值生成，供原生模块重复调用。
/// </summary>
public interface IBoundNativeCallback
{
    /// <summary>
    /// 脚本声明的形参数量（不包含闭包捕获环境等隐藏参数）。
    /// </summary>
    int DeclaredParameterCount { get; }

    /// <summary>
    /// 调用时必须提供的参数数量（不含有默认值的参数）。
    /// </summary>
    int RequiredParameterCount { get; }

    /// <summary>
    /// 是否为异步函数。
    /// </summary>
    bool IsAsync { get; }

    /// <summary>
    /// 是否为泛型函数或生成器函数：两者都不能作为普通回调直接得到结果。
    /// </summary>
    bool IsGenericOrGenerator { get; }

    /// <summary>
    /// 同步执行无参回调并返回统一 CLR 值（无返回值时返回 <c>null</c>）；异步函数会抛出异常，避免任务被忽略。
    /// </summary>
    object? Invoke();

    /// <summary>
    /// 以指定参数同步执行回调，返回后端原始值，不做转换。
    /// </summary>
    /// <remarks>
    /// 返回值可能是语言值包装，也可能含循环引用，由调用方决定怎样读取。
    /// 异步函数返回尚未完成的任务；需要结果时使用 <see cref="InvokeAsync"/>。
    /// </remarks>
    object? InvokeRaw(params object?[] arguments);

    /// <summary>
    /// 在独立的执行状态上执行回调，返回后端原始值；宿主从其他线程触发时使用，
    /// 避免与仍在运行的脚本共用求值栈或返回值槽。闭包和全局变量仍然共享，与 <c>Task.Run</c> 一致。
    /// </summary>
    object? InvokeDetached(params object?[] arguments);

    /// <summary>
    /// 执行回调并等待其完成，返回后端原始值。
    /// </summary>
    /// <remarks>
    /// 同步函数在当前线程执行完毕；返回值是任务时同样等待。异步函数在第一个等待点之前也会占用当前线程，
    /// 之后在线程池上与其他代码并行。错误还原为原始语言错误，不会是 <see cref="AggregateException"/>。
    /// </remarks>
    Task<object?> InvokeAsync(params object?[] arguments) =>
        NativeCallbackResult.CompleteAsync(() => InvokeRaw(arguments));
}

/// <summary>
/// 原生模块等待脚本回调结果的统一入口
/// </summary>
public static class NativeCallbackResult
{
    /// <summary>
    /// 执行调用；结果是任务时等待其结束。同步抛出的错误同样保存在返回的任务中
    /// </summary>
    public static async Task<object?> CompleteAsync(Func<object?> invoke) =>
        await CallbackCompletion.CompleteAsync(invoke()).ConfigureAwait(false);
}

/// <summary>
/// 原生调用边界的同步上下文：向官方/原生模块提供当前宿主的原始标准库目录与后端回调绑定能力。
/// </summary>
public abstract class NativeCallContext
{
    private static readonly AsyncLocal<NativeCallContext?> CurrentSlot = new();

    /// <summary>
    /// 当前执行上下文活跃的原生调用上下文。
    /// </summary>
    public static NativeCallContext? Current => CurrentSlot.Value ?? Bytecode.Core.VMContext.CurrentVM?.NativeCalls;

    /// <summary>
    /// 当前执行宿主的原始标准库目录（保留对象身份用于按宿主隔离查找扩展注册表）。
    /// </summary>
    public abstract StandardLibraryCatalog StandardLibraries { get; }

    /// <summary>
    /// 当前执行上下文是否支持原生宿主注册异步挂起任务（仅真异步 VM 路径为 true）。
    /// </summary>
    public virtual bool SupportsAsyncHostSuspension => false;

    /// <summary>
    /// 当前异步执行的取消令牌；宿主挂起任务应据此感知停止请求。
    /// </summary>
    public virtual CancellationToken HostCancellationToken => CancellationToken.None;

    /// <summary>
    /// 登记一个由原生宿主调用产生的挂起任务；VM 在原生调用返回后取出并真实 await。
    /// 非异步执行上下文调用会抛出明确异常，避免同步路径静默漏等。
    /// </summary>
    public virtual void RegisterPendingHostTask(Task task)
    {
        ArgumentNullException.ThrowIfNull(task);
        throw new InvalidOperationException("当前执行上下文不支持宿主异步挂起：Gui.Run 需要真异步 VM 执行路径");
    }

    /// <summary>
    /// 取出并清空最近登记的宿主挂起任务。
    /// </summary>
    public virtual bool TryTakePendingHostTask(out Task? task)
    {
        task = null;
        return false;
    }

    /// <summary>
    /// 尝试将当前执行后端的函数值绑定为可重复调用的同步回调对象。
    /// </summary>
    /// <param name="rawCallback">脚本传入的原始函数值。</param>
    /// <param name="callback">绑定成功后的回调对象。</param>
    /// <returns>若可被当前后端识别为函数值则返回 <c>true</c>；否则返回 <c>false</c>。</returns>
    public abstract bool TryBindCallback(object? rawCallback, out IBoundNativeCallback? callback);

    /// <summary>
    /// 在当前线程压入新的原生调用上下文，返回释放时恢复前值的范围对象。
    /// </summary>
    public static IDisposable Push(NativeCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var previous = CurrentSlot.Value;
        CurrentSlot.Value = context;
        return new ContextScope(previous);
    }

    private sealed class ContextScope(NativeCallContext? previous) : IDisposable
    {
        public void Dispose() => CurrentSlot.Value = previous;
    }
}

/// <summary>
/// 解释器后端的同步原生调用上下文实现。
/// </summary>
public sealed class InterpreterNativeCallContext(VariateManager manager) : NativeCallContext
{
    public VariateManager Manager { get; } = manager ?? throw new ArgumentNullException(nameof(manager));

    public override StandardLibraryCatalog StandardLibraries => Manager.StandardLibraries;

    public override bool TryBindCallback(object? rawCallback, out IBoundNativeCallback? callback)
    {
        // 解释器上下文只绑定解释器自身和 IL 可调用值的包装，绝不通过 FuncLangValue.Run 执行 IL 委托。
        if (rawCallback is LangValueType function and (AsyncFuncLangValue or FuncLangValue) and not IlDelegateFuncLangValue)
        {
            callback = new InterpreterBoundCallback(this, function);
            return true;
        }

        callback = null;
        return false;
    }

    private sealed class InterpreterBoundCallback(
        InterpreterNativeCallContext context,
        LangValueType function) : IBoundNativeCallback
    {
        private readonly List<LangId> _parameters =
            (function is AsyncFuncLangValue asyncFunction ? asyncFunction.Ids : ((FuncLangValue)function).Ids) ?? [];

        public int DeclaredParameterCount =>
            function is IlCallableFuncLangValue ilCallable
                ? ilCallable.Callable.ParameterNames.Length
                : _parameters.Count;

        public int RequiredParameterCount =>
            function is IlCallableFuncLangValue ilCallable
                ? ilCallable.Callable.RequiredParameterCount
                : _parameters.Count(id => id.DefaultValue is null);

        public bool IsAsync { get; } = CallbackCompletion.IsAsyncFunction(function);

        public bool IsGenericOrGenerator => function switch
        {
            AsyncFuncLangValue asyncFunction => asyncFunction.IsAsyncGenerator,
            IlCallableFuncLangValue ilCallable => ilCallable.Callable.IsGeneric || ilCallable.Callable.IsGenerator,
            FuncLangValue syncFunction => syncFunction.IsGeneric || syncFunction.IsGenerator,
            _ => false
        };

        public object? Invoke() => IsAsync ? throw CallbackCompletion.AsyncNotAwaited() : UnwrapResult(Run([]));

        public object InvokeRaw(params object?[] arguments) => Run(Wrap(arguments));

        public object InvokeDetached(params object?[] arguments)
        {
            var detached = new InterpreterNativeCallContext(new VariateManager
            {
                StandardLibraries = context.StandardLibraries
            });
            return new InterpreterBoundCallback(detached, function).Run(Wrap(arguments));
        }

        private static List<LangExpression> Wrap(object?[] arguments) =>
            [.. arguments.Select(static argument => argument as LangValueType ?? LangValueType.ObjToValue(argument))];

        private LangValueType Run(List<LangExpression> arguments)
        {
            var manager = context.Manager;
            using var contextScope = NativeCallContext.Push(context);
            using var managerScope = VariateManager.PushNativeCallManager(manager);
            var prevIsReturn = manager.IsReturn;
            var prevResult = manager.Result;
            try
            {
                manager.IsReturn = false;
                manager.Result = VoidLangValue.Instance;
                return function is AsyncFuncLangValue asyncFunction
                    ? asyncFunction.RunAsync(manager, arguments)
                    : ((FuncLangValue)function).Run(manager, arguments);
            }
            finally
            {
                manager.IsReturn = prevIsReturn;
                manager.Result = prevResult;
            }
        }

        private static object? UnwrapResult(LangValueType result) => result switch
        {
            NativeAnyLangValue nativeValue => nativeValue.GetNativeObject(),
            NullLangValue or VoidLangValue => null,
            _ => LangValueType.ValueToObj(result)
        };
    }
}
