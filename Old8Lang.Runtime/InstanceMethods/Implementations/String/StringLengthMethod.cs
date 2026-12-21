using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.String;

/// <summary>
/// String.Length 方法 - 获取字符串长度
/// </summary>
public class StringLengthMethod : BaseInstanceMethod
{
    public override string[] Names => ["Count", "count", "Length", "length"];
    public override Type TargetType => typeof(StringLangValue);
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var str = (StringLangValue)instance;
        return new IntLangValue(str.Value.Length);
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        var instanceType = instance.Accept(new TypeInferenceVisitor(local));
        if (instanceType == typeof(string))
        {
            instance.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        }
        else
        {
            IlValueBridge.EmitLoadWrapped(instance, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Castclass, typeof(StringLangValue));
            ilGenerator.Emit(OpCodes.Callvirt, typeof(StringLangValue).GetProperty(nameof(StringLangValue.Value))!.GetMethod!);
        }
        ilGenerator.Emit(OpCodes.Callvirt, typeof(string).GetProperty(nameof(string.Length))!.GetMethod!);
    }

    /// <summary>
    /// 辅助方法：获取字符串长度
    /// </summary>
    public static IntLangValue LengthHelper(LangValueType strValue)
    {
        return new IntLangValue(IlHelperGuards.String(strValue).Value.Length);
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(int);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is string str)
        {
            return str.Length;
        }

        throw new ArgumentException("实例必须是 string 类型");
    }
}
