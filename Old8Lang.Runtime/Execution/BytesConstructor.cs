using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.StaticValues;

/// <summary>
/// Bytes 类的全局对象：支持 <c>Bytes(...)</c> 构造函数与 <c>Bytes.Alloc/FromUtf8/FromHex/FromBase64/FromList</c> 静态工厂。
/// </summary>
public class BytesConstructor : TaskStaticMethodWrapper
{
    internal static readonly BytesConstructor Instance = new();

    public static BytesConstructor GetInstance() => Instance;

    internal BytesConstructor()
        : base("Bytes", CreateInstance)
    {
    }

    internal static LangValueType CreateInstance(List<LangValueType> args, SourcePosition position) =>
        BytesLangValue.CreateFromArguments(args, position);

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is Instance instance)
        {
            var methodName = instance.Id.IdName;
            if (methodName is not ("Alloc" or "FromUtf8" or "FromHex" or "FromBase64" or "FromList"))
                throw new AttributeError(dotExpression.Position, methodName, "Bytes");

            var args = StaticClassNamedArguments.Evaluate(instance, "Bytes",
                expression => expression.Accept(RuntimeVisitors.CreateInterpreter(manager)));
            return BytesLangValue.InvokeStatic(methodName, args, instance.Position);
        }

        if (dotExpression is LangId memberId)
        {
            var methodName = memberId.IdName;
            if (methodName is not ("Alloc" or "FromUtf8" or "FromHex" or "FromBase64" or "FromList"))
                throw new AttributeError(dotExpression.Position, methodName, "Bytes");

            return new TaskStaticMethodWrapper(methodName,
                (args, position) => BytesLangValue.InvokeStatic(methodName, args, position));
        }

        return base.Dot(dotExpression, manager);
    }

    public override string TypeToString() => "BytesClass";

    public override string ToDisplayString() => "Bytes";
}
