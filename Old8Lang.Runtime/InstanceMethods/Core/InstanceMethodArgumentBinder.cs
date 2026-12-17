using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>实例方法位置/命名参数重排的共享实现，解释器与 IL 使用同一套校验口径。</summary>
public static class InstanceMethodArgumentBinder
{
    public static List<LangExpression> Reorder(
        IInstanceMethod instanceMethod,
        List<LangExpression> positionalArgs,
        List<NamedArgument>? namedArgs,
        SourcePosition position)
    {
        if (namedArgs is null || namedArgs.Count == 0)
        {
            return positionalArgs;
        }

        if (instanceMethod.ParameterNames is null || instanceMethod.ParameterNames.Length == 0)
        {
            throw new ArgumentError(position,
                $"方法 '{instanceMethod.Names[0]}' 不支持命名参数");
        }

        var parameterNames = instanceMethod.ParameterNames;
        var paramSlots = new LangExpression?[parameterNames.Length];
        var parameterFilled = new bool[parameterNames.Length];

        for (var i = 0; i < positionalArgs.Count; i++)
        {
            if (i >= paramSlots.Length)
            {
                throw new ArgumentError(position,
                    $"方法 '{instanceMethod.Names[0]}' 的位置参数过多");
            }

            paramSlots[i] = positionalArgs[i];
            parameterFilled[i] = true;
        }

        foreach (var namedArg in namedArgs)
        {
            var paramIndex = Array.IndexOf(parameterNames, namedArg.Name);
            if (paramIndex == -1)
            {
                throw new ArgumentError(namedArg.Position,
                    $"方法 '{instanceMethod.Names[0]}' 没有名为 '{namedArg.Name}' 的参数");
            }

            if (parameterFilled[paramIndex])
            {
                throw new ArgumentError(namedArg.Position,
                    $"参数 '{namedArg.Name}' 已经通过位置参数提供");
            }

            paramSlots[paramIndex] = namedArg.Value;
            parameterFilled[paramIndex] = true;
        }

        for (var i = 0; i < instanceMethod.MinParameterCount; i++)
        {
            if (!parameterFilled[i])
            {
                throw new ArgumentError(position,
                    $"方法 '{instanceMethod.Names[0]}' 的必需参数 '{parameterNames[i]}' 未提供");
            }
        }

        var result = new List<LangExpression>();
        for (var i = 0; i < paramSlots.Length; i++)
        {
            if (paramSlots[i] != null) result.Add(paramSlots[i]!);
        }

        return result;
    }
}
