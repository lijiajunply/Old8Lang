using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>处理 Set&lt;T&gt;(...) 的显式元素类型构造调用。</summary>
    private object? CreateTypedSetFromNative(object?[] args, Instruction? instruction)
    {
        if (args.Length < 1 || args[0] is not string elementType)
            throw new ArgumentError(instruction is not null ? GetPosition(instruction) : new SourcePosition(),
                "Set<T> 缺少元素类型实参");
        var values = new List<LangValueType>(args.Length - 1);
        for (var i = 1; i < args.Length; i++)
            values.Add(IlValueBridge.Wrap(args[i]));
        return Old8Lang.GlobalFunctions.Implementations.SetFunction.CreateFromArguments(
            values, elementType, instruction is not null ? GetPosition(instruction) : new SourcePosition());
    }
}
