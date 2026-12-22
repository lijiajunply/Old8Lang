using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

using Old8Lang.AST.Visitor;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// Len 函数 - 获取列表、数组、字符串等的长度
/// </summary>
public sealed class LenFunction : BaseGlobalFunction
{
    public override string[] Names => ["Len", "len"];
    public override string[] ParameterNames => ["value"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var value = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        if (value is ILangList list)
        {
            return new IntLangValue(list.GetLength());
        }
        throw new InvalidOperationError(position, $"{value} 不是列表类型");
    }

    /// <summary>
    /// 运行期求长度，供静态类型为 <see cref="object"/> 的 <c>Len</c> 调用。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="ExecuteInternal"/> 的解释器口径一致：语言列表 / 字符串 / 集合都按元素数，
    /// 其它类型报错。
    /// </remarks>
    public static int GetLengthDynamic(object? value)
    {
        return value switch
        {
            null => throw new InvalidOperationError(new SourcePosition(0, 0), "Null 不是列表类型"),
            string text => text.Length,
            ILangList list => list.GetLength(),
            System.Collections.ICollection collection => collection.Count,
            _ => throw new InvalidOperationError(new SourcePosition(0, 0), $"{value} 不是列表类型")
        };
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(int);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        // 与解释器/IL 共用同一口径：语言列表、字符串与集合按元素数，其它类型报错。
        return GetLengthDynamic(arguments[0]);
    }
}

/// <summary>
/// Range 函数 - 创建整数序列 [start, end)，步长为 step
/// </summary>
public sealed class RangeFunction : BaseGlobalFunction
{
    public override string[] Names => ["Range", "range"];
    public override string[] ParameterNames => ["start", "end", "step"];
    public override Type?[] ParameterTypes => [typeof(int), typeof(int), typeof(int)];
    public override Type DeclaredReturnType => typeof(int[]);
    public override string Documentation => "创建一个整数范围序列";
    public override int MinParameterCount => 3;
    public override int MaxParameterCount => 3;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var start = ToInt(values[0], position);
        var end = ToInt(values[1], position);
        var step = ToInt(values[2], position);

        var result = BuildRangeValues(start, end, step, position);
        return new ArrayLangValue(result, "int", position);
    }

    /// <summary>
    /// 运行期构建 Range 结果，供 IL 模式调用。
    /// </summary>
    public static int[] BuildIlRange(object? startValue, object? endValue, object? stepValue)
    {
        var start = Convert.ToInt32(startValue);
        var end = Convert.ToInt32(endValue);
        var step = Convert.ToInt32(stepValue);
        return [.. BuildRangeIntegers(start, end, step, new SourcePosition())];
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(int[]);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        var start = Convert.ToInt32(arguments[0]);
        var end = Convert.ToInt32(arguments[1]);
        var step = Convert.ToInt32(arguments[2]);

        var values = BuildRangeIntegers(start, end, step, new SourcePosition());
        return values.ToArray();
    }

    private static List<LangValueType> BuildRangeValues(int start, int end, int step, SourcePosition position)
    {
        var numbers = BuildRangeIntegers(start, end, step, position);
        return [.. numbers.Select(static n => (LangValueType)new IntLangValue(n))];
    }

    private static List<int> BuildRangeIntegers(int start, int end, int step, SourcePosition position)
    {
        if (step == 0)
        {
            throw new InvalidOperationError(position, "Range 的 step 不能为 0");
        }

        var result = new List<int>();
        if (step > 0)
        {
            for (int i = start; i < end; i += step)
            {
                result.Add(i);
            }
        }
        else
        {
            for (int i = start; i > end; i += step)
            {
                result.Add(i);
            }
        }

        return result;
    }

    private static int ToInt(LangValueType value, SourcePosition position)
    {
        return value switch
        {
            IntLangValue intValue => intValue.Value,
            DoubleLangValue doubleValue => (int)doubleValue.Value,
            StringLangValue stringValue when int.TryParse(stringValue.Value, out var n) => n,
            BoolLangValue boolValue => boolValue.Value ? 1 : 0,
            _ => throw new InvalidOperationError(position, $"Range 参数必须是可转换为 int 的值，实际为 {value.TypeToString()}")
        };
    }
}

/// <summary>
/// Type 函数 - 获取值的类型名称
/// </summary>
public sealed class TypeFunction : BaseGlobalFunction
{
    public override string[] Names => ["Type", "type"];
    public override string[] ParameterNames => ["value"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        return new TypeLangValue(parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager))).Accept(RuntimeVisitors.CreateInterpreter(manager));
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(string);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        return VMReflectionHelper.DescribeValueType(arguments[0]);
    }
}

/// <summary>
/// Assert 函数 - 断言两个值相等
/// </summary>
public sealed class AssertFunction : BaseGlobalFunction
{
    public override string[] Names => ["Assert", "assert"];
    public override string[] ParameterNames => ["actual", "expected"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var value = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        var value1 = parameters[1].Accept(RuntimeVisitors.CreateInterpreter(manager));

        if (!value.Equal(value1))
        {
            // AssertionError 会统一补上「断言失败: 」前缀，这里只给差异内容。
            var message = $"期望 {value1}，但得到 {value}";
            throw new AssertionError(position, message);
        }

        return new BoolLangValue(true);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(bool);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        AssertHelper.AssertValues(arguments[0], arguments[1]);
        return true;
    }
}

/// <summary>
/// ShowValues 函数 - 显示变量管理器的内容（调试用）
/// </summary>
public sealed class ShowValuesFunction : BaseGlobalFunction
{
    public override string[] Names => ["ShowValues", "showValues"];
    public override string[] ParameterNames => [];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
#if DEBUG
        manager.Interpreter.OutputProvider.WriteLine(manager.ToString());
#endif
        return new VoidLangValue();
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(void);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        // VM 模式下不支持 ShowValues,返回 null
        return null;
    }
}
