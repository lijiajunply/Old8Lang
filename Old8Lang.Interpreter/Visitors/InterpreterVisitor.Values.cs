using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.AsyncGeneration;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;
using Old8Lang.Syntax;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// InterpreterVisitor - Value 节点的 Visit 方法实现
/// </summary>
public partial class InterpreterVisitor
{
    /// <summary>
    /// 访问 IntLangValue 节点
    /// </summary>
    public LangValueType VisitIntLangValue(IntLangValue node)
    {
        // 值类型节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 DoubleLangValue 节点
    /// </summary>
    public LangValueType VisitDoubleLangValue(DoubleLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 StringLangValue 节点
    /// </summary>
    public LangValueType VisitStringLangValue(StringLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 BoolLangValue 节点
    /// </summary>
    public LangValueType VisitBoolLangValue(BoolLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 CharLangValue 节点
    /// </summary>
    public LangValueType VisitCharLangValue(CharLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 NullLangValue 节点
    /// </summary>
    public LangValueType VisitNullLangValue(NullLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 VoidLangValue 节点
    /// </summary>
    public LangValueType VisitVoidLangValue(VoidLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 ArrayLangValue 节点
    /// </summary>
    public LangValueType VisitArrayLangValue(ArrayLangValue node)
    {
        // 含展开元素时长度在运行期才确定，按展开后的元素重建数组。
        if (node.Values.Any(element => element is SpreadElementExpression))
        {
            var items = new List<LangValueType>();
            foreach (var element in node.Values)
            {
                if (element is SpreadElementExpression spread)
                    SpreadRuntime.AppendValueList(items, spread.Expression.Accept(this));
                else
                    items.Add(element.Accept(this));
            }

            return new ArrayLangValue(items, node.ElementType, node.Position);
        }

        // 完整迁移自 ArrayLangValue.Run()
        // 执行数组中的表达式并返回自身
        for (var i = 0; i < node.Values.Count; i++)
            node.RunResult[i] = node.Values[i].Accept(this);
        return node;
    }

    /// <summary>
    /// 访问 ListLangValue 节点
    /// </summary>
    public LangValueType VisitListLangValue(ListLangValue node)
    {
        // 含展开元素时按展开后的元素重建列表（左到右单次求值，浅拷贝）。
        if (node.Value.Any(expr => expr is SpreadElementExpression))
        {
            var items = new List<LangValueType>();
            foreach (var expr in node.Value)
            {
                if (expr is SpreadElementExpression spread)
                    SpreadRuntime.AppendValueList(items, spread.Expression.Accept(this));
                else
                    items.Add(expr.Accept(this));
            }

            return new ListLangValue(items, node.ElementType, node.Position);
        }

        // 完整迁移自 ListLangValue.Run()
        // 只有当Values为空且Value中有表达式时才需要执行，且没有被手动清空过
        if (node.Values.Count == 0 && node.Value.Count > 0 && !IsListCleared(node))
        {
            foreach (var expr in node.Value)
                node.Values.Add(expr.Accept(this));
        }

        return node;
    }

    /// <summary>
    /// 展开元素只能由数组/列表字面量消费，不应被单独求值。
    /// </summary>
    public LangValueType VisitSpreadElementExpression(SpreadElementExpression node) =>
        throw new InvalidOperationError(node, "展开元素 '...' 只能出现在数组或列表字面量中");

    /// <summary>
    /// 检查列表是否被清空（通过反射访问私有字段）
    /// </summary>
    private static bool IsListCleared(ListLangValue list)
    {
        var field = typeof(ListLangValue).GetField("HasBeenCleared",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        return field is not null && (bool)field.GetValue(list)!;
    }

    /// <summary>
    /// 访问 DictionaryLangValue 节点
    /// </summary>
    /// <remarks>
    /// 字典字面量中的重复键按「最后写入胜出」处理，与 IL / VM 的 <c>dict[key] = value</c> 一致：
    /// 字典里只保留一个条目，取值为最后出现的那个。旧实现直接追加，
    /// 导致 Count 把重复键算两次，而按键取值命中的却是第一个值。
    /// 保留首次出现的位置，与 .NET Dictionary 设置已有键时保持插入顺序的行为一致。
    /// </remarks>
    public LangValueType VisitDictionaryLangValue(DictionaryLangValue node)
    {
        // 完整迁移自 DictionaryLangValue.Run()
        // 清空之前的值，避免重复添加
        var pending = node.Tuples.ToList();
        node.Tuples.Clear();
        node.Value.Clear();

        foreach (var tuple in pending)
        {
            tuple.Accept(this);
            var key = tuple.Get(0);
            var value = tuple.Get(1);

            var existing = node.Value.FindIndex(entry => entry.Key.Equal(key));
            if (existing >= 0)
            {
                node.Value[existing] = (key, value);
                node.Tuples[existing] = tuple;
                continue;
            }

            node.Value.Add((key, value));
            node.Tuples.Add(tuple);
        }

        return node;
    }

    /// <summary>
    /// 访问 TupleLangValue 节点
    /// </summary>
    public LangValueType VisitTupleLangValue(TupleLangValue node)
    {
        // 完整迁移自 TupleLangValue.Run()
        // 清空之前的值
        node.ItemValues.Clear();
        
        // 运行所有元素
        foreach (var element in node.Elements)
        {
            var result = element.Accept(this);
            node.ItemValues.Add(result);
        }

        return node;
    }

    /// <summary>
    /// 访问 RangeLangValue 节点
    /// </summary>
    public LangValueType VisitRangeLangValue(RangeLangValue node)
    {
        var start = (node.Start?.Accept(this) as ILiteralSyntax)?.LiteralValue;
        var end = (node.End?.Accept(this) as ILiteralSyntax)?.LiteralValue;
        var step = node.Step is null ? 1 : (node.Step.Accept(this) as IntLangValue)?.Value;
        var range = RangeLangValue.CreateRange(start, end, step, node.IncludeStart, node.IncludeEnd, node.Position);

        return range is char[] characters
            ? new ArrayLangValue(characters.Select(value => (LangValueType)new CharLangValue(value)).ToList())
            : new ArrayLangValue(((int[])range).Select(value => (LangValueType)new IntLangValue(value)).ToList());
    }

    /// <summary>
    /// 访问 SliceLangValue 节点
    /// </summary>
    public LangValueType VisitSliceLangValue(SliceLangValue node)
    {
        // 完整迁移自 SliceLangValue.Run()
        // 切片表达式
        var value = node.Id.Accept(this);
        var start1 = node.Start?.Accept(this);
        var end1 = node.End?.Accept(this);
        var step1 = node.Step?.Accept(this);

        if (value is not ILangList list)
            throw new InvalidOperationError(node, $"类型 '{value.GetType().Name}' 不支持切片操作");

        var length = list.GetLength();
        var stepValue = step1?.GetValue<int>() ?? 1;

        // 如果步长为0，抛出错误
        if (stepValue == 0)
            throw new InvalidOperationError(node, "切片步长不能为0");

        // 处理负数步长
        int startValue, endValue;
        if (stepValue > 0)
        {
            // 正向切片
            startValue = start1?.GetValue<int>() ?? 0;
            endValue = end1?.GetValue<int>() ?? length;
        }
        else
        {
            // 反向切片
            startValue = start1?.GetValue<int>() ?? length - 1;
            endValue = end1?.GetValue<int>() ?? -1;
        }

        return list.Slice(startValue, endValue, stepValue);
    }

    /// <summary>
    /// 访问 Instance 节点
    /// </summary>
    private List<LangExpression> ExpandSpreadArguments(List<LangExpression> arguments)
    {
        if (!CallSpreadRuntime.HasSpread(arguments)) return arguments;
        var expanded = new List<LangExpression>();
        foreach (var argument in arguments)
        {
            if (argument is SpreadElementExpression spread)
            {
                var value = spread.Expression.Accept(this);
                expanded.AddRange(CallSpreadRuntime.ExtractValues(value, spread.Position));
            }
            else
            {
                expanded.Add(argument.Accept(this));
            }
        }
        return expanded;
    }
}



public partial class InterpreterVisitor
{
    private static void AttachBusinessErrorState(AnyLangValue instance, TypeTemplate template)
    {
        if (BusinessErrorRuntime.TryGetInfo(template, out var info))
            BusinessErrorRuntime.Attach(instance, info);
    }
}
