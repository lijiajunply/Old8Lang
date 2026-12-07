using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>ListWithCapacity(n)：构造元素数量为 0、立即预留至少 n 个位置的列表。</summary>
public sealed class ListWithCapacityFunction : BaseGlobalFunction
{
    public override string[] Names => ["ListWithCapacity"];
    public override string[]? ParameterNames => ["n"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;
    public override string? Documentation => "构造元素数量为 0、立即预留至少 n 个位置的列表";

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var value = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        var capacity = ToCapacity(value, "ListWithCapacity 的 n", position);
        return CapacityListRuntime.CreateReserved(capacity, position);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitBoxed(parameters[0], ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(ListWithCapacityFunction).GetMethod(nameof(Build))!);
    }

    public static List<object?> Build(object? n) =>
        CapacityListRuntime.CreateNativeReserved(ToCapacity(n, "ListWithCapacity 的 n", new SourcePosition()));

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(List<object?>);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        CapacityListRuntime.CreateNativeReserved(
            ToCapacity(arguments[0], "ListWithCapacity 的 n", new SourcePosition()));

    internal static int ToCapacity(LangValueType value, string name, SourcePosition position) =>
        value is IntLangValue intValue
            ? ValidateCapacity(intValue.Value, name, position)
            : throw new ArgumentError(position,
                $"{name} 必须是整数，但得到 {value.GetType().Name}");

    internal static int ToCapacity(object? value, string name, SourcePosition position)
    {
        switch (value)
        {
            case int intValue:
                return ValidateCapacity(intValue, name, position);
            case long longValue:
                // IL/VM 的原生长整数在 int 范围内同样合法
                if (longValue < 0)
                {
                    throw new ArgumentError(position, $"{name} 不能为负数，但得到 {longValue}");
                }

                if (longValue > CapacityListRuntime.MaxListCapacity)
                {
                    throw new ArgumentError(position,
                        $"{name} 超过列表容量上限 {CapacityListRuntime.MaxListCapacity}，但得到 {longValue}");
                }

                return (int)longValue;
            default:
                throw new ArgumentError(position,
                    $"{name} 必须是整数，但得到 {value?.GetType().Name ?? "null"}");
        }
    }

    internal static int ValidateCapacity(int value, string name, SourcePosition position)
    {
        if (value < 0)
        {
            throw new ArgumentError(position, $"{name} 不能为负数，但得到 {value}");
        }

        if (value > CapacityListRuntime.MaxListCapacity)
        {
            throw new ArgumentError(position,
                $"{name} 超过列表容量上限 {CapacityListRuntime.MaxListCapacity}，但得到 {value}");
        }

        return value;
    }

    internal static void EmitBoxed(LangExpression expression, ILGenerator ilGenerator, LocalManager local)
    {
        expression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var type = expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (type.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, type);
        }
    }
}

/// <summary>
/// ListWithCapacityHint(expected, min:4)：构造元素数量为 0、创建时不分配元素数组的列表；
/// 首次追加分配 max(1, min)，其后按 expected 渐进增长。
/// </summary>
public sealed class ListWithCapacityHintFunction : BaseGlobalFunction
{
    public const int DefaultMin = 4;

    public override string[] Names => ["ListWithCapacityHint"];
    public override string[]? ParameterNames => ["expected", "min"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 2;
    public override string? Documentation => "构造延迟分配的列表，按 expected 提示渐进增长，min 为首次分配下界";

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var expectedValue = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        var expected = ListWithCapacityFunction.ToCapacity(expectedValue, "ListWithCapacityHint 的 expected", position);
        var min = DefaultMin;
        if (parameters.Count > 1)
        {
            var minValue = parameters[1].Accept(RuntimeVisitors.CreateInterpreter(manager));
            min = ListWithCapacityFunction.ToCapacity(minValue, "ListWithCapacityHint 的 min", position);
        }

        return CapacityListRuntime.CreateHinted(expected, min, position);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        ListWithCapacityFunction.EmitBoxed(parameters[0], ilGenerator, local);
        if (parameters.Count > 1)
        {
            ListWithCapacityFunction.EmitBoxed(parameters[1], ilGenerator, local);
            ilGenerator.Emit(OpCodes.Call,
                typeof(ListWithCapacityHintFunction).GetMethod(nameof(Build), [typeof(object), typeof(object)])!);
        }
        else
        {
            ilGenerator.Emit(OpCodes.Call,
                typeof(ListWithCapacityHintFunction).GetMethod(nameof(Build), [typeof(object)])!);
        }
    }

    public static List<object?> Build(object? expected) =>
        CapacityListRuntime.CreateNativeHinted(
            ListWithCapacityFunction.ToCapacity(expected, "ListWithCapacityHint 的 expected", new SourcePosition()),
            DefaultMin);

    public static List<object?> Build(object? expected, object? min) =>
        CapacityListRuntime.CreateNativeHinted(
            ListWithCapacityFunction.ToCapacity(expected, "ListWithCapacityHint 的 expected", new SourcePosition()),
            ListWithCapacityFunction.ToCapacity(min, "ListWithCapacityHint 的 min", new SourcePosition()));

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(List<object?>);

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        var expected = ListWithCapacityFunction.ToCapacity(
            arguments[0], "ListWithCapacityHint 的 expected", new SourcePosition());
        var min = arguments.Length > 1
            ? ListWithCapacityFunction.ToCapacity(arguments[1], "ListWithCapacityHint 的 min", new SourcePosition())
            : DefaultMin;
        return CapacityListRuntime.CreateNativeHinted(expected, min);
    }
}
