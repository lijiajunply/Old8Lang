using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char.IsLetterOrDigit() - 判断字符是否为字母或数字
/// </summary>
public class CharIsLetterOrDigitMethod : CharMethodBase
{
    public override string[] Names => ["IsLetterOrDigit", "isLetterOrDigit"];

    protected override Type ReturnType => typeof(bool);

    protected override MethodInfo IlHelper =>
        typeof(CharIsLetterOrDigitMethod).GetMethod(nameof(IsLetterOrDigitHelper),
            BindingFlags.Public | BindingFlags.Static)!;

    public static bool IsLetterOrDigitHelper(char c)
    {
        return char.IsLetterOrDigit(c);
    }

    protected override LangValueType ExecuteOnChar(char value, SourcePosition position) =>
        BoolLangValue.Create(char.IsLetterOrDigit(value), position);

    protected override object ExecuteOnCharInVm(char value) => char.IsLetterOrDigit(value);
}