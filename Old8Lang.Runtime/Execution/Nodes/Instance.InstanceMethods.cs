using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using System.Reflection.Emit;
using System.Diagnostics.CodeAnalysis;
using Old8Lang.Compiler.CodeGeneration;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// Instance 类的实例方法系统集成部分
/// </summary>
public partial class Instance
{
    private IInstanceMethod? ResolveAndOrder(Type instanceType, ExtensionMethodScope? scope,
        out List<LangExpression> orderedParameters)
    {
        orderedParameters = Ids;
        return ScopedInstanceMethodResolver.ResolveMethod(scope, instanceType, Id.IdName, Ids, null);
    }

    private static IInstanceMethod? AssignOrdered(List<LangExpression> parameters, IInstanceMethod? method,
        out List<LangExpression> orderedParameters)
    {
        orderedParameters = parameters;
        return method;
    }

    /// <summary>
    /// 尝试通过实例方法注册器执行方法
    /// </summary>
    internal bool TryExecuteInstanceMethod(LangValueType instance, VariateManager manager, [NotNullWhen(true)] out LangValueType? result)
    {
        result = null;

        // 确保实例方法系统已初始化
        InstanceMethodInitializer.EnsureInitialized();

        // 查找实例方法（使用重载解析）
        var instanceType = instance.GetType();

        // 先尝试不使用重载解析（向后兼容）；带命名参数时按声明形参名解析并重排
        var extensionScope = manager.Extensions;
        List<LangExpression> orderedParameters;
        var method = NamedArgs is { Count: > 0 }
            ? ScopedInstanceMethodResolver.ResolveMethodWithNamedArguments(
                extensionScope, [instanceType], Id.IdName, Ids, NamedArgs, null, Position, out orderedParameters)
            : ResolveAndOrder(instanceType, extensionScope, out orderedParameters);

        if (method == null)
        {
            return false;
        }

        try
        {
            var parameters = NamedArgs is { Count: > 0 }
                ? EvaluateNamedArguments(orderedParameters, manager)
                : orderedParameters;
            result = method.Execute(instance, parameters, manager, Position);
            return true;
        }
        catch (Exception ex)
        {
            // 如果是 Old8Exception，直接抛出
            if (ex is Old8Exception)
            {
                throw;
            }

            // 与各后端实例方法边界保持一致：宿主异常不能泄漏给语言层。
            if (ex is IndexOutOfRangeException)
            {
                throw new IndexError(Position, ex.Message);
            }

            if (ex is FormatException)
            {
                throw new CastError(Position, ex.Message);
            }

            // 否则包装为 RuntimeError
            throw new InvalidOperationError(Position, $"执行实例方法 '{Id.IdName}' 时发生错误: {ex.Message}");
        }
    }

    /// <summary>
    /// 尝试通过实例方法注册器生成 IL 代码
    /// </summary>
    internal bool TryGenerateInstanceMethodIl(LangExpression instance, ILGenerator ilGenerator, LocalManager local)
    {
        // 确保实例方法系统已初始化
        InstanceMethodInitializer.EnsureInitialized();

        // 获取实例类型
        Type instanceType;
        try
        {
            // 尝试从 LocalManager 获取类型信息
            if (instance is LangValueType valueType)
            {
                instanceType = valueType.GetType();
            }
            else
            {
                // 无法确定类型，返回 false
                return false;
            }
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 如果无法获取类型，返回 false
            return false;
        }

        // 查找实例方法（使用重载解析）；带命名参数时按声明形参名解析并重排
        var extensionScope = local.Interpreter?.Manager.Extensions;
        List<LangExpression> orderedParameters;
        var method = NamedArgs is { Count: > 0 }
            ? ScopedInstanceMethodResolver.ResolveMethodWithNamedArguments(
                extensionScope, [instanceType], Id.IdName, Ids, NamedArgs, local, Position, out orderedParameters)
            : ScopedInstanceMethodResolver.ResolveMethod(extensionScope, instanceType, Id.IdName, Ids, local) is { } resolved
                ? AssignOrdered(Ids, resolved, out orderedParameters)
                : AssignOrdered(Ids, null, out orderedParameters);

        if (method == null)
        {
            return false;
        }

        try
        {
            // 生成 IL 代码
            method.GenerateIl(instance, orderedParameters, ilGenerator, local, Position);
            return true;
        }
        catch (Exception ex)
        {
            // 如果是 Old8Exception，直接抛出
            if (ex is Old8Exception)
            {
                throw;
            }

            // 否则包装为 CompilerException
            throw new CompilerException($"生成实例方法 '{Id.IdName}' 的 IL 代码时发生错误: {ex.Message}", Position);
        }
    }


    private List<LangExpression> EvaluateNamedArguments(
        List<LangExpression> orderedParameters,
        VariateManager manager)
    {
        var evaluated = new Dictionary<LangExpression, LangValueType>(ReferenceEqualityComparer.Instance);
        foreach (var positional in Ids)
        {
            evaluated[positional] = positional.Accept(RuntimeVisitors.CreateInterpreter(manager));
        }

        if (NamedArgs is not null)
        {
            foreach (var named in NamedArgs)
            {
                evaluated[named.Value] = named.Value.Accept(RuntimeVisitors.CreateInterpreter(manager));
            }
        }

        return [.. orderedParameters
            .Select(expression => evaluated.TryGetValue(expression, out var value)
                ? new BridgedArgumentExpression(value)
                : expression)];
    }

    /// <summary>
    /// 重排序实例方法参数以支持命名参数
    /// </summary>
    internal List<LangExpression> ReorderInstanceMethodArguments(
        IInstanceMethod instanceMethod,
        List<LangExpression> positionalArgs,
        List<NamedArgument> namedArgs)
        => InstanceMethodArgumentBinder.Reorder(instanceMethod, positionalArgs, namedArgs, Position);
}
