using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VirtualMachine - 函数执行入口（类型验证拆出）
/// </summary>
public partial class VirtualMachine
{
    /// <summary>
    /// 执行函数并获取结果（用于异步调用与运算符重载分发）
    /// </summary>
    public object? ExecuteFunctionAndGetResult(FunctionMetadata function, object?[] args)
    {
        return ExecuteFunctionAndGetResult(function, args, constantPool: null);
    }

    public object? ExecuteFunctionAndGetResult(
        FunctionMetadata function,
        object?[] args,
        ConstantPool? constantPool)
    {
        // worker VM 在任务线程上执行时也必须能通过 VMContext 回查自身，
        // 否则异步数据流等需要回调 VM 的全局函数会拿不到上下文。
        var previousVm = VMContext.CurrentVM;
        VMContext.CurrentVM = this;
        using var outputScope = Output is null ? null : ExecutionOutput.PushOut(Output);
        try
        {
            int stackBefore = Stack.Count;
            CallFunction(function, args, constantPool);
            return Stack.Count > stackBefore ? Stack.PopObject() : null;
        }
        finally
        {
            VMContext.CurrentVM = previousVm;
        }
    }

    public object? ExecuteClosureAndGetResult(
        FunctionMetadata function,
        object?[] args,
        ClosureEnvironment closureEnvironment,
        ConstantPool? closureConstantPool = null)
    {
        var previousVm = VMContext.CurrentVM;
        VMContext.CurrentVM = this;
        using var outputScope = Output is null ? null : ExecutionOutput.PushOut(Output);
        try
        {
            CallClosureFunction(function, args, closureEnvironment, closureConstantPool);
            return Stack.Count > 0 ? Stack.PopObject() : null;
        }
        finally
        {
            VMContext.CurrentVM = previousVm;
        }
    }
}
