using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.String;

/// <summary>
/// String 无参实例方法的公共骨架：三端只保留取值、计算与结果包装的差异。
/// </summary>
public abstract class StringMethodBase : BaseInstanceMethod
{
    public override Type TargetType => typeof(StringLangValue);
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected abstract Type ReturnType { get; }

    protected abstract MethodInfo IlHelper { get; }

    protected abstract LangValueType ExecuteOnString(string value, SourcePosition position);

    protected abstract object ExecuteOnStringInVm(string value);

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        return ExecuteOnString(((StringLangValue)instance).Value, position);
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        IlValueBridge.EmitLoadWrapped(instance, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, IlHelper);
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return ReturnType;
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is string value)
        {
            return ExecuteOnStringInVm(value);
        }

        throw new ArgumentException("实例必须是 string 类型");
    }
}