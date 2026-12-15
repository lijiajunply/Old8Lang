using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 虚拟机后端的同步原生调用上下文：持有当前执行 VM 实例与加载宿主的原始标准库目录，
/// 将 <see cref="ClosureValue"/> 与 <see cref="FunctionMetadata"/> 绑定为可同步重入的回调。
/// </summary>
internal sealed class VmNativeCallContext(VirtualMachine vm) : NativeCallContext
{
    public VirtualMachine VirtualMachine { get; } = vm ?? throw new ArgumentNullException(nameof(vm));

    public override StandardLibraryCatalog StandardLibraries => VirtualMachine.StandardLibraries;

    public override bool TryBindCallback(object? rawCallback, out IBoundNativeCallback? callback)
    {
        switch (rawCallback)
        {
            case ClosureValue closure:
            {
                var paramCount = closure.Function.Parameters.Count;
                callback = closure.Function.IsAsync
                    ? new RejectedAsyncNativeCallback(paramCount)
                    : new VmBoundCallback(this, closure, paramCount);
                return true;
            }

            case FunctionMetadata function:
            {
                var paramCount = function.Parameters.Count;
                callback = function.IsAsync
                    ? new RejectedAsyncNativeCallback(paramCount)
                    : new VmBoundCallback(this, function, paramCount);
                return true;
            }

            case AsyncFuncLangValue asyncFunc:
                callback = new RejectedAsyncNativeCallback(asyncFunc.Ids?.Count ?? 0);
                return true;

            default:
                callback = null;
                return false;
        }
    }

    private sealed class VmBoundCallback(
        VmNativeCallContext context,
        object callable,
        int declaredParameterCount) : IBoundNativeCallback
    {
        public int DeclaredParameterCount { get; } = declaredParameterCount;

        public bool IsAsync => false;

        public object? Invoke()
        {
            var previousVm = VMContext.CurrentVM;
            VMContext.CurrentVM = context.VirtualMachine;
            using var scope = NativeCallContext.Push(context);
            try
            {
                var result = context.VirtualMachine.CallCallableReentrant(callable, [], default);
                return result switch
                {
                    NativeAnyLangValue nativeValue => nativeValue.GetNativeObject(),
                    NullLangValue or VoidLangValue => null,
                    LangValueType langValue => LangValueType.ValueToObj(langValue),
                    _ => result
                };
            }
            finally
            {
                VMContext.CurrentVM = previousVm;
            }
        }
    }
}
