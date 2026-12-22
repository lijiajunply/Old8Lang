using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;


namespace Old8Lang.GlobalFunctions.Implementations.Reflection;

/// <summary>
/// GetTypeInfo 函数 - 获取类型的详细信息
/// </summary>
public sealed class GetTypeInfoFunction : BaseGlobalFunction
{
    public override string[] Names => ["GetTypeInfo"];
    public override string[] ParameterNames => ["typeName"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        var typeNameValue = results[0];

        if (typeNameValue is not StringLangValue stringValue)
        {
            throw new InvalidOperationError(position, "类型名必须是字符串");
        }

        var typeName = stringValue.Value;
        var template = TypeTemplate.FindType(typeName);

        if (template is null)
        {
            throw new InvalidOperationError(position, $"找不到类型: {typeName}");
        }

        var metadata = template.BuildMetadata(manager);

        // 构建类型信息字典
        return ReflectionHelper.BuildTypeInfoDictionary(template, metadata);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(DictionaryLangValue);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        var typeName = arguments[0] as string;

        if (string.IsNullOrEmpty(typeName))
        {
            throw new InvalidOperationException("类型名必须是字符串");
        }

        // 在 VM 模式下，使用 VMReflectionHelper
        var vm = Bytecode.Core.VMContext.CurrentVM;
        if (vm == null)
        {
            return new Dictionary<string, object?>();
        }

        return VMReflectionHelper.GetTypeInfo(vm, typeName);
    }
}
