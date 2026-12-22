using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.AST.Expression.StaticValues;

public partial class AssertClassLangValue
{
    public static LangValueType InvokeFromIl(string methodName, List<LangValueType> args, SourcePosition position)
    {
        return methodName switch
        {
            "AssertEqual" or "Equal" => AssertEqual(args, position),
            "AssertNotEqual" or "NotEqual" => AssertNotEqual(args, position),
            "AssertTrue" or "True" => AssertTrue(args, position),
            "AssertFalse" or "False" => AssertFalse(args, position),
            "AssertNull" or "Null" => AssertNull(args, position),
            "AssertNotNull" or "NotNull" => AssertNotNull(args, position),
            "AssertGreater" or "Greater" => AssertGreater(args, position),
            "AssertGreaterOrEqual" or "GreaterOrEqual" => AssertGreaterOrEqual(args, position),
            "AssertLess" or "Less" => AssertLess(args, position),
            "AssertLessOrEqual" or "LessOrEqual" => AssertLessOrEqual(args, position),
            "AssertContains" or "Contains" => AssertContains(args, position),
            "AssertNotContains" or "NotContains" => AssertNotContains(args, position),
            "AssertStartsWith" or "StartsWith" => AssertStartsWith(args, position),
            "AssertEndsWith" or "EndsWith" => AssertEndsWith(args, position),
            "AssertMatches" or "Matches" => AssertMatches(args, position),
            "AssertContainsItem" or "ContainsItem" => AssertContainsItem(args, position),
            "AssertNotContainsItem" or "NotContainsItem" => AssertNotContainsItem(args, position),
            "AssertEmpty" or "Empty" => AssertEmpty(args, position),
            "AssertNotEmpty" or "NotEmpty" => AssertNotEmpty(args, position),
            "AssertLength" or "Length" => AssertLength(args, position),
            "AssertThrows" or "Throws" => AssertThrows(args, position),
            "AssertNotThrows" or "NotThrows" => AssertNotThrows(args, position),
            "AssertInstanceOf" or "InstanceOf" => AssertInstanceOf(args, position),
            "AssertNotInstanceOf" or "NotInstanceOf" => AssertNotInstanceOf(args, position),
            _ => throw new AttributeError(position, methodName, "Assert", isMethod: true)
        };
    }
}
