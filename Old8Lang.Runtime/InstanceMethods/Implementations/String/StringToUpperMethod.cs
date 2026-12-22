using Old8Lang.InstanceMethods.Core;
using System.Reflection;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.String;

/// <summary>
/// String.ToUpper 方法 - 转换为大写
/// </summary>
public class StringToUpperMethod : StringMethodBase
{
    public override string[] Names => ["ToUpper", "toUpper", "Upper", "upper"];

    protected override Type ReturnType => typeof(string);

    protected override MethodInfo IlHelper =>
        typeof(StringToUpperMethod).GetMethod(nameof(ToUpperHelper), BindingFlags.Static | BindingFlags.Public)!;

    /// <summary>
    /// 辅助方法：转换为大写
    /// </summary>
    public static string ToUpperHelper(LangValueType strValue)
    {
        return IlHelperGuards.String(strValue).Value.ToUpperInvariant();
    }

    protected override LangValueType ExecuteOnString(string value, SourcePosition position)
    {
        return new StringLangValue(value.ToUpperInvariant());
    }

    protected override object ExecuteOnStringInVm(string value) => value.ToUpperInvariant();
}
