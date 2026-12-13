using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char.IsDigit() - 判断字符是否为数字
/// </summary>
public class CharIsDigitMethod : CharMethodBase
{
    public override string[] Names => ["IsDigit", "isDigit"];

    protected override Type ReturnType => typeof(bool);

    protected override MethodInfo IlHelper =>
        typeof(CharIsDigitMethod).GetMethod(nameof(IsDigitHelper), BindingFlags.Public | BindingFlags.Static)!;

    public static bool IsDigitHelper(char c)
    {
        return char.IsDigit(c);
    }

    protected override LangValueType ExecuteOnChar(char value, SourcePosition position) =>
        BoolLangValue.Create(char.IsDigit(value), position);

    protected override object ExecuteOnCharInVm(char value) => char.IsDigit(value);
}