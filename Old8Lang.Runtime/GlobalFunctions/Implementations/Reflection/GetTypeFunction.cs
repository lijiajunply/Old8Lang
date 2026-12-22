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

        // 实参静态类型是值类型时先装箱：桥接入口按 object 接收，非字符串实参
        // 由 ReflectionHelper 统一报「类型名必须是字符串」，不能直接调用 string 形参
        // （那会让 GetType(123) 生成无效 IL）。
        var argumentType = parameters[0].Accept(new TypeInferenceVisitor(local));
        if (argumentType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argumentType);
        }

        var method = GlobalMethodInfoCache.GetMethod(
            typeof(ReflectionHelper),
            nameof(ReflectionHelper.GetTypeChecked),
            [typeof(object)]);
        ilGenerator.Emit(OpCodes.Call, method);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(TypeLangValue);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        // 非字符串实参与解释器/IL 同一措辞的语言错误；空串不是「实参类型错误」，
        // 继续走下方「找不到类型」路径，与解释器一致。
        if (arguments[0] is not string typeName)
        {
            throw new InvalidOperationError(new SourcePosition(), "类型名必须是字符串");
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

        var hasRegistryType = vm is Old8Lang.Runtime.IlSupport.IlVirtualMachineAdapter adapter &&
                              Old8Lang.Runtime.IlSupport.IlReflectionRegistry.Contains(adapter.Manager, typeName);
        if (!VMReflectionHelper.HasType(vm, typeName) && !hasRegistryType)
        {
            throw new InvalidOperationError(new SourcePosition(), $"找不到类型: {typeName}");
        }
        else if (TypeTemplate.FindType(typeName) is null && !hasRegistryType)
        {
            // 与解释器/IL 一致：缺失类型立即报语言错误，而不是返回一个不可用的类型值。
            throw new InvalidOperationError(new SourcePosition(), $"找不到类型: {typeName}");
        }

        return new TypeLangValue(typeName);
    }
}
