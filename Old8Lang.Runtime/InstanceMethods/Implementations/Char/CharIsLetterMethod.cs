using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char.IsLetter() - 判断字符是否为字母
/// </summary>
public class CharIsLetterMethod : CharMethodBase
{
    public override string[] Names => ["IsLetter", "isLetter"];

    protected override Type ReturnType => typeof(bool);

    protected override MethodInfo IlHelper =>
        typeof(CharIsLetterMethod).GetMethod(nameof(IsLetterHelper), BindingFlags.Public | BindingFlags.Static)!;

    public static bool IsLetterHelper(char c)
    {
        return char.IsLetter(c);
    }

    protected override LangValueType ExecuteOnChar(char value, SourcePosition position) =>
        BoolLangValue.Create(char.IsLetter(value), position);

    protected override object ExecuteOnCharInVm(char value) => char.IsLetter(value);
}