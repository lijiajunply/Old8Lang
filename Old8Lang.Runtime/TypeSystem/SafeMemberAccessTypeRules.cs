namespace Old8Lang.TypeSystem;

/// <summary>
/// 安全成员访问 <c>?.</c> 的结果类型规则。
/// null 分支以 null 引用表示，因此成员结果为值类型时必须按 object 表示；
/// 引用类型保留精确类型。类型推断与 IL 发射共用该规则。
/// </summary>
public static class SafeMemberAccessTypeRules
{
    public static Type? ComputeResultType(Type? memberType)
    {
        if (memberType is null || memberType == typeof(void)) return memberType;
        return memberType.IsValueType ? typeof(object) : memberType;
    }
}
