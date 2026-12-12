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
/// List.Aggregate 方法 - 对列表元素进行聚合操作（无初始值）
/// </summary>
public class ListAggregateMethod : BaseInstanceMethod
{
    public override string[] Names => ["Aggregate", "aggregate", "Fold", "fold"];
    public override Type TargetType => typeof(ListLangValue);
    public override string[] ParameterNames => ["accumulator"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    /// <summary>
    /// 参数类型：accumulator 必须是函数
    /// </summary>
    public override Type?[]? ParameterTypes => [typeof(FuncLangValue)];

    /// <summary>
    /// 返回类型
    /// </summary>
    public override Type? DeclaredReturnType => typeof(LangValueType);

    /// <summary>
    /// 方法文档
    /// </summary>
    public override string? Documentation => "对列表元素进行聚合操作（无初始值）";

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var list = (ListLangValue)instance;
        var accumulatorParam = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));

        if (accumulatorParam is not FuncLangValue accumulator)
        {
            throw new Error.TypeError(position, $"Aggregate 方法的参数必须是函数类型，但实际是 {accumulatorParam.GetType().Name}");
        }

        if (list.Values.Count == 0)
        {
            throw new InvalidOperationException("无法对空列表进行聚合操作");
        }

        var result = list.Values[0];

        for (int i = 1; i < list.Values.Count; i++)
        {
            var tempManager = new VariateManager();
            result = accumulator.Run(tempManager, [result, list.Values[i]]);
        }

        return result;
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
        var items = VmCollectionBridge.GetItems(instance, "Aggregate");

        if (items.Count == 0)
        {
            throw new InvalidOperationException("无法对空列表进行聚合操作");
        }

        if (arguments.Length == 0)
        {
            throw new ArgumentException("Aggregate 方法需要一个累加器函数参数");
        }

        // VM 里的函数是字节码函数对象，必须经由 VM 调用，不能当 .NET 委托用。
        var accumulator = arguments[0];

        var result = items[0];

        for (int i = 1; i < items.Count; i++)
        {
            result = VmCollectionBridge.InvokeFunction(accumulator, result, items[i]);
        }

        return result;
    }
}
