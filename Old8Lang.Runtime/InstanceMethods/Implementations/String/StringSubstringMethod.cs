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
/// String.Substring 方法 - 获取子字符串
/// </summary>
public class StringSubstringMethod : BaseInstanceMethod
{
    public override string[] Names => ["Substring", "substring", "Substr", "substr"];
    public override Type TargetType => typeof(StringLangValue);
    public override string[] ParameterNames => ["start", "length"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 2;

    /// <summary>
    /// 返回类型：string
    /// </summary>
    public override Type? DeclaredReturnType => typeof(StringLangValue);

    /// <summary>
    /// 方法文档
    /// </summary>
    public override string? Documentation => "获取从指定位置开始、指定长度的子字符串";

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var str = (StringLangValue)instance;
        var startValue = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));

        if (startValue is not IntLangValue start)
        {
            throw new TypeError(position, $"Substring 方法的第一个参数必须是整数类型，但实际是 {startValue.GetType().Name}");
        }

        if (start.Value < 0 || start.Value > str.Value.Length)
        {
            throw new ArgumentError(position, $"起始索引 {start.Value} 超出范围 [0, {str.Value.Length}]");
        }

        // 如果提供了长度参数
        if (parameters.Count > 1)
        {
            var lengthValue = parameters[1].Accept(RuntimeVisitors.CreateInterpreter(manager));
            if (lengthValue is not IntLangValue length)
            {
                throw new TypeError(position, $"Substring 方法的第二个参数必须是整数类型，但实际是 {lengthValue.GetType().Name}");
            }

            if (length.Value < 0 || start.Value + length.Value > str.Value.Length)
            {
                throw new ArgumentError(position, $"长度 {length.Value} 超出范围");
            }

            return new StringLangValue(str.Value.Substring(start.Value, length.Value));
        }

        // 只有起始索引，截取到末尾
        return new StringLangValue(str.Value.Substring(start.Value));
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        // 加载字符串实例
        IlValueBridge.EmitLoadWrapped(instance, ilGenerator, local);

        // 加载起始索引
        IlValueBridge.EmitLoadWrapped(parameters[0], ilGenerator, local);

        if (parameters.Count > 1)
        {
            // 加载长度
            IlValueBridge.EmitLoadWrapped(parameters[1], ilGenerator, local);

            var helperMethod = typeof(StringSubstringMethod).GetMethod(nameof(SubstringWithLengthHelper),
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
            ilGenerator.Emit(OpCodes.Call, helperMethod!);
        }
        else
        {
            var helperMethod = typeof(StringSubstringMethod).GetMethod(nameof(SubstringHelper),
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
            ilGenerator.Emit(OpCodes.Call, helperMethod!);
        }
    }

    /// <summary>
    /// 辅助方法：获取子字符串（只有起始索引）
    /// </summary>
    public static string SubstringHelper(LangValueType strValue, LangValueType startValue)
    {
        var str = IlHelperGuards.String(strValue);
        var start = IlHelperGuards.Int(startValue);
        if (start.Value < 0 || start.Value > str.Value.Length)
        {
            throw new ArgumentError(UnknownPosition, $"起始索引 {start.Value} 超出范围 [0, {str.Value.Length}]");
        }

        return str.Value.Substring(start.Value);
    }

    /// <summary>
    /// 辅助方法：获取子字符串（带长度）
    /// </summary>
    public static string SubstringWithLengthHelper(LangValueType strValue, LangValueType startValue, LangValueType lengthValue)
    {
        var str = IlHelperGuards.String(strValue);
        var start = IlHelperGuards.Int(startValue);
        var length = IlHelperGuards.Int(lengthValue);
        if (start.Value < 0 || start.Value > str.Value.Length)
        {
            throw new ArgumentError(UnknownPosition, $"起始索引 {start.Value} 超出范围 [0, {str.Value.Length}]");
        }

        if (length.Value < 0 || start.Value + length.Value > str.Value.Length)
        {
            throw new ArgumentError(UnknownPosition, $"长度 {length.Value} 超出范围");
        }

        return str.Value.Substring(start.Value, length.Value);
    }

    // 字节码/IL 辅助方法拿不到调用点源码位置，用未知位置保持结构化错误码。
    private static SourcePosition UnknownPosition => new(0, 0);

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(string);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is not string str || arguments.Length == 0 || arguments[0] is not int start)
        {
            throw new ArgumentException("实例必须是 string 类型");
        }

        if (start < 0 || start > str.Length)
        {
            throw new ArgumentError(UnknownPosition, $"起始索引 {start} 超出范围 [0, {str.Length}]");
        }

        if (arguments.Length > 1)
        {
            if (arguments[1] is not int length)
            {
                throw new ArgumentException("长度必须是整数类型");
            }

            if (length < 0 || start + length > str.Length)
            {
                throw new ArgumentError(UnknownPosition, $"长度 {length} 超出范围");
            }

            return str.Substring(start, length);
        }

        return str.Substring(start);
    }
}
