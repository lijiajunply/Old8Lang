using Old8Lang.AST;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.InstanceMethods.Core;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 虚拟机 - 异步数据流回调调用
/// </summary>
public partial class VirtualMachine
{
    /// <summary>
    /// 以任务形式调用函数值：异步函数在工作虚拟机中执行，返回原生结果。
    /// </summary>
    public Task<object?> InvokeFunctionObjectAsync(
        object? funcObj,
        object?[] arguments,
        CancellationToken cancellationToken = default)
    {
        FunctionMetadata? function;
        ClosureEnvironment? closureEnvironment = null;
        ConstantPool? closureConstantPool = null;

        switch (funcObj)
        {
            case ClosureValue closure:
                function = closure.Function;
                closureEnvironment = closure.CapturedVariables;
                closureConstantPool = closure.ConstantPool;
                break;
            case FunctionMetadata metadata:
                function = metadata;
                break;
            case int index when index >= 0 && index < _bytecodeFile.Functions.Count:
                function = _bytecodeFile.Functions[index];
                break;
            default:
                return ToAsyncResult(
                    CallFunctionObject(funcObj, arguments),
                    "异步数据流的回调必须返回任务");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<object?>(cancellationToken);
        }

        _globalsState.IsConcurrent = true;

        if (!function.IsAsync)
        {
            // 非 async 包装函数（如 func wrap(x) { return workAsync(x) }）同样合法：
            // 先执行拿到返回值，再按解释器/IL 的共同契约校验它必须是任务。
            return InvokeAndAwaitTaskAsync(
                function, arguments, closureEnvironment, closureConstantPool, cancellationToken);
        }

        return Task.Run(() =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            cancellationToken.ThrowIfCancellationRequested();
            var workerVm = CreateWorkerVirtualMachine();
            var result = closureEnvironment is not null
                ? workerVm.ExecuteClosureAndGetResult(
                    function, arguments, closureEnvironment, closureConstantPool)
                : workerVm.ExecuteFunctionAndGetResult(function, arguments);
            return UnwrapToVmValue(workerVm.ConvertResultToLangValue(result));
        }, CancellationToken.None);
    }

    private async Task<object?> InvokeAndAwaitTaskAsync(
        FunctionMetadata function,
        object?[] arguments,
        ClosureEnvironment? closureEnvironment,
        ConstantPool? closureConstantPool,
        CancellationToken cancellationToken)
    {
        var result = await Task.Run(() =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            cancellationToken.ThrowIfCancellationRequested();
            var workerVm = CreateWorkerVirtualMachine();
            var raw = closureEnvironment is not null
                ? workerVm.ExecuteClosureAndGetResult(
                    function, arguments, closureEnvironment, closureConstantPool)
                : workerVm.ExecuteFunctionAndGetResult(function, arguments);
            return workerVm.ConvertResultToLangValue(raw);
        }, CancellationToken.None).ConfigureAwait(false);

        return await ToAsyncResult(result, "异步数据流的回调必须返回任务").ConfigureAwait(false);
    }

    private static Task<object?> ToAsyncResult(object? result, string message)
    {
        return result switch
        {
            Task<object?> objectTask => objectTask,
            TaskLangValue taskLangValue => IlRuntimeFunctions.ToAwaitableTask(taskLangValue),
            Task task => IlRuntimeFunctions.ToAwaitableTask(task),
            _ => throw new TypeError(new SourcePosition(),
                $"类型不匹配: {message}，但得到 {result?.GetType().Name ?? "null"}")
        };
    }
}
