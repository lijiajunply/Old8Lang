using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.List;

/// <summary>
/// List.Add 方法 - 向列表中添加元素
/// </summary>
public class ListAddMethod : BaseInstanceMethod
{
    public override string[] Names => ["Add", "add"];
    public override Type TargetType => typeof(ListLangValue);
    public override string[] ParameterNames => ["item"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    /// <summary>
    /// 参数类型：item 可以是任意类型
    /// </summary>
    public override Type?[] ParameterTypes => [null]; // null 表示接受任意类型

    /// <summary>
    /// 返回类型：返回添加的元素
    /// </summary>
    public override Type DeclaredReturnType => typeof(LangValueType);

    /// <summary>
    /// 方法文档
    /// </summary>
    public override string Documentation => "向列表中添加一个元素";

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var list = (ListLangValue)instance;
        var item = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        return list.IsImmutable
            ? list.AppendImmutable(item)
            : AddMutable(list, item);
    }

    private static LangValueType AddMutable(ListLangValue list, LangValueType item)
    {
        lock (list.GetSyncRoot())
        {
            CapacityListRuntime.EnsureBeforeAdd(list.Values, 1);
            list.Values.Add(item);
        }

        return item;
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters)
    {
        return typeof(LangValueType);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is ListLangValue listLangValue)
        {
            var item = IlValueBridge.Wrap(arguments[0]);
            if (listLangValue.IsImmutable)
                return listLangValue.AppendImmutable(item);
            lock (listLangValue.GetSyncRoot())
            {
                CapacityListRuntime.EnsureBeforeAdd(listLangValue.Values, 1);
                listLangValue.Values.Add(item);
            }

            return arguments[0];
        }

        if (instance is System.Collections.IList list)
        {
            var item = arguments[0];
            lock (list)
            {
                CapacityListRuntime.EnsureBeforeAdd(list, 1);
                list.Add(item);
            }

            return item;
        }

        throw new ArgumentException("实例必须是 List 类型");
    }
}
