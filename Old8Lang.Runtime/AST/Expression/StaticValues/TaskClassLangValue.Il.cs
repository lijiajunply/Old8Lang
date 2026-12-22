using Old8Lang.AST.Expression.Value;
using Old8Lang.Runtime;

namespace Old8Lang.AST.Expression.StaticValues;

public partial class TaskClassLangValue
{
    public static LangValueType RetryFromIl(List<LangValueType> args, SourcePosition position) =>
        TaskAdvancedRuntime.RetryFromLangCallables(args, position);
}
