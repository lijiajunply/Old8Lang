using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.Generic;

/// <summary>
/// ILangList.Reduce(reducer) - 归约
/// 适用于所有实现 ILangList 接口的类型
/// </summary>
public class LangListReduceMethod : BaseLangListMethod, IIlNativeValueInstanceMethod
{
    public override string[] Names => ["Reduce", "reduce"];
    public override string[] ParameterNames => ["reducer", "initialValue"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var items = GetItems(instance);
        var reducerExpr = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));

        if (reducerExpr is not FuncLangValue reducer)
        {
            throw new ArgumentException("Reduce 方法的参数必须是函数");
        }

        LangValueType accumulator;
        int startIndex;

        if (parameters.Count >= 2)
        {
            // 有初始值
            accumulator = parameters[1].Accept(RuntimeVisitors.CreateInterpreter(manager));
            startIndex = 0;
        }
        else
        {
            if (items.Count == 0)
                throw new InvalidOperationException("序列不包含任何元素");
            accumulator = items[0];
            startIndex = 1;
        }

        for (int i = startIndex; i < items.Count; i++)
        {
            var args = new List<LangExpression> { accumulator, items[i] };
            accumulator = reducer.Run(manager, args);
        }

        return accumulator;
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        IlValueBridge.EmitLoadWrapped(instance, ilGenerator, local);
        IlValueBridge.EmitLoadWrapped(parameters[0], ilGenerator, local);
        if (parameters.Count == 1)
        {
            ilGenerator.Emit(OpCodes.Call, typeof(LangListReduceMethod).GetMethod(nameof(ReduceWithoutInitialHelper))!);
        }
        else
        {
            IlValueBridge.EmitLoadWrapped(parameters[1], ilGenerator, local);
            ilGenerator.Emit(OpCodes.Call, typeof(LangListReduceMethod).GetMethod(nameof(ReduceWithInitialHelper))!);
        }
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(object);
    }

    /// <summary>IL 模式下以首元素作为初始值进行归约。</summary>
    public static object? ReduceWithoutInitialHelper(LangValueType instance, LangValueType reducer)
    {
        if (instance is not ILangList list || reducer is not FuncLangValue function)
        {
            throw new ArgumentException("Reduce 方法需要列表和函数参数");
        }

        var items = list.GetItems().ToList();
        if (items.Count == 0)
        {
            throw new InvalidOperationException("序列不包含任何元素");
        }

        var manager = new VariateManager();
        var accumulator = items[0];
        for (var i = 1; i < items.Count; i++)
        {
            accumulator = function.Run(manager, [accumulator, items[i]]);
        }

        return IlValueBridge.Unwrap(accumulator);
    }

    /// <summary>IL 模式下以显式初始值进行归约。</summary>
    public static object? ReduceWithInitialHelper(LangValueType instance, LangValueType reducer, LangValueType initialValue)
    {
        if (instance is not ILangList list || reducer is not FuncLangValue function)
        {
            throw new ArgumentException("Reduce 方法需要列表和函数参数");
        }

        var manager = new VariateManager();
        var accumulator = initialValue;
        foreach (var item in list.GetItems())
        {
            accumulator = function.Run(manager, [accumulator, item]);
        }

        return IlValueBridge.Unwrap(accumulator);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        // 获取集合元素
        List<object?> items;
        if (instance is ILangList langList)
        {
            items = langList.GetItems().Cast<object?>().ToList();
        }
        else if (instance is System.Collections.IList list)
        {
            items = list.Cast<object?>().ToList();
        }
        else
        {
            throw new ArgumentException($"实例必须实现 ILangList 接口或 IList 接口，当前类型：{instance?.GetType().Name}");
        }

        if (arguments.Length == 0)
        {
            throw new ArgumentException("Reduce 方法需要一个 reducer 参数");
        }

        // 带初值重载：以初值起算，空集合直接返回初值（与解释器/IL 一致）
        var hasInitial = arguments.Length >= 2;
        if (!hasInitial && items.Count == 0)
        {
            throw new InvalidOperationException("序列不包含任何元素");
        }

        var reducer = arguments[0];
        var vm = Bytecode.Core.VMContext.CurrentVM;
        if (vm == null)
        {
            throw new InvalidOperationException("VM 上下文未初始化");
        }

        object? accumulator;
        int startIndex;
        if (hasInitial)
        {
            accumulator = arguments[1];
            startIndex = 0;
        }
        else
        {
            accumulator = items[0];
            startIndex = 1;
        }

        for (int i = startIndex; i < items.Count; i++)
        {
            accumulator = vm.CallFunctionObject(reducer, [accumulator, items[i]]);
        }

        return accumulator;
    }
}
