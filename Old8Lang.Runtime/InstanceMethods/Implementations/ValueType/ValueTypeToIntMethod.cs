using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.ValueFunctions;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.ValueType;

/// <summary>
/// LangValueType.ToInt() - 转换为整数类型
/// </summary>
public class ValueTypeToIntMethod : BaseValueTypeMethod
{
    public override string[] Names => ["ToInt", "toInt"];
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;
    public override Type? DeclaredReturnType => typeof(IntLangValue);

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        return ConvertToInt(instance);
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        // 与 ToBool / ToDouble / ToChar 保持一致：接收者先包装成语言值，再由 helper
        // 返回原生 int。此前按实例静态类型直接返回 IntLangValue 对象，但调用方的
        // 类型推断（与 GetReturnTypeInternal）也按 IntLangValue 处理，用于 int 返回值时
        // 引用被当成 int32 读走，产生与 0/1 无关的垃圾值。
        IlValueBridge.EmitLoadWrapped(instance, ilGenerator, local);

        var helperMethod = typeof(ValueTypeToIntMethod).GetMethod(nameof(ConvertToIntHelper),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        ilGenerator.Emit(OpCodes.Call, helperMethod!);
    }

    public static int ConvertToIntHelper(LangValueType type)
    {
        return ConvertToInt(type).Value;
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(int);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var langValue = ConvertToLangValueType(instance);
        var result = ConvertToInt(langValue);
        return result.Value;
    }

    private static IntLangValue ConvertToInt(LangValueType type) => LangValueConversion.ToInt(type);
}
