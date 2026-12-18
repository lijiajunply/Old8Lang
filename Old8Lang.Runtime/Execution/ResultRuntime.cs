using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Execution;

/// <summary>Result 组合运算的跨模式运行时规则。</summary>
public static class ResultRuntime
{
    /// <summary>
    /// FlatMap 回调返回的 Result 必须与源 Result 具有相同声明身份与兼容的错误类型 E：
    /// 规范化后 E 相等，或任一侧为动态边界 any（含 object；三端将 object 规范为 any）。
    /// </summary>
    public static bool FlatMapCompatible(object? source, object? next)
    {
        if (!UnionRuntime.TryGetUnionParts(source,
                out var sourceClass, out _, out _, out _, out var sourceIdentity, out var sourceTypeArguments) ||
            !UnionRuntime.TryGetUnionParts(next,
                out var nextClass, out _, out _, out _, out var nextIdentity, out var nextTypeArguments))
        {
            return false;
        }

        if (!string.Equals(sourceClass, "Result", StringComparison.Ordinal) ||
            !string.Equals(nextClass, "Result", StringComparison.Ordinal))
        {
            return false;
        }

        if (!UnionIdentityEquals(sourceIdentity, nextIdentity))
            return false;

        if (sourceTypeArguments.Count < 2 || nextTypeArguments.Count < 2)
            return false;

        var sourceE = UnionRuntime.NormalizeExternalTypeArgument(sourceTypeArguments[1]);
        var nextE = UnionRuntime.NormalizeExternalTypeArgument(nextTypeArguments[1]);
        return string.Equals(sourceE, nextE, StringComparison.OrdinalIgnoreCase) ||
               sourceE == "any" || nextE == "any";
    }

    private static bool UnionIdentityEquals(object? left, object? right) =>
        ReferenceEquals(left, right) ||
        (left is string leftText && right is string rightText
            ? string.Equals(leftText, rightText, StringComparison.Ordinal)
            : Equals(left, right));
}
