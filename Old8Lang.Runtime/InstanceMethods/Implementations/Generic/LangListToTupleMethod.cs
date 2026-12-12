using Old8Lang.InstanceMethods.Core;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.InstanceMethods.Implementations.Generic;

/// <summary>
/// ILangList.ToTuple() - 转换为元组类型
/// </summary>
public class LangListToTupleMethod : BaseLangListMethod
{
    public override string[] Names => ["ToTuple", "toTuple"];
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;
    public override Type? DeclaredReturnType => typeof(TupleLangValue);

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        // 如果已经是 TupleLangValue，直接返回
        if (instance is TupleLangValue tupleValue)
        {
            return tupleValue;
        }

        // 否则，获取元素并创建新的 TupleLangValue
        var items = GetItems(instance);

        // 用已求值的结果直接构造元组：TupleLangValue 的 Count/ToStr/GetItems 都读 ItemValues，
        // 只塞 Elements 的元组在解释器里会被当作空元组。
        var tuple = new TupleLangValue(items.Cast<LangExpression>().ToList(), position);
        tuple.ItemValues.AddRange(items);
        return tuple;
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        IlNativeCollectionBridge.EmitBridgeCall(this, instance, parameters, ilGenerator, local);
    }

protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(TupleLangValue);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        // 在 VM 模式下，元组表示为 Tuple<object?, object?>
        // 如果已经是元组，直接返回
        if (instance?.GetType().IsGenericType == true &&
            instance.GetType().GetGenericTypeDefinition() == typeof(Tuple<,>))
        {
            return instance;
        }

        // 使用基类的辅助方法获取元素列表，再按 VM 的右嵌套编码构造并登记形状
        return VmTupleShape.FromElements(GetItemsForVM(instance).ToArray());
    }
}
