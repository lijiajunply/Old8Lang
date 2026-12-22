using Old8Lang.InstanceMethods.Core;
using System.Reflection;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.String;

/// <summary>
/// String.ToLower 方法 - 转换为小写
/// </summary>
public class StringToLowerMethod : StringMethodBase
{
    public override string[] Names => ["ToLower", "toLower", "Lower", "lower"];

    protected override Type ReturnType => typeof(string);

    protected override MethodInfo IlHelper =>
        typeof(StringToLowerMethod).GetMethod(nameof(ToLowerHelper), BindingFlags.Static | BindingFlags.Public)!;

    /// <summary>
    /// 辅助方法：转换为小写
    /// </summary>
    public static string ToLowerHelper(LangValueType strValue)
    {
        return IlHelperGuards.String(strValue).Value.ToLowerInvariant();
    }

    protected override LangValueType ExecuteOnString(string value, SourcePosition position)
    {
        return new StringLangValue(value.ToLowerInvariant());
    }

    protected override object ExecuteOnStringInVm(string value) => value.ToLowerInvariant();
}
