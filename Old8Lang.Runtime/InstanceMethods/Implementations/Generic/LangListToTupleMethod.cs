using Old8Lang.InstanceMethods.Core;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;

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

        // 使用基类的辅助方法获取元素列表
        var items = GetItemsForVM(instance);

        if (items.Count == 0)
        {
            return new Tuple<object?, object?>(null, null);
        }

        if (items.Count == 1)
        {
            return new Tuple<object?, object?>(WrapTupleElement(items[0]), null);
        }

        // 构建嵌套元组：(a, (b, (c, d)))
        // 元素本身是元组时必须包装成语言元组：否则展平会把最后一个元素元组
        // 当成嵌套脊，把 ("a", 1) 的第二个元素拆到外层。
        object? current = WrapTupleElement(items[^1]);
        for (int i = items.Count - 2; i >= 0; i--)
        {
            current = new Tuple<object?, object?>(WrapTupleElement(items[i]), current);
        }

        return current;
    }

    private static object? WrapTupleElement(object? item)
    {
        return item is not null &&
               item.GetType().IsGenericType &&
               item.GetType().GetGenericTypeDefinition() == typeof(Tuple<,>)
            ? IlValueBridge.Wrap(item)
            : item;
    }
}
