using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.AST.Expression.StaticValues;

public partial class MockLibClassLangValue
{
    public static LangValueType InvokeFromIl(string methodName, List<LangValueType> args, SourcePosition position)
    {
        if (VmReusableMethods.TryGetValue(methodName, out var method))
        {
            return method(args, position);
        }

        throw new AttributeError(position, methodName, "Mock", isMethod: true);
    }
}
