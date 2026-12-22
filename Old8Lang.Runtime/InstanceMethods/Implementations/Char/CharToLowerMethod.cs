using System.Reflection;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char.ToLower() - 将字符转换为小写
/// </summary>
public class CharToLowerMethod : CharMethodBase
{
    public override string[] Names => ["ToLower", "toLower", "Lower", "lower"];

    protected override Type ReturnType => typeof(char);

    protected override MethodInfo IlHelper =>
        typeof(CharToLowerMethod).GetMethod(nameof(ToLowerHelper), BindingFlags.Public | BindingFlags.Static)!;

    public static char ToLowerHelper(char c)
    {
        return char.ToLowerInvariant(c);
    }

    protected override LangValueType ExecuteOnChar(char value, SourcePosition position) =>
        CharLangValue.Create(char.ToLowerInvariant(value), position);

    protected override object ExecuteOnCharInVm(char value) => char.ToLowerInvariant(value);
}