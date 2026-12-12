using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.ValueFunctions;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// ToObj 函数 - 将 JSON 字符串反序列化为对象
/// </summary>
public sealed class ToObjFunction : BaseGlobalFunction
{
    public override string[] Names => ["ToObj", "toObj"];
    public override string[] ParameterNames => ["jsonString"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);

        if (results[0] is not StringLangValue stringValue)
            throw new TypeError(parameters[0], "String", results[0].TypeToString());

        return stringValue.ToObj();
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        parameters[0].Accept(AST.Visitor.RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argType = parameters[0].Accept(new AST.Visitor.TypeInferenceVisitor(local));
        if (argType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argType);
        }

        ilGenerator.Emit(OpCodes.Call, typeof(ToObjFunction).GetMethod(nameof(ConvertRuntime))!);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(object);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        return ConvertRuntime(arguments.Length > 0 ? arguments[0] : null);
    }

    /// <summary>
    /// IL / VM 共用的 ToObj 运行期入口。
    /// 非字符串实参与解释器抛同一语言错误（TYPE_ERROR），不再返回 null 或抛 CLR 异常。
    /// </summary>
    public static object? ConvertRuntime(object? value)
    {
        if (value is not string json)
        {
            throw new TypeError(new SourcePosition(0, 0), "String", Runtime.VMReflectionHelper.DescribeValueType(value));
        }

        return JsonDeserializeFunction.DeserializeRuntime(json);
    }
}