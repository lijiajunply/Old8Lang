using Old8Lang.InstanceMethods.Core;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.String;

/// <summary>
/// String.TrimStart() - 去除字符串左侧的空白字符
/// </summary>
public class StringTrimStartMethod : StringMethodBase
{
    public override string[] Names => ["TrimStart", "trimStart", "TrimLeft", "trimLeft"];

    protected override Type ReturnType => typeof(string);

    protected override MethodInfo IlHelper =>
        typeof(StringTrimStartMethod).GetMethod(nameof(TrimStartHelper), BindingFlags.Static | BindingFlags.Public)!;

    public static string TrimStartHelper(LangValueType strValue)
    {
        return IlHelperGuards.String(strValue).Value.TrimStart();
    }

    protected override LangValueType ExecuteOnString(string value, SourcePosition position)
    {
        return new StringLangValue(value.TrimStart());
    }

    protected override object ExecuteOnStringInVm(string value) => value.TrimStart();
}
