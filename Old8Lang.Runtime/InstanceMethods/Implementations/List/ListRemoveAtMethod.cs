using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.List;

/// <summary>
/// List.RemoveAt 方法 - 根据索引从列表中移除元素
/// </summary>
public class ListRemoveAtMethod : BaseInstanceMethod
{
    public override string[] Names => ["RemoveAt", "removeAt"];
    public override Type TargetType => typeof(ListLangValue);
    public override string[] ParameterNames => ["index"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var list = (ListLangValue)instance;
        var indexParam = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));

        if (indexParam is not IntLangValue indexValue)
        {
            throw new Error.TypeError(position, $"RemoveAt 方法的参数必须是整数类型，但实际是 {indexParam.GetType().Name}");
        }

        list.EnsureMutable("RemoveAt");
        var index = indexValue.Value;
        if (index < 0 || index >= list.Values.Count)
        {
            throw new Error.IndexError(list, index, list.Values.Count);
        }

        var removed = list.Values[index];
        list.Values.RemoveAt(index);
        return removed;
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        IlNativeCollectionBridge.EmitBridgeCall(this, instance, parameters, ilGenerator, local);
    }

protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(LangValueType);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is List<object?> list)
        {
            if (arguments[0] is not int index)
            {
                throw new ArgumentException("RemoveAt 方法的参数必须是整数类型");
            }

            // 与解释器/VM Add 的锁语义一致：范围检查与移除必须在同一把锁内，
            // 否则并发增删会让索引在检查与删除之间失效。
            lock (list)
            {
                if (index < 0 || index >= list.Count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index), $"索引 {index} 超出范围");
                }

                var removed = list[index];
                list.RemoveAt(index);
                return removed;
            }
        }

        throw new ArgumentException("实例必须是 List<object?> 类型");
    }
}
