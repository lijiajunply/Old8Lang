using Old8Lang.InstanceMethods.Core;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.String;

/// <summary>
/// String.TrimEnd() - 去除字符串右侧的空白字符
/// </summary>
public class StringTrimEndMethod : StringMethodBase
{
    public override string[] Names => ["TrimEnd", "trimEnd", "TrimRight", "trimRight"];

    protected override Type ReturnType => typeof(string);

    protected override MethodInfo IlHelper =>
        typeof(StringTrimEndMethod).GetMethod(nameof(TrimEndHelper), BindingFlags.Static | BindingFlags.Public)!;

    public static string TrimEndHelper(LangValueType strValue)
    {
        return IlHelperGuards.String(strValue).Value.TrimEnd();
    }

    protected override LangValueType ExecuteOnString(string value, SourcePosition position)
    {
        return new StringLangValue(value.TrimEnd());
    }

    protected override object ExecuteOnStringInVm(string value) => value.TrimEnd();
}
