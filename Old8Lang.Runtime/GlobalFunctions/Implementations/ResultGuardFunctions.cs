using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// Result.FlatMap 的内部兼容性检查：校验回调结果的 Result 声明身份与兼容 E。
/// 仅供 Result 预置方法调用，不属于用户 API。
/// </summary>
public sealed class ResultFlatMapCompatibleFunction : BaseGlobalFunction
{
    public override string[] Names => ["__old8_result_flatmap_compatible"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        return new BoolLangValue(ResultRuntime.FlatMapCompatible(values[0], values[1]));
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        foreach (var parameter in parameters)
        {
            parameter.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var type = parameter.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (type.IsValueType)
                ilGenerator.Emit(OpCodes.Box, type);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(ResultFlatMapCompatibleFunction).GetMethod(nameof(CompatibleIl))!);
    }

    public static bool CompatibleIl(object? source, object? next) => ResultRuntime.FlatMapCompatible(source, next);

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) => typeof(bool);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        ResultRuntime.FlatMapCompatible(arguments[0], arguments[1]);
}
