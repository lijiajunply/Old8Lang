using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.AST.Expression.Value;

public partial class DateTimeClassLangValue
{
    public static LangValueType InvokeFromIl(string methodName, List<LangValueType> args, SourcePosition position) =>
        TimeValueRuntime.InvokeDateTimeStatic(methodName, args, position);
}

public partial class TimeSpanClassLangValue
{
    public static LangValueType InvokeFromIl(string methodName, List<LangValueType> args, SourcePosition position) =>
        TimeValueRuntime.InvokeTimeSpanStatic(methodName, args, position);
}
