namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// 强类型特化代码的内联原语：热路径只含原生运算，任何不满足快速条件的情况都转入
/// <see cref="IlDynamicIntrinsics"/>，保证结果与动态形态一致。
/// </summary>
public static partial class IlFast
{
    /// <summary>字符串拼接；任一侧为 <c>null</c> 时按动态 <c>+</c> 的语义处理。</summary>
    public static string? Concat(string? left, string? right) =>
        left is not null && right is not null
            ? string.Concat(left, right)
            : (string?)IlDynamicIntrinsics.Add(left, right);

    /// <summary>字符串小于比较（按序数），<c>null</c> 沿用动态比较的错误。</summary>
    public static bool StringLess(string? left, string? right) =>
        left is not null && right is not null
            ? string.CompareOrdinal(left, right) < 0
            : IlDynamicIntrinsics.Less(left, right);

    public static bool StringGreater(string? left, string? right) =>
        left is not null && right is not null
            ? string.CompareOrdinal(left, right) > 0
            : IlDynamicIntrinsics.Greater(left, right);

    public static bool StringLessEqual(string? left, string? right) =>
        left is not null && right is not null
            ? string.CompareOrdinal(left, right) <= 0
            : IlDynamicIntrinsics.LessEqual(left, right);

    public static bool StringGreaterEqual(string? left, string? right) =>
        left is not null && right is not null
            ? string.CompareOrdinal(left, right) >= 0
            : IlDynamicIntrinsics.GreaterEqual(left, right);
}
