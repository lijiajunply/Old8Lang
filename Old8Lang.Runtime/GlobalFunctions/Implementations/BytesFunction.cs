using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// <c>Bytes(...)</c>：从长度、字节列表、UTF-8 字符串或已有 Bytes 构造不可变字节序列的全局入口。
/// 解释器通过预注册的 <c>BytesConstructor</c> 调用同一实现；IL/VM 走全局函数注册表。
/// </summary>
public sealed class BytesFunction : BaseGlobalFunction
{
    public override string[] Names => ["Bytes"];
    public override string[] ParameterNames => ["value"];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager,
        SourcePosition position)
    {
        var args = new List<LangValueType>(parameters.Count);
        foreach (var parameter in parameters)
            args.Add(parameter.Accept(RuntimeVisitors.CreateInterpreter(manager)));
        return BytesLangValue.CreateFromArguments(args, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters) => typeof(BytesLangValue);

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        var args = new List<LangValueType>(arguments.Length);
        foreach (var argument in arguments)
            args.Add(argument is LangValueType langValue ? langValue : IlValueBridge.Wrap(argument));
        return BytesLangValue.CreateFromArguments(args, new SourcePosition());
    }
}
