using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char.IsControl() - 判断字符是否为控制字符
/// </summary>
public class CharIsControlMethod : CharMethodBase
{
    public override string[] Names => ["IsControl", "isControl"];

    protected override Type ReturnType => typeof(bool);

    protected override MethodInfo IlHelper =>
        typeof(CharIsControlMethod).GetMethod(nameof(IsControlHelper), BindingFlags.Public | BindingFlags.Static)!;

    public static bool IsControlHelper(char c)
    {
        return char.IsControl(c);
    }

    protected override LangValueType ExecuteOnChar(char value, SourcePosition position) =>
        BoolLangValue.Create(char.IsControl(value), position);

    protected override object ExecuteOnCharInVm(char value) => char.IsControl(value);
}