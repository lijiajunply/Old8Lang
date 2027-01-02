using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译后端的最小虚拟机适配器：为惰性序列/反射等共享全局函数提供
/// 函数对象调用与序列来源枚举上下文，不执行字节码。
/// </summary>
public sealed class IlVirtualMachineAdapter(IRuntimeContext? manager) : IVirtualMachine
{
    public IRuntimeContext? Manager => manager;

    private IModuleGlobalStore? ResolveGlobals() =>
        RuntimeGlobalWriter.CurrentGlobals ?? manager as IModuleGlobalStore;

    public object? GetGlobalVariable(string name)
    {
        if (ResolveGlobals() is not { } globals || !globals.TryGetGlobal(name, out var value) || value is null)
            return null;
        return IlValueBridge.Unwrap(value);
    }

    public IEnumerable<KeyValuePair<string, object?>> GetAllGlobalVariables()
    {
        if (ResolveGlobals() is not { } globals) return [];
        return globals.GetAllGlobals()
            .Select(pair => new KeyValuePair<string, object?>(pair.Key,
                pair.Value is null ? null : IlValueBridge.Unwrap(pair.Value)));
    }

    public object? GetConstant(int index) => null;

    public object? CallFunctionObject(object? funcObj, object?[] arguments) => funcObj switch
    {
        IlCallable callable => callable.Invoke(arguments, [], new SourcePosition()),
        IlCallableFuncLangValue callableValue => callableValue.Callable.Invoke(arguments, [], new SourcePosition()),
        Delegate function => function.DynamicInvoke(arguments),
        _ => IlDynamicIntrinsics.InvokeCallable(funcObj, arguments, [], new SourcePosition())
    };

    public async Task<object?> InvokeFunctionObjectAsync(
        object? funcObj,
        object?[] arguments,
        CancellationToken cancellationToken = default)
    {
        var result = CallFunctionObject(funcObj, arguments);
        switch (result)
        {
            case Task<object?> objectTask:
                return await objectTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            case Task task:
                await task.WaitAsync(cancellationToken).ConfigureAwait(false);
                return null;
            case Old8Lang.AST.Expression.Value.TaskLangValue taskValue:
                return IlDynamicIntrinsics.UnwrapResult(
                    await taskValue.AwaitAsync(cancellationToken).ConfigureAwait(false));
            default:
                return result;
        }
    }

    public object? ExecuteFunctionObjectInWorker(object? funcObj, object?[] arguments) =>
        CallFunctionObject(funcObj, arguments);

    public object? ExecuteFunctionAndGetResult(FunctionMetadata function, object?[] args) =>
        throw new NotSupportedException("Roslyn 后端不执行字节码函数");

    public IEnumerable<object?>? EnumerateSequenceSource(object? source) =>
        source is null ? null : IlDynamicIntrinsics.Enumerate(source);
}
