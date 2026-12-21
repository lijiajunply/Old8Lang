using Old8Lang.InstanceMethods.Core;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.String;

/// <summary>
/// String.Trim 方法 - 去除首尾空白字符
/// </summary>
public class StringTrimMethod : StringMethodBase
{
    public override string[] Names => ["Trim", "trim"];

    protected override Type ReturnType => typeof(string);

    protected override MethodInfo IlHelper =>
        typeof(StringTrimMethod).GetMethod(nameof(TrimHelper), BindingFlags.Static | BindingFlags.Public)!;

    /// <summary>
    /// 辅助方法：去除首尾空白字符
    /// </summary>
    public static string TrimHelper(LangValueType strValue)
    {
        return IlHelperGuards.String(strValue).Value.Trim();
    }

    protected override LangValueType ExecuteOnString(string value, SourcePosition position)
    {
        return new StringLangValue(value.Trim());
    }

    protected override object ExecuteOnStringInVm(string value) => value.Trim();
}
