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

public class StringPadRightMethod : BaseInstanceMethod
{
    public override string[] Names => ["PadRight", "padRight"];
    public override Type TargetType => typeof(StringLangValue);
    public override string[] ParameterNames => ["totalWidth", "paddingChar"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var str = (StringLangValue)instance;
        var widthParam = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        if (widthParam is not IntLangValue width)
            throw new TypeError(position, $"PadRight 方法的第一个参数必须是整数类型");

        if (parameters.Count > 1)
        {
            var charParam = parameters[1].Accept(RuntimeVisitors.CreateInterpreter(manager));
            if (charParam is StringLangValue charStr && charStr.Value.Length > 0)
                return new StringLangValue(str.Value.PadRight(width.Value, charStr.Value[0]));
            else if (charParam is CharLangValue charVal)
                return new StringLangValue(str.Value.PadRight(width.Value, charVal.Value));
            throw new TypeError(position, $"PadRight 方法的第二个参数必须是字符类型");
        }

        return new StringLangValue(str.Value.PadRight(width.Value));
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        IlValueBridge.EmitLoadWrapped(instance, ilGenerator, local);
        IlValueBridge.EmitLoadWrapped(parameters[0], ilGenerator, local);
        if (parameters.Count > 1)
        {
            IlValueBridge.EmitLoadWrapped(parameters[1], ilGenerator, local);
            var helperMethod = typeof(StringPadRightMethod).GetMethod(nameof(PadRightWithCharHelper),
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
            ilGenerator.Emit(OpCodes.Call, helperMethod!);
        }
        else
        {
            var helperMethod = typeof(StringPadRightMethod).GetMethod(nameof(PadRightHelper),
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
            ilGenerator.Emit(OpCodes.Call, helperMethod!);
        }
    }

    public static string PadRightHelper(LangValueType strValue, LangValueType widthValue)
    {
        return IlHelperGuards.String(strValue).Value.PadRight(IlHelperGuards.Int(widthValue).Value);
    }

    public static string PadRightWithCharHelper(LangValueType strValue, LangValueType widthValue, LangValueType charParam)
    {
        char paddingChar = ' ';
        if (charParam is StringLangValue charStr && charStr.Value.Length > 0)
            paddingChar = charStr.Value[0];
        else if (charParam is CharLangValue charVal)
            paddingChar = charVal.Value;
        return IlHelperGuards.String(strValue).Value.PadRight(IlHelperGuards.Int(widthValue).Value, paddingChar);
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(string);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is string str && arguments.Length > 0 && arguments[0] is int or long)
        {
            int width = Convert.ToInt32(arguments[0]);
            if (arguments.Length > 1)
            {
                if (arguments[1] is char paddingChar)
                    return str.PadRight(width, paddingChar);
                if (arguments[1] is string padStr && padStr.Length > 0)
                    return str.PadRight(width, padStr[0]);
                throw new ArgumentException("PadRight 方法的第二个参数必须是字符或非空字符串");
            }
            return str.PadRight(width);
        }
        throw new ArgumentException("参数类型错误");
    }
}
