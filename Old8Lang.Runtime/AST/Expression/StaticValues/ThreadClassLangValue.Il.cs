using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.AST.Expression.StaticValues;

public partial class ThreadClassLangValue
{
    public static LangValueType InvokeFromIl(string methodName, List<LangValueType> args, SourcePosition position)
    {
        return methodName switch
        {
            "Sleep" => Sleep(args, position),
            "Delay" => Delay(args, position),
            "WhenAll" => WhenAll(args, position),
            "WhenAny" => WhenAny(args, position),
            "CurrentThread" => CurrentThread(args, position),
            _ => throw new AttributeError(position, methodName, "Thread", isMethod: true)
        };
    }
}
