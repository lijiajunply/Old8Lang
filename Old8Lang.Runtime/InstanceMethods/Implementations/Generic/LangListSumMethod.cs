using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.Generic;

/// <summary>
/// ILangList.Sum() - 求和
/// 适用于所有实现 ILangList 接口的类型
/// </summary>
public class LangListSumMethod : BaseLangListMethod
{
    public override string[] Names => ["Sum", "sum"];
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    /// <summary>
    /// 参数类型：无参数
    /// </summary>
    public override Type?[] ParameterTypes => [];

    /// <summary>
    /// 返回类型
    /// </summary>
    public override Type DeclaredReturnType => typeof(LangValueType);

    /// <summary>
    /// 方法文档
    /// </summary>
    public override string Documentation => "对列表中的所有元素求和";

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        return SumValues(GetItems(instance), position);
    }

    private static LangValueType SumValues(IReadOnlyList<LangValueType> items, SourcePosition position)
    {
        if (items.Any(item => item is DoubleLangValue))
        {
            double sum = 0;
            foreach (var item in items)
            {
                sum += item switch
                {
                    DoubleLangValue value => value.Value,
                    IntLangValue value => value.Value,
                    _ => throw new TypeError(item, "数值类型", item.GetType().Name)
                };
            }
            return DoubleLangValue.Create(sum, position);
        }

        var total = 0;
        foreach (var item in items)
        {
            if (item is not IntLangValue value)
                throw new TypeError(item, "数值类型", item.GetType().Name);
            try { total = checked(total + value.Value); }
            catch (OverflowException) { throw new OverflowError(position, "整数求和"); }
        }
        return IntLangValue.Create(total, position);
    }

    /// <summary>IL 模式的辅助方法：对桥接后的数值集合求和并返回原生数值。</summary>
    public static object SumHelper(LangValueType instance)
    {
        if (instance is not ILangList list)
            throw new ArgumentException($"实例必须实现 ILangList 接口，实际是 {instance.GetType().Name}");
        var position = Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
        return IlValueBridge.Unwrap(SumValues([.. list.GetItems()], position))!;
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters)
    {
        return typeof(object);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var list = new ListLangValue(GetItemsForVM(instance).Select(IlValueBridge.Wrap).ToList());
        return IlValueBridge.Unwrap(ExecuteInternal(list, [], new VariateManager(), default));
    }
}
