using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime;
using Old8Lang.Testing;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 虚拟机后端的同步原生调用上下文：持有当前执行 VM 实例与加载宿主的原始标准库目录，
/// 将 <see cref="ClosureValue"/> 与 <see cref="FunctionMetadata"/> 绑定为可同步重入的回调。
/// </summary>
internal sealed class VmNativeCallContext(VirtualMachine vm) : NativeCallContext
{
    public VirtualMachine VirtualMachine { get; } = vm ?? throw new ArgumentNullException(nameof(vm));

    private Task? _pendingHostTask;

    public override StandardLibraryCatalog StandardLibraries => VirtualMachine.StandardLibraries;

    public override bool SupportsAsyncHostSuspension => VirtualMachine.CanSuspendForHostTask;

    public override CancellationToken HostCancellationToken => VirtualMachine.StructuredCancellationToken;

    public override void RegisterPendingHostTask(Task task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (!SupportsAsyncHostSuspension)
        {
            Interlocked.Exchange(ref _pendingHostTask, null);
            throw new InvalidOperationException("当前执行上下文不支持宿主异步挂起：Gui.Run 需要真异步 VM 执行路径");
        }

        if (Interlocked.CompareExchange(ref _pendingHostTask, task, null) is not null)
        {
            throw new InvalidOperationException("当前执行上下文已有尚未等待的宿主挂起任务");
        }
    }

    public override bool TryTakePendingHostTask(out Task? task)
    {
        task = Interlocked.Exchange(ref _pendingHostTask, null);
        return task is not null;
    }

    public override bool TryBindCallback(object? rawCallback, out IBoundNativeCallback? callback)
    {
        switch (rawCallback)
        {
            case ClosureValue closure:
                callback = new VmBoundCallback(this, closure, closure.Function);
                return true;

            case FunctionMetadata function:
                callback = new VmBoundCallback(this, function, function);
                return true;

            default:
                callback = null;
                return false;
        }
    }

    private sealed class VmBoundCallback(
        VmNativeCallContext context,
        object callable,
        FunctionMetadata function) : IBoundNativeCallback
    {
        public int DeclaredParameterCount => function.Parameters.Count;

        public int RequiredParameterCount => function.Parameters
            .Where((_, index) => !function.HasDefaultValueAt(index))
            .Count();

        public bool IsAsync => function.IsAsync;

        public bool IsGenericOrGenerator => function.IsGenerator;

        public object? Invoke() => IsAsync ? throw CallbackCompletion.AsyncNotAwaited() : InvokeRaw() switch
        {
            NativeAnyLangValue nativeValue => nativeValue.GetNativeObject(),
            NullLangValue or VoidLangValue => null,
            LangValueType langValue => LangValueType.ValueToObj(langValue),
            var result => result
        };

        public object? InvokeDetached(params object?[] arguments)
        {
            try
            {
                return context.VirtualMachine.ExecuteFunctionObjectInWorker(callable, arguments);
            }
            catch (VmException ex)
            {
                // 宿主不认识虚拟机的抛出载体，换成三个后端共用的形式，保留原始错误或抛出值。
                if (ex.Value is ErrorLangValue error) LangErrorBridge.FoldPendingVmThrowPosition(error);
                throw ThrownExceptionRuntime.ToException(ex.Value ?? NullLangValue.Instance, default);
            }
        }

        public object? InvokeRaw(params object?[] arguments)
        {
            var previousVm = VMContext.CurrentVM;
            VMContext.CurrentVM = context.VirtualMachine;
            using var scope = NativeCallContext.Push(context);
            try
            {
                return context.VirtualMachine.CallCallableReentrant(callable, arguments, default);
            }
            finally
            {
                VMContext.CurrentVM = previousVm;
            }
        }
    }
}
