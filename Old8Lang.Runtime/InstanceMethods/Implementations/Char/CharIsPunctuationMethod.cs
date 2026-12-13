using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Char;

/// <summary>
/// Char.IsPunctuation() - 判断字符是否为标点符号
/// </summary>
public class CharIsPunctuationMethod : CharMethodBase
{
    public override string[] Names => ["IsPunctuation", "isPunctuation"];

    protected override Type ReturnType => typeof(bool);

    protected override MethodInfo IlHelper =>
        typeof(CharIsPunctuationMethod).GetMethod(nameof(IsPunctuationHelper), BindingFlags.Public | BindingFlags.Static)!;

    public static bool IsPunctuationHelper(char c)
    {
        return char.IsPunctuation(c);
    }

    protected override LangValueType ExecuteOnChar(char value, SourcePosition position) =>
        BoolLangValue.Create(char.IsPunctuation(value), position);

    protected override object ExecuteOnCharInVm(char value) => char.IsPunctuation(value);
}