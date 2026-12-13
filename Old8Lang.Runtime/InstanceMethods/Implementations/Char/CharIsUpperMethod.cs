using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char.IsUpper() - 判断字符是否为大写字母
/// </summary>
public class CharIsUpperMethod : CharMethodBase
{
    public override string[] Names => ["IsUpper", "isUpper"];

    protected override Type ReturnType => typeof(bool);

    protected override MethodInfo IlHelper =>
        typeof(CharIsUpperMethod).GetMethod(nameof(IsUpperHelper), BindingFlags.Public | BindingFlags.Static)!;

    public static bool IsUpperHelper(char c)
    {
        return char.IsUpper(c);
    }

    protected override LangValueType ExecuteOnChar(char value, SourcePosition position) =>
        BoolLangValue.Create(char.IsUpper(value), position);

    protected override object ExecuteOnCharInVm(char value) => char.IsUpper(value);
}