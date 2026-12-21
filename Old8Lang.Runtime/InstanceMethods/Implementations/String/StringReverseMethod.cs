using Old8Lang.InstanceMethods.Core;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.String;

public class StringReverseMethod : StringMethodBase
{
    public override string[] Names => ["Reverse", "reverse"];

    protected override Type ReturnType => typeof(string);

    protected override MethodInfo IlHelper =>
        typeof(StringReverseMethod).GetMethod(nameof(ReverseHelper), BindingFlags.Static | BindingFlags.Public)!;

    public static string ReverseHelper(LangValueType strValue)
    {
        var charArray = IlHelperGuards.String(strValue).Value.ToCharArray();
        System.Array.Reverse(charArray);
        return new string(charArray);
    }

    protected override LangValueType ExecuteOnString(string value, SourcePosition position)
    {
        var charArray = value.ToCharArray();
        System.Array.Reverse(charArray);
        return new StringLangValue(new string(charArray));
    }

    protected override object ExecuteOnStringInVm(string value)
    {
        var charArray = value.ToCharArray();
        System.Array.Reverse(charArray);
        return new string(charArray);
    }
}
