using System.Diagnostics.CodeAnalysis;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 重绑定标记存在时，仅当全局槽仍指向同名函数（含重载组）或处于声明前 dual-use 赋值时，
    /// 才允许按静态索引直达异步函数。
    /// </summary>
    private bool IsAsyncGlobalBindingUsableForFunction(string funcName, FunctionMetadata hinted)
    {
        if (!_globals.TryGetValue(funcName, out var slot)) return false;
        var value = slot.Value;
        if (value is FunctionMetadata metadata)
            return string.Equals(metadata.Name, funcName, StringComparison.Ordinal);
        if (value is ClosureValue) return false;
        return !hinted.IsDecorated && IsStoredBeforeDeclaration(slot, hinted);
    }

    [DoesNotReturn]
    private void ThrowAsyncCallResolutionFailure(Instruction instruction, string funcName)
    {
        if (_globals.TryGetValue(funcName, out var slot) &&
            slot.Value is { } value &&
            value is not (FunctionMetadata or ClosureValue))
        {
            throw new TypeError(GetPosition(instruction),
                $"尝试调用非函数对象: {funcName}（类型: {DescribeValueType(value)}）");
        }

        throw new MethodNotFoundError(GetPosition(instruction), funcName);
    }

}
