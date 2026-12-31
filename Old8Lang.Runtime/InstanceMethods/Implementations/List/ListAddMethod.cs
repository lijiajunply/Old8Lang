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
        item = ValidateItem(list, item, position);
        return list.IsImmutable
            ? list.AppendImmutable(item)
            : AddMutable(list, item);
    }

    private static LangValueType ValidateItem(ListLangValue list, LangValueType item, SourcePosition position)
    {
        if (string.IsNullOrWhiteSpace(list.ElementType)) return item;
        return Old8Lang.TypeSystem.TypeChecker.ValidateAssignmentValue(list.ElementType, item, position,
            "列表元素", $"列表元素类型不匹配（期望 {list.ElementType}）");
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
            item = ValidateItem(listLangValue, item, new SourcePosition());
            if (listLangValue.IsImmutable)
                return listLangValue.AppendImmutable(item);
            lock (listLangValue.GetSyncRoot())
            {
                CapacityListRuntime.EnsureBeforeAdd(listLangValue.Values, 1);
                listLangValue.Values.Add(item);
            }

            return Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.UnwrapResult(item);
        }

        if (instance is System.Collections.IList list)
        {
            var item = arguments[0];
            var annotation = Old8Lang.Execution.NativeListElementAnnotationStore.GetElementAnnotation(list);
            if (!string.IsNullOrWhiteSpace(annotation))
            {
                var position = Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.CurrentPosition ??
                               new SourcePosition();
                var validated = Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(
                    item, annotation, "列表元素", position);
                item = validated is LangValueType langValue
                    ? Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.UnwrapResult(langValue)
                    : validated;
            }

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
