using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char.GetNumericValue() - 获取字符的数字值（仅对数字字符有效）
/// </summary>
public class CharGetNumericValueMethod : CharMethodBase
{
    public override string[] Names => ["GetNumericValue", "getNumericValue"];

    protected override Type ReturnType => typeof(double);

    protected override MethodInfo IlHelper =>
        typeof(CharGetNumericValueMethod).GetMethod(nameof(GetNumericValueHelper),
            BindingFlags.Public | BindingFlags.Static)!;

    public static double GetNumericValueHelper(char c)
    {
        return char.GetNumericValue(c);
    }

    protected override LangValueType ExecuteOnChar(char value, SourcePosition position) =>
        DoubleLangValue.Create(char.GetNumericValue(value), position);

    protected override object ExecuteOnCharInVm(char value) => char.GetNumericValue(value);
}