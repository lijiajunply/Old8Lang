using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char.IsSymbol() - 判断字符是否为符号
/// </summary>
public class CharIsSymbolMethod : CharMethodBase
{
    public override string[] Names => ["IsSymbol", "isSymbol"];

    protected override Type ReturnType => typeof(bool);

    protected override MethodInfo IlHelper =>
        typeof(CharIsSymbolMethod).GetMethod(nameof(IsSymbolHelper), BindingFlags.Public | BindingFlags.Static)!;

    public static bool IsSymbolHelper(char c)
    {
        return char.IsSymbol(c);
    }

    protected override LangValueType ExecuteOnChar(char value, SourcePosition position) =>
        BoolLangValue.Create(char.IsSymbol(value), position);

    protected override object ExecuteOnCharInVm(char value) => char.IsSymbol(value);
}