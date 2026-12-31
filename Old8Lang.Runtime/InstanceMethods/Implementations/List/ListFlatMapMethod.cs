using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.List;

/// <summary>
/// List.FlatMap(transform) - 对每个元素应用转换函数，然后扁平化结果
/// </summary>
public class ListFlatMapMethod : BaseInstanceMethod
{
    public override string[] Names => ["FlatMap", "flatMap"];
    public override Type TargetType => typeof(ListLangValue);
    public override string[] ParameterNames => ["transform"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var list = (ListLangValue)instance;

        if (parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager)) is not FuncLangValue transform)
        {
            throw new ArgumentError(position, "transform 参数必须是函数类型");
        }

        var result = new List<LangValueType>();

        foreach (var item in list.Values)
        {
            try
            {
                var transformed = transform.Run(manager, [item]);

                // 如果转换结果是列表，则扁平化
                if (transformed is ListLangValue transformedList)
                {
                    result.AddRange(transformedList.Values);
                }
                else
                {
                    result.Add(transformed);
                }
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // 忽略转换错误
            }
        }

        return new ListLangValue(result);
    }

    /// <summary>
    /// IL 模式的辅助方法：语义与 <see cref="ExecuteInternal"/> 一致，返回原生列表。
    /// </summary>
    public static List<object?> FlatMapHelper(LangValueType instance, LangValueType transform)
    {
        if (instance is not ListLangValue list)
        {
            throw new ArgumentException($"实例必须是列表，实际是 {instance.GetType().Name}");
        }

        if (transform is not FuncLangValue func)
        {
            throw new ArgumentException("transform 参数必须是函数类型");
        }

        var manager = new VariateManager();
        var result = new List<object?>();

        foreach (var item in list.Values)
        {
            try
            {
                var transformed = func.Run(manager, [item]);

                // 如果转换结果是列表，则扁平化
                if (transformed is ListLangValue transformedList)
                {
                    result.AddRange(transformedList.Values.Select(IlValueBridge.Unwrap));
                }
                else
                {
                    result.Add(IlValueBridge.Unwrap(transformed));
                }
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // 忽略转换错误
            }
        }

        return result;
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters)
    {
        return typeof(List<object?>);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is List<object?> list && arguments.Length > 0)
        {
            var transform = arguments[0];
            Old8Lang.Runtime.LazySequenceCallbacks.EnsureCallable(transform, "FlatMap");
            var vm = VMContext.CurrentVM!;
            var result = new List<object?>();

            foreach (var item in list)
            {
                try
                {
                    var transformed = vm.CallFunctionObject(transform, [item]);

                    // 如果转换结果是列表，则扁平化
                    if (transformed is List<object?> transformedList)
                    {
                        result.AddRange(transformedList);
                    }
                    else
                    {
                        result.Add(transformed);
                    }
                }
                catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    // 忽略转换错误
                }
            }

            return result;
        }

        throw new ArgumentException("实例必须是 List<object?> 类型");
    }
}
