using Old8Lang.AST;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译后端的重载候选描述：记录形参元数据与具体调用入口，
/// 由 <see cref="IlOverloadResolver"/> 在运行期按实参数量与类型打分选择。
/// </summary>
public sealed class IlOverloadCandidate
{
    public IlOverloadCandidate(
        string[] parameterNames,
        string?[] parameterTypes,
        bool[] optional,
        bool hasParams,
        bool isGeneric,
        Func<IlCallArguments, object?> invoker)
    {
        ParameterNames = parameterNames;
        ParameterTypes = parameterTypes;
        Optional = optional;
        HasParams = hasParams;
        IsGeneric = isGeneric;
        Invoker = invoker;
    }

    public string[] ParameterNames { get; }
    public string?[] ParameterTypes { get; }
    public bool[] Optional { get; }
    public bool HasParams { get; }
    public bool IsGeneric { get; }
    public Func<IlCallArguments, object?> Invoker { get; }
}

/// <summary>
/// Roslyn 转译后端的运行期重载决议：与 VM/解释器口径保持一致，
/// 优先精确类型匹配，其次无损数值放宽，最后才回退泛型候选。
/// </summary>
public static class IlOverloadResolver
{
    public static object? Invoke(
        string name,
        SourcePosition position,
        IlOverloadCandidate[] candidates,
        IlCallArguments call)
    {
        IlOverloadCandidate? best = null;
        var bestScore = int.MinValue;
        var arityMatched = false;
        foreach (var candidate in candidates)
        {
            if (!TryBind(candidate, call, out var bound))
            {
                continue;
            }

            arityMatched = true;
            if (!TryScore(candidate, bound, call, out var score))
            {
                continue;
            }

            if (score > bestScore)
            {
                best = candidate;
                bestScore = score;
            }
        }

        if (best is not null)
        {
            return best.Invoker(call);
        }

        if (!arityMatched)
        {
            throw new Error.ArgumentError(position,
                $"函数 '{name}' 参数数量不匹配：提供了 {call.Positional.Length + call.Named.Length} 个参数");
        }

        throw new Error.TypeError(position, "匹配的重载形参类型", DescribeArguments(call),
            $"函数 '{name}' 没有匹配的重载");
    }

    private static bool TryBind(IlOverloadCandidate candidate, IlCallArguments call, out object?[] bound)
    {
        var parameterCount = candidate.ParameterNames.Length;
        bound = new object?[parameterCount];
        var provided = new bool[parameterCount];
        var positionalCount = call.Positional.Length;

        if (!candidate.HasParams && positionalCount > parameterCount)
        {
            bound = [];
            return false;
        }

        var limit = candidate.HasParams
            ? Math.Min(positionalCount, Math.Max(0, parameterCount - 1))
            : positionalCount;
        for (var index = 0; index < limit; index++)
        {
            bound[index] = call.Positional[index];
            provided[index] = true;
        }

        if (candidate.HasParams && positionalCount >= parameterCount)
        {
            var rest = new object?[Math.Max(0, positionalCount - (parameterCount - 1))];
            for (var index = 0; index < rest.Length; index++)
            {
                rest[index] = call.Positional[(parameterCount - 1) + index];
            }

            if (parameterCount > 0)
            {
                bound[parameterCount - 1] = rest;
                provided[parameterCount - 1] = true;
            }
        }

        foreach (var named in call.Named)
        {
            var index = Array.IndexOf(candidate.ParameterNames, named.Key);
            if (index < 0 || provided[index])
            {
                bound = [];
                return false;
            }

            bound[index] = named.Value;
            provided[index] = true;
        }

        for (var index = 0; index < parameterCount; index++)
        {
            if (provided[index]) continue;
            var optional = index < candidate.Optional.Length && candidate.Optional[index];
            if (optional || (candidate.HasParams && index == parameterCount - 1)) continue;
            bound = [];
            return false;
        }

        return true;
    }

    private static bool TryScore(
        IlOverloadCandidate candidate,
        object?[] bound,
        IlCallArguments call,
        out int score)
    {
        score = candidate.IsGeneric ? -1 : 0;
        var declaredCount = candidate.ParameterTypes.Length;
        var usedDefaults = false;
        for (var index = 0; index < bound.Length; index++)
        {
            var annotation = index < declaredCount ? candidate.ParameterTypes[index] : null;
            if (string.IsNullOrWhiteSpace(annotation)) continue;

            var value = bound[index];
            if (candidate.HasParams && index == bound.Length - 1 && value is object?[] rest)
            {
                foreach (var item in rest)
                {
                    if (!ScoreValue(item, annotation, ref score))
                    {
                        return false;
                    }
                }

                continue;
            }

            if (!ScoreValue(value, annotation, ref score))
            {
                return false;
            }
        }

        var providedPositional = Math.Min(call.Positional.Length, bound.Length);
        for (var index = providedPositional; index < bound.Length; index++)
        {
            if (bound[index] is not null)
            {
                usedDefaults = true;
                break;
            }
        }

        if (call.Named.Length == 0 && call.Positional.Length == bound.Length &&
            !candidate.HasParams && !usedDefaults)
        {
            score += 4;
        }

        return true;
    }

    private static bool ScoreValue(object? value, string annotation, ref int score)
    {
        if (IlTypeIntrinsics.ContainsUnresolvedGenericParameter(annotation))
        {
            score += 1;
            return true;
        }

        if (!IlTypeIntrinsics.Matches(value, annotation))
        {
            return false;
        }

        var actual = IlTypeIntrinsics.DescribeType(value);
        if (string.Equals(actual, annotation, StringComparison.OrdinalIgnoreCase))
        {
            score += 2;
        }
        else
        {
            score += 1;
        }

        return true;
    }

    private static string DescribeArguments(IlCallArguments call)
    {
        var parts = new List<string>(call.Positional.Length + call.Named.Length);
        parts.AddRange(call.Positional.Select(IlTypeIntrinsics.DescribeType));
        parts.AddRange(call.Named.Select(pair => $"{pair.Key}:{IlTypeIntrinsics.DescribeType(pair.Value)}"));
        return parts.Count == 0 ? "()" : string.Join(", ", parts);
    }
}
