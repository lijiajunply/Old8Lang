using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime;

namespace Old8Lang.Compiler;

/// <summary>
/// IL 后端的同步原生调用上下文：保留编译所用宿主的原始标准库目录，并将 IL 委托/闭包绑定为可重复调用的同步回调。
/// </summary>
internal sealed class IlNativeCallContext(StandardLibraryCatalog standardLibraries) : NativeCallContext
{
    public override StandardLibraryCatalog StandardLibraries { get; } =
        standardLibraries ?? throw new ArgumentNullException(nameof(standardLibraries));

    public override bool TryBindCallback(object? rawCallback, out IBoundNativeCallback? callback)
    {
        if (rawCallback is AsyncFuncLangValue asyncFunc)
        {
            callback = new RejectedAsyncNativeCallback(asyncFunc.Ids?.Count ?? 0);
            return true;
        }

        if (!IlValueBridge.TryExtractDelegate(rawCallback, out var del) || del is null)
        {
            callback = null;
            return false;
        }

        var invokeMethod = del.GetType().GetMethod("Invoke") ?? del.Method;
        var declaredParamCount = invokeMethod.GetParameters().Length;
        if (typeof(Task).IsAssignableFrom(invokeMethod.ReturnType))
        {
            callback = new RejectedAsyncNativeCallback(declaredParamCount);
            return true;
        }

        callback = new IlBoundCallback(this, del, declaredParamCount);
        return true;
    }

    private sealed class IlBoundCallback(
        IlNativeCallContext context,
        Delegate function,
        int declaredParameterCount) : IBoundNativeCallback
    {
        public int DeclaredParameterCount { get; } = declaredParameterCount;

        public bool IsAsync => false;

        public object? Invoke()
        {
            using var scope = NativeCallContext.Push(context);
            var result = IlValueBridge.InvokeFunctionValue0(function);
            return result switch
            {
                NativeAnyLangValue nativeValue => nativeValue.GetNativeObject(),
                NullLangValue or VoidLangValue => null,
                LangValueType langValue => IlValueBridge.Unwrap(langValue),
                _ => result
            };
        }
    }
}
