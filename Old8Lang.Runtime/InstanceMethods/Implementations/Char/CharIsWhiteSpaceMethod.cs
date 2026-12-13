using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char.IsWhiteSpace() - 判断字符是否为空白字符（空格、制表符、换行符等）
/// </summary>
public class CharIsWhiteSpaceMethod : CharMethodBase
{
    public override string[] Names => ["IsWhiteSpace", "isWhiteSpace"];

    protected override Type ReturnType => typeof(bool);

    protected override MethodInfo IlHelper =>
        typeof(CharIsWhiteSpaceMethod).GetMethod(nameof(IsWhiteSpaceHelper), BindingFlags.Public | BindingFlags.Static)!;

    public static bool IsWhiteSpaceHelper(char c)
    {
        return char.IsWhiteSpace(c);
    }

    protected override LangValueType ExecuteOnChar(char value, SourcePosition position) =>
        BoolLangValue.Create(char.IsWhiteSpace(value), position);

    protected override object ExecuteOnCharInVm(char value) => char.IsWhiteSpace(value);
}