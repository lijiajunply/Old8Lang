using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char.ToInt() - 将字符转换为整数（ASCII 值）
/// </summary>
public class CharToIntMethod : CharMethodBase
{
    public override string[] Names => ["ToInt", "toInt"];

    protected override Type ReturnType => typeof(int);

    protected override MethodInfo IlHelper =>
        typeof(CharToIntMethod).GetMethod(nameof(ToIntHelper), BindingFlags.Public | BindingFlags.Static)!;

    public static int ToIntHelper(char c)
    {
        return (int)c;
    }

    protected override LangValueType ExecuteOnChar(char value, SourcePosition position) =>
        IntLangValue.Create((int)value, position);

    protected override object ExecuteOnCharInVm(char value) => (int)value;
}