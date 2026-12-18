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
/// List.Insert 方法 - 在指定索引处插入元素
/// </summary>
public class ListInsertMethod : BaseInstanceMethod
{
    public override string[] Names => ["Insert", "insert"];
    public override Type TargetType => typeof(ListLangValue);
    public override string[] ParameterNames => ["index", "element"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var list = (ListLangValue)instance;
        var indexParam = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        var element = parameters[1].Accept(RuntimeVisitors.CreateInterpreter(manager));

        if (indexParam is not IntLangValue indexValue)
        {
            throw new Error.TypeError(position, $"Insert 方法的第一个参数必须是整数类型，但实际是 {indexParam.GetType().Name}");
        }

        list.EnsureMutable("Insert");
        var insertIndex = Math.Max(0, Math.Min(indexValue.Value, list.Values.Count));
        CapacityListRuntime.EnsureBeforeAdd(list.Values, 1);
        list.Values.Insert(insertIndex, element);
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
        if (instance is List<object?> list)
        {
            if (arguments[0] is not int index)
            {
                throw new ArgumentException("Insert 方法的第一个参数必须是整数类型");
            }

            // 与解释器/VM Add、Clear 的锁语义一致：Count 夹取与插入必须在同一把锁内，
            // 否则并发增删会让索引在夹取与插入之间失效。
            lock (list)
            {
                CapacityListRuntime.EnsureBeforeAdd(list, 1);
                var insertIndex = Math.Max(0, Math.Min(index, list.Count));
                list.Insert(insertIndex, arguments[1]);
            }

            return null;
        }

        throw new ArgumentException("实例必须是 List<object?> 类型");
    }
}
