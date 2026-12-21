using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.String;

/// <summary>
/// String.Substring(start) - 从指定位置开始获取子串到末尾（单参数版本）
/// </summary>
public class StringSubstringOneParamMethod : BaseInstanceMethod
{
    public override string[] Names => ["Substring", "substring"];
    public override Type TargetType => typeof(StringLangValue);
    public override string[]? ParameterNames => ["start"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    /// <summary>
    /// 参数类型：start 必须是 int
    /// </summary>
    public override Type?[]? ParameterTypes => [typeof(IntLangValue)];

    /// <summary>
    /// 返回类型：string
    /// </summary>
    public override Type? DeclaredReturnType => typeof(StringLangValue);

    /// <summary>
    /// 方法文档
    /// </summary>
    public override string? Documentation => "从指定位置开始获取子字符串到末尾";

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var str = (StringLangValue)instance;
        var startParam = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));

        if (startParam is not IntLangValue start)
        {
            throw new TypeError(position, "int", startParam.TypeToString());
        }

        if (start.Value < 0 || start.Value > str.Value.Length)
        {
            throw new ArgumentError(position, $"起始索引 {start.Value} 超出范围 [0, {str.Value.Length}]");
        }

        return new StringLangValue(str.Value.Substring(start.Value));
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        IlValueBridge.EmitLoadWrapped(instance, ilGenerator, local);
        IlValueBridge.EmitLoadWrapped(parameters[0], ilGenerator, local);

        var helperMethod = typeof(StringSubstringOneParamMethod).GetMethod(nameof(SubstringHelper),
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
        ilGenerator.Emit(OpCodes.Call, helperMethod!);
    }

    public static string SubstringHelper(LangValueType strValue, LangValueType startValue)
    {
        var str = IlHelperGuards.String(strValue);
        var start = IlHelperGuards.Int(startValue);
        if (start.Value < 0 || start.Value > str.Value.Length)
        {
            throw new ArgumentError(new SourcePosition(0, 0), $"起始索引 {start.Value} 超出范围 [0, {str.Value.Length}]");
        }

        return str.Value.Substring(start.Value);
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(string);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is string str && arguments[0] is int start)
        {
            if (start < 0 || start > str.Length)
            {
                throw new ArgumentError(new SourcePosition(0, 0), $"起始索引 {start} 超出范围 [0, {str.Length}]");
            }

            return str.Substring(start);
        }

        throw new ArgumentException("参数类型不匹配");
    }
}
