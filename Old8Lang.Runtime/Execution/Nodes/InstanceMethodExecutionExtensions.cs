using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// Instance 的实例方法解析与执行扩展。
/// </summary>
public static class InstanceMethodExecutionExtensions
{
    extension(Instance call)
    {
        internal bool TryExecuteInstanceMethod(LangValueType instance, VariateManager manager,
            [NotNullWhen(true)] out LangValueType? result)
        {
            result = null;
            InstanceMethodInitializer.EnsureInitialized();

            var instanceType = instance.GetType();
            var extensionScope = manager.Extensions;
            List<LangExpression> orderedParameters;
            var method = call.NamedArgs is { Count: > 0 }
                ? ScopedInstanceMethodResolver.ResolveMethodWithNamedArguments(
                    extensionScope, [instanceType], call.Id.IdName, call.Ids, call.NamedArgs, call.Position, out orderedParameters)
                : ResolveAndOrder(call, instanceType, extensionScope, out orderedParameters);

            if (method == null)
            {
                return false;
            }

            try
            {
                var parameters = call.NamedArgs is { Count: > 0 }
                    ? EvaluateNamedArguments(call, orderedParameters, manager)
                    : orderedParameters;
                result = method.Execute(instance, parameters, manager, call.Position);
                return true;
            }
            catch (Exception ex)
            {
                if (ex is Old8Exception || (method.PropagatesCallbackThrow && ex is ILanguageThrow))
                {
                    throw;
                }

                if (ex is IndexOutOfRangeException)
                {
                    throw new IndexError(call.Position, ex.Message);
                }

                if (ex is FormatException)
                {
                    throw new CastError(call.Position, ex.Message);
                }

                throw new InvalidOperationError(call.Position, $"执行实例方法 '{call.Id.IdName}' 时发生错误: {ex.Message}");
            }
        }

        internal List<LangExpression> ReorderInstanceMethodArguments(
            IInstanceMethod instanceMethod,
            List<LangExpression> positionalArgs,
            List<NamedArgument> namedArgs)
            => InstanceMethodArgumentBinder.Reorder(instanceMethod, positionalArgs, namedArgs, call.Position);
    }

    private static IInstanceMethod? ResolveAndOrder(Instance call, Type instanceType, ExtensionMethodScope? scope,
        out List<LangExpression> orderedParameters)
    {
        orderedParameters = call.Ids;
        return ScopedInstanceMethodResolver.ResolveMethod(scope, instanceType, call.Id.IdName, call.Ids);
    }

    private static List<LangExpression> EvaluateNamedArguments(
        Instance call,
        List<LangExpression> orderedParameters,
        VariateManager manager)
    {
        var evaluated = new Dictionary<LangExpression, LangValueType>(ReferenceEqualityComparer.Instance);
        foreach (var positional in call.Ids)
        {
            evaluated[positional] = positional.Accept(RuntimeVisitors.CreateInterpreter(manager));
        }

        if (call.NamedArgs is not null)
        {
            foreach (var named in call.NamedArgs)
            {
                evaluated[named.Value] = named.Value.Accept(RuntimeVisitors.CreateInterpreter(manager));
            }
        }

        return [.. orderedParameters
            .Select(expression => evaluated.TryGetValue(expression, out var value)
                ? new BridgedArgumentExpression(value)
                : expression)];
    }
}
