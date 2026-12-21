using Old8Lang.InstanceMethods.Core;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.String;

public class StringToCharArrayMethod : StringMethodBase
{
    public override string[] Names => ["ToCharArray", "toCharArray", "ToChars", "toChars"];

    protected override Type ReturnType => typeof(ListLangValue);

    protected override MethodInfo IlHelper =>
        typeof(StringToCharArrayMethod).GetMethod(nameof(ToCharArrayHelper), BindingFlags.Static | BindingFlags.Public)!;

    public static ListLangValue ToCharArrayHelper(LangValueType strValue)
    {
        var chars = IlHelperGuards.String(strValue).Value.Select(c => (LangValueType)new CharLangValue(c)).ToList();
        return new ListLangValue(chars);
    }

    protected override LangValueType ExecuteOnString(string value, SourcePosition position)
    {
        var chars = value.Select(c => (LangValueType)new CharLangValue(c)).ToList();
        return new ListLangValue(chars);
    }

    protected override object ExecuteOnStringInVm(string value)
    {
        return value.ToCharArray().Cast<object?>().ToList();
    }
}
