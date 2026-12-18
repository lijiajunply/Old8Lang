using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.List;

/// <summary>
/// List.AddList 方法 - 将另一个列表的所有元素添加到当前列表
/// </summary>
public class ListAddListMethod : BaseInstanceMethod
{
    public override string[] Names => ["AddList", "addList"];
    public override Type TargetType => typeof(ListLangValue);
    public override string[] ParameterNames => ["otherList"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var list = (ListLangValue)instance;
        list.EnsureMutable("AddList");
        var otherParam = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));

        if (otherParam is not ListLangValue otherList)
        {
            throw new Error.TypeError(position, $"AddList 方法的参数必须是列表类型，但实际是 {otherParam.GetType().Name}");
        }

        CapacityListRuntime.EnsureBeforeAdd(list.Values, otherList.Values.Count);
        list.Values.AddRange(otherList.Values);
        return new VoidLangValue();
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        IlNativeCollectionBridge.EmitBridgeCall(this, instance, parameters, ilGenerator, local);
    }

protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(VoidLangValue);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is ListLangValue langList)
        {
            langList.EnsureMutable("AddList");
            var otherParam = IlValueBridge.Wrap(arguments[0]);
            if (otherParam is not ListLangValue otherLangList)
            {
                throw new ArgumentException("AddList 方法的参数必须是列表类型");
            }

            lock (langList.GetSyncRoot())
            {
                CapacityListRuntime.EnsureBeforeAdd(langList.Values, otherLangList.Values.Count);
                langList.Values.AddRange(otherLangList.Values);
            }

            return new VoidLangValue();
        }

        if (instance is List<object?> list)
        {
            if (arguments[0] is not List<object?> otherList)
            {
                throw new ArgumentException("AddList 方法的参数必须是列表类型");
            }

            // 与解释器/VM Add、Clear 的锁语义一致：AddRange 扩容会读写 Count/Capacity，
            // 并发调用会抛「Source array was not long enough」或丢写。
            lock (list)
            {
                CapacityListRuntime.EnsureBeforeAdd(list, otherList.Count);
                list.AddRange(otherList);
            }

            return null;
        }

        throw new ArgumentException("实例必须是 List<object?> 类型");
    }
}
