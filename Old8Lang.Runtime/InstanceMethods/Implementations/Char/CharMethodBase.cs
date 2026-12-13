using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char 无参实例方法的公共骨架：三端只保留取值、计算与结果包装的差异。
/// </summary>
public abstract class CharMethodBase : BaseInstanceMethod
{
    public override Type TargetType => typeof(CharLangValue);
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected abstract Type ReturnType { get; }

    protected abstract MethodInfo IlHelper { get; }

    protected abstract LangValueType ExecuteOnChar(char value, SourcePosition position);

    protected abstract object ExecuteOnCharInVm(char value);

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        return ExecuteOnChar(((CharLangValue)instance).Value, position);
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        instance.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        ilGenerator.Emit(OpCodes.Call, IlHelper);
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return ReturnType;
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is not char c)
        {
            throw new ArgumentException("实例必须是 Char 类型");
        }

        return ExecuteOnCharInVm(c);
    }
}