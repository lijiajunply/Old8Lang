using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.GlobalFunctions.Implementations.Reflection;

/// <summary>
/// GetAllTypes 函数 - 获取所有已注册类型
/// </summary>
public sealed class GetAllTypesFunction : BaseGlobalFunction
{
    public override string[] Names => ["GetAllTypes"];
    public override string[] ParameterNames => [];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var typeNames = TypeTemplate.GetAllRegisteredTypes();
        var typeValues = typeNames
            .Select(name => new TypeLangValue(name))
            .Cast<LangValueType>()
            .ToList();

        return new ListLangValue(typeValues);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(ListLangValue);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        // 在 VM 模式下，需要从 VMContext 获取当前 VM
        var vm = Bytecode.Core.VMContext.CurrentVM;
        if (vm == null)
        {
            return new List<string>();
        }

        var classNames = VMReflectionHelper.GetAllTypeNames(vm);
        return classNames.Select(name => new TypeLangValue(name)).Cast<object>().ToList();
    }
}
