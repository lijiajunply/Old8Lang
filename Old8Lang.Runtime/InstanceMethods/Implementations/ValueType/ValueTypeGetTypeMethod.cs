using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.ValueType;

/// <summary>
/// LangValueType.GetType() - 返回值的语言类型值（等价 TypeOf(value)）。
/// </summary>
/// <remarks>
/// 原先 <c>value.GetType()</c> 落到 CLR 的 <see cref="object.GetType"/>，
/// 解释器返回包装器类型名（如 <c>IntLangValue</c>），IL / 虚拟机返回宿主类型名（如 <c>Int32</c>）。
/// 统一成语言语义后，<c>.GetType().Name</c> 在三种模式下都给出
/// <c>Int</c> / <c>String</c> / <c>Bool</c> / <c>Double</c> / <c>Char</c> / 用户类名等。
/// 后端内部对 CLR 对象使用 <c>this.GetType()</c> 的代码不受影响。
/// </remarks>
public class ValueTypeGetTypeMethod : BaseValueTypeMethod
{
    public override string[] Names => ["GetType"];
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;
    public override Type? DeclaredReturnType => typeof(TypeLangValue);

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        return new TypeLangValue(instance.TypeToString());
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        Core.IlValueBridge.EmitLoadWrapped(instance, ilGenerator, local);

        var helperMethod = typeof(ValueTypeGetTypeMethod).GetMethod(nameof(ConvertToGetTypeHelper),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        ilGenerator.Emit(OpCodes.Call, helperMethod!);
    }

    public static TypeLangValue ConvertToGetTypeHelper(LangValueType value)
    {
        return new TypeLangValue(value.TypeToString());
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(TypeLangValue);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var langValue = ConvertToLangValueType(instance);
        return new TypeLangValue(langValue.TypeToString());
    }
}
