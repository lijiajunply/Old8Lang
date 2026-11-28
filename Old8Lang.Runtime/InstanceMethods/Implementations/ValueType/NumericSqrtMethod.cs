using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.ValueType;

/// <summary>
/// 数值类型（int / double）的 Sqrt() 实例方法，统一与 Math.Sqrt / IL / VM 语义一致（负数抛异常）。
/// </summary>
public abstract class BaseNumericSqrtMethod : BaseInstanceMethod
{
    public override string[] Names => ["Sqrt", "sqrt"];
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;
    public override Type? DeclaredReturnType => typeof(DoubleLangValue);

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var value = instance switch
        {
            DoubleLangValue d => d.Value,
            IntLangValue i => i.Value,
            _ => throw new InvalidOperationException($"不支持对类型 {instance.TypeToString()} 调用 Sqrt()")
        };

        return new DoubleLangValue(IlNumericHelper.Sqrt(value));
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        instance.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        if (TargetType == typeof(IntLangValue))
        {
            ilGenerator.Emit(OpCodes.Conv_R8);
        }

        ilGenerator.Emit(OpCodes.Call, typeof(IlNumericHelper).GetMethod(nameof(IlNumericHelper.Sqrt))!);
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(double);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        return IlNumericHelper.Sqrt(Convert.ToDouble(instance, System.Globalization.CultureInfo.InvariantCulture));
    }
}

/// <summary>
/// int.Sqrt()
/// </summary>
public sealed class IntSqrtMethod : BaseNumericSqrtMethod
{
    public override Type TargetType => typeof(IntLangValue);
}

/// <summary>
/// double.Sqrt()
/// </summary>
public sealed class DoubleSqrtMethod : BaseNumericSqrtMethod
{
    public override Type TargetType => typeof(DoubleLangValue);
}
