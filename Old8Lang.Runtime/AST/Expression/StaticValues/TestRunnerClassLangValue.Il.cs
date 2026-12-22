using Old8Lang.AST.Expression.Value;

namespace Old8Lang.AST.Expression.StaticValues;

public partial class TestRunnerClassLangValue
{
    public static LangValueType InvokeFromIlWithNamed(string methodName, List<LangValueType> args,
        SourcePosition position) => InvokeFromIl(methodName, args, position);
}
