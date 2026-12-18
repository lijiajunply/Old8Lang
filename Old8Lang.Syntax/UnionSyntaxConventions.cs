namespace Old8Lang.Syntax;

/// <summary>union 值内部存储与持久化使用的共享命名约定。</summary>
public static class UnionRuntimeSyntax
{
    public const string InternalPrefix = "__union_";
    public const string TagFieldName = "__union_tag";
    public const string InitGuardFunctionName = "__old8_union_init_guard";

    public static string ArgFieldName(int index) => $"{InternalPrefix}arg{index}";
}
