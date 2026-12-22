using System.Reflection;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char.ToUpper() - 将字符转换为大写
/// </summary>
public class CharToUpperMethod : CharMethodBase
{
    public override string[] Names => ["ToUpper", "toUpper", "Upper", "upper"];

    protected override Type ReturnType => typeof(char);

    protected override MethodInfo IlHelper =>
        typeof(CharToUpperMethod).GetMethod(nameof(ToUpperHelper), BindingFlags.Public | BindingFlags.Static)!;

    public static char ToUpperHelper(char c)
    {
        return char.ToUpperInvariant(c);
    }

    protected override LangValueType ExecuteOnChar(char value, SourcePosition position) =>
        CharLangValue.Create(char.ToUpperInvariant(value), position);

    protected override object ExecuteOnCharInVm(char value) => char.ToUpperInvariant(value);
}