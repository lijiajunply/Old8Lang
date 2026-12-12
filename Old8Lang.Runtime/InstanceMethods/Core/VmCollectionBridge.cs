using System.Collections;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// VM 模式下集合实例方法的桥接工具。
/// </summary>
/// <remarks>
/// VM 栈上存的是原生 CLR 值，而语言层的函数是字节码函数对象（ClosureValue/FunctionMetadata），
/// 不能当作 .NET 委托直接调用。这里统一两件事：
/// 1. 把集合实例还原成元素列表（兼容 ILangList、IList 与 VM 原生元组）；
/// 2. 通过 <see cref="IVirtualMachine.CallFunctionObject"/> 调用语言层函数。
/// </remarks>
internal static class VmCollectionBridge
{
    /// <summary>
    /// 取出集合实例的元素列表；不是集合时抛出参数异常。
    /// </summary>
    internal static List<object?> GetItems(object? instance, string methodName)
    {
        if (instance is ILangList langList)
        {
            return langList.GetItems().Cast<object?>().ToList();
        }

        if (instance is IList list)
        {
            return list.Cast<object?>().ToList();
        }

        if (instance is System.Runtime.CompilerServices.ITuple tuple)
        {
            return Enumerable.Range(0, tuple.Length).Select(i => tuple[i]).ToList();
        }

        throw new ArgumentException($"{methodName} 方法的实例必须是列表类型，当前类型：{instance?.GetType().Name ?? "null"}");
    }

    /// <summary>
    /// 通过当前 VM 调用语言层函数对象。
    /// </summary>
    internal static object? InvokeFunction(object? function, params object?[] arguments)
    {
        var vm = Bytecode.Core.VMContext.CurrentVM;
        if (vm == null)
        {
            throw new InvalidOperationException("VM 上下文未初始化");
        }

        return vm.CallFunctionObject(function, arguments);
    }

    /// <summary>
    /// 判断 VM 函数返回值是否为真（bool 与 BoolLangValue 都算）。
    /// </summary>
    internal static bool IsTruthy(object? value) =>
        value switch
        {
            bool native => native,
            BoolLangValue langValue => langValue.Value,
            _ => false
        };
}
