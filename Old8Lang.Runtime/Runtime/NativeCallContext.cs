using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.ModuleSystem.StandardLibrary;

namespace Old8Lang.Runtime;

/// <summary>
/// 已绑定的原生同步回调：由各执行后端根据当前函数值生成，供原生模块绑定重复同步调用。
/// </summary>
public interface IBoundNativeCallback
{
    /// <summary>
    /// 脚本声明的形参数量（不包含闭包捕获环境等隐藏参数）。
    /// </summary>
    int DeclaredParameterCount { get; }

    /// <summary>
    /// 是否为异步函数。
    /// </summary>
    bool IsAsync { get; }

    /// <summary>
    /// 同步执行回调并返回统一 CLR 值（无返回值时返回 <c>null</c>）。
    /// </summary>
    object? Invoke();
}

/// <summary>
/// 原生调用边界的同步上下文：向官方/原生模块提供当前宿主的原始标准库目录与后端回调绑定能力。
/// </summary>
public abstract class NativeCallContext
{
    [ThreadStatic]
    private static NativeCallContext? _current;

    /// <summary>
    /// 当前线程活跃的原生调用上下文。
    /// </summary>
    public static NativeCallContext? Current => _current;

    /// <summary>
    /// 当前执行宿主的原始标准库目录（保留对象身份用于按宿主隔离查找扩展注册表）。
    /// </summary>
    public abstract StandardLibraryCatalog StandardLibraries { get; }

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
        var previous = _current;
        _current = context;
        return new ContextScope(previous);
    }

    private sealed class ContextScope(NativeCallContext? previous) : IDisposable
    {
        public void Dispose() => _current = previous;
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
        if (rawCallback is AsyncFuncLangValue asyncFunc)
        {
            callback = new RejectedAsyncNativeCallback(asyncFunc.Ids?.Count ?? 0);
            return true;
        }

        if (rawCallback is IlCallableFuncLangValue { Callable.IsAsync: true } asyncCallable)
        {
            callback = new RejectedAsyncNativeCallback(asyncCallable.Callable.ParameterNames.Length);
            return true;
        }

        // 解释器上下文只绑定解释器自身的 FuncLangValue，绝不通过 FuncLangValue.Run 执行 IL 委托。
        if (rawCallback is FuncLangValue function and not IlDelegateFuncLangValue)
        {
            callback = new InterpreterBoundCallback(this, function);
            return true;
        }

        callback = null;
        return false;
    }

    private sealed class InterpreterBoundCallback(
        InterpreterNativeCallContext context,
        FuncLangValue function) : IBoundNativeCallback
    {
        public int DeclaredParameterCount => function.Ids?.Count ?? 0;

        public bool IsAsync => false;

        public object? Invoke()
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
                var result = function.Run(manager, []);
                return UnwrapResult(result);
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

/// <summary>
/// 用于向调用方报告异步函数元数据而不执行其函数体的占位回调。
/// </summary>
public sealed class RejectedAsyncNativeCallback(int declaredParameterCount) : IBoundNativeCallback
{
    public int DeclaredParameterCount { get; } = declaredParameterCount;

    public bool IsAsync => true;

    public object Invoke() =>
        throw new InvalidOperationException("同步原生调用上下文不支持执行异步回调");
}
