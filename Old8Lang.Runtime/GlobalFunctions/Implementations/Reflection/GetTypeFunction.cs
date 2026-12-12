using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

using Old8Lang.AST.Visitor;

namespace Old8Lang.GlobalFunctions.Implementations.Reflection;

/// <summary>
/// GetType 函数 - 从类型名获取 TypeLangValue
/// </summary>
public sealed class GetTypeFunction : BaseGlobalFunction
{
    public override string[] Names => ["GetType"];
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
            // 内建类型没有 TypeTemplate，但同样能取到类型值（GetType("int") / GetType("list")）
            if (TypeLangValue.TryResolveBuiltinTypeName(typeName, out var builtinName))
            {
                return new TypeLangValue(builtinName);
            }

            throw new InvalidOperationError(position, $"找不到类型: {typeName}");
        }

        return new TypeLangValue(template);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        // 加载类型名参数
        parameters[0].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 调用 ReflectionHelper.GetType(string)（显式指定参数签名，避免与 object.GetType() 重载歧义）
        var method = GlobalMethodInfoCache.GetMethod(
            typeof(ReflectionHelper),
            nameof(ReflectionHelper.GetType),
            [typeof(string)]);
        ilGenerator.Emit(OpCodes.Call, method!);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(TypeLangValue);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        var typeName = arguments[0] as string;

        if (string.IsNullOrEmpty(typeName))
        {
            throw new InvalidOperationException("类型名必须是字符串");
        }

        // 内建类型名归一化（int → Int），与解释器的 GetType 行为一致
        if (TypeLangValue.TryResolveBuiltinTypeName(typeName, out var builtinName))
        {
            typeName = builtinName;
            return new TypeLangValue(typeName);
        }

        // 解释器/IL 对未注册的类型名都报 INVALID_OPERATION_ERROR；虚拟机原先直接
        // 返回一个 IsClass=false 的类型值，等于把拼写错误静默吞掉，这里补上同一契约。
        var vm = Bytecode.Core.VMContext.CurrentVM;
        if (vm == null)
        {
            throw new InvalidOperationException("无法获取当前虚拟机实例");
        }

        if (!VMReflectionHelper.HasType(vm, typeName))
        {
            throw new InvalidOperationError(new SourcePosition(), $"找不到类型: {typeName}");
        }
        else if (TypeTemplate.FindType(typeName) is null)
        {
            // 与解释器/IL 一致：缺失类型立即报语言错误，而不是返回一个不可用的类型值。
            throw new InvalidOperationError(new SourcePosition(), $"找不到类型: {typeName}");
        }

        return new TypeLangValue(typeName);
    }
}
