using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char.IsLower() - 判断字符是否为小写字母
/// </summary>
public class CharIsLowerMethod : CharMethodBase
{
    public override string[] Names => ["IsLower", "isLower"];

    protected override Type ReturnType => typeof(bool);

    protected override MethodInfo IlHelper =>
        typeof(CharIsLowerMethod).GetMethod(nameof(IsLowerHelper), BindingFlags.Public | BindingFlags.Static)!;

    public static bool IsLowerHelper(char c)
    {
        return char.IsLower(c);
    }

    protected override LangValueType ExecuteOnChar(char value, SourcePosition position) =>
        BoolLangValue.Create(char.IsLower(value), position);

    protected override object ExecuteOnCharInVm(char value) => char.IsLower(value);
}