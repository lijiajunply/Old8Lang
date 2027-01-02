using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// Instance 的全局函数解析与执行扩展。
/// </summary>
public static class InstanceGlobalFunctionExtensions
{
    extension(Instance instance)
    {
        internal bool TryExecuteGlobalFunction(VariateManager manager, [NotNullWhen(true)] out LangValueType? result)
        {
            if ((manager.GetValue(instance.Id) is { } existing && !IsPreRegisteredBuiltinObject(existing)) ||
                manager.GetAny(instance.Id) is not null)
            {
                result = null;
                return false;
            }

            GlobalFunctionInitializer.EnsureInitialized();

            var overloadGroup = GlobalFunctionRegistry.Instance.GetOverloadGroup(instance.Id.IdName);
            if (overloadGroup is not null)
            {
                List<LangExpression> orderedArgs;
                if (instance.NamedArgs is { Count: > 0 })
                {
                    var firstOverload = overloadGroup.Overloads.FirstOrDefault();
                    if (firstOverload == null)
                    {
                        result = null;
                        return false;
                    }

                    orderedArgs = instance.ReorderGlobalFunctionArguments(firstOverload, instance.Ids, instance.NamedArgs, instance.Position);
                }
                else
                {
                    orderedArgs = instance.Ids;
                }

                var globalFunc = instance.ResolveOverloadForInterpreter(overloadGroup, orderedArgs, manager);
                if (globalFunc is not null)
                {
                    try
                    {
                        result = globalFunc.Execute(orderedArgs, manager, instance.Position);
                        return true;
                    }
                    catch (Old8Exception)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationError(instance.Position,
                            $"调用全局函数 {instance.Id.IdName} 时发生错误: {ex.Message}");
                    }
                }
            }

            result = null;
            return false;
        }

        internal List<LangExpression> ReorderGlobalFunctionArguments(
            IGlobalFunction globalFunc,
            List<LangExpression> positionalArgs,
            List<NamedArgument> namedArgs,
            SourcePosition callPosition)
        {
            if (globalFunc.ParameterNames is null || globalFunc.ParameterNames.Length == 0)
            {
                throw new ArgumentError(callPosition,
                    $"全局函数 '{globalFunc.Names[0]}' 不支持命名参数。该函数只能使用位置参数调用。");
            }

            var parameterNames = globalFunc.ParameterNames;
            instance.ValidateNamedArguments(namedArgs);

            var paramSlots = new LangExpression?[parameterNames.Length];
            var parameterFilled = new bool[parameterNames.Length];

            for (int i = 0; i < positionalArgs.Count; i++)
            {
                if (i >= parameterNames.Length)
                {
                    throw new ArgumentError(callPosition,
                        $"全局函数 '{globalFunc.Names[0]}' 期望最多 {parameterNames.Length} 个参数，但位置参数提供了 {positionalArgs.Count} 个");
                }

                paramSlots[i] = positionalArgs[i];
                parameterFilled[i] = true;
            }

            foreach (var namedArg in namedArgs)
            {
                int paramIndex = Array.IndexOf(parameterNames, namedArg.Name);
                if (paramIndex == -1)
                {
                    throw new ArgumentError(namedArg.Position,
                        $"全局函数 '{globalFunc.Names[0]}' 没有名为 '{namedArg.Name}' 的参数。可用的参数名称: {string.Join(", ", parameterNames)}");
                }

                if (parameterFilled[paramIndex])
                {
                    throw new ArgumentError(namedArg.Position,
                        $"参数 '{namedArg.Name}' 已经通过位置参数提供，不能重复指定");
                }

                paramSlots[paramIndex] = namedArg.Value;
                parameterFilled[paramIndex] = true;
            }

            int requiredCount = globalFunc.MinParameterCount;
            for (int i = 0; i < requiredCount; i++)
            {
                if (!parameterFilled[i])
                {
                    throw new ArgumentError(callPosition,
                        $"全局函数 '{globalFunc.Names[0]}' 的必需参数 '{parameterNames[i]}' (第{i + 1}个参数) 未提供值");
                }
            }

            var result = new List<LangExpression>();
            for (int i = 0; i < paramSlots.Length; i++)
            {
                if (paramSlots[i] is not null)
                {
                    result.Add(paramSlots[i]!);
                }
                else if (i < requiredCount)
                {
                    throw new ArgumentError(callPosition,
                        $"内部错误：全局函数 '{globalFunc.Names[0]}' 的参数槽位 {i} 未被填充");
                }
            }

            return result;
        }

        internal void ValidateNamedArguments(List<NamedArgument> namedArgs)
        {
            var seenNames = new HashSet<string>();
            foreach (var namedArg in namedArgs.Where(namedArg => !seenNames.Add(namedArg.Name)))
            {
                throw new ArgumentError(namedArg.Position,
                    $"命名参数 '{namedArg.Name}' 重复指定");
            }
        }

        internal IGlobalFunction? ResolveOverloadForInterpreter(
            OverloadGroup overloadGroup,
            List<LangExpression> parameters,
            VariateManager manager)
        {
            if (overloadGroup.Overloads.Count == 0)
                return null;

            if (overloadGroup.Overloads.Count == 1)
                return overloadGroup.Overloads[0];

            var paramValues = parameters.Select(p => p.Accept(RuntimeVisitors.CreateInterpreter(manager))).ToList();
            var paramTypes = paramValues.Select(OverloadResolver.GetRuntimeValueType).ToList();

            var candidates = new List<(IGlobalFunction func, int score)>();
            foreach (var overload in overloadGroup.Overloads)
            {
                var score = OverloadResolver.CalculateTotalMatchScore(overload, paramTypes);
                if (score >= 0)
                {
                    candidates.Add((overload, score));
                }
            }

            if (candidates.Count == 0)
            {
                foreach (var overload in overloadGroup.Overloads)
                {
                    if (OverloadResolver.CanAcceptParameters(overload, paramTypes))
                    {
                        return overload;
                    }
                }

                return null;
            }

            return candidates.OrderByDescending(c => c.score).First().func;
        }
    }

    private static bool IsPreRegisteredBuiltinObject(LangValueType value) => value is
        AssertClassLangValue or TaskClassLangValue or ThreadClassLangValue or DateTimeClassLangValue or TimeSpanClassLangValue or
        TaskSchedulerClassLangValue or TestRunnerClassLangValue or MockLibClassLangValue or
        BytesConstructor or CancellationTokenSourceConstructor or TaskCompletionSourceConstructor;
}
