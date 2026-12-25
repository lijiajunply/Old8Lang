using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 后缀自增/自减 <c>i++</c> / <c>i--</c> 作为表达式时的共享规则。
/// </summary>
/// <remarks>
/// 三种执行模式共用这一份规则，保证「旧值参与运算、变量写回新值、非数值报错」的行为与措辞一致：
/// <list type="bullet">
/// <item>解释模式：变量值是 <see cref="LangValueType"/>，走 <see cref="ComputeNext"/>。</item>
/// <item>IL 模式：<c>object</c> 槽位里是装箱的 <c>int</c>/<c>double</c>，走 <see cref="ComputeNextBoxed"/>。</item>
/// <item>虚拟机模式：栈上是 <c>VmValue</c>，只做数值校验，加减由字节码完成。</item>
/// </list>
/// 语句形式 <c>i++</c> 仍按原有的 <c>SetStatement(i, i + 1)</c> 语义执行（数值/字符串规则由
/// <see cref="LangValueType"/> 的 <c>Plus</c>/<c>Minus</c> 决定），不受本类影响。
/// </remarks>
public static class PostfixUpdateRules
{
    /// <summary>操作数不是数值时的错误消息前缀。</summary>
    public const string NonNumericMessage = "后缀自增/自减的操作数必须是数值（int 或 double）";

    /// <summary>拼装非数值操作数的错误消息。</summary>
    /// <param name="actual">实际操作数的描述；<c>null</c> 表示不追加细节。</param>
    public static string BuildNonNumericMessage(string? actual)
        => actual is null ? NonNumericMessage : $"{NonNumericMessage}，但得到 {actual}";

    /// <summary>判断语言值是否为允许自增/自减的数值类型。</summary>
    public static bool IsNumeric(LangValueType value) => value is IntLangValue or DoubleLangValue;

    /// <summary>
    /// 计算变量的新值：数值 +1/-1；整数溢出按 C4 抛 <c>OVERFLOW_ERROR</c>。
    /// </summary>
    /// <exception cref="InvalidOperationError">操作数不是数值时抛出。</exception>
    public static LangValueType ComputeNext(LangValueType current, bool isIncrement, SourcePosition position)
    {
        if (!IsNumeric(current))
            throw new InvalidOperationError(position, BuildNonNumericMessage(Describe(current)));

        var one = IntLangValue.Create(1);
        if (current is IntLangValue intCurrent)
            return isIncrement
                ? intCurrent.Plus(one, position)
                : intCurrent.Minus(one, position);
        return isIncrement ? current.Plus(one) : current.Minus(one);
    }

    /// <summary>
    /// 计算 <c>object</c> 槽位（IL 的 object 局部变量、闭包单元、全局字段）里装箱值的新值。
    /// </summary>
    /// <exception cref="InvalidOperationError">操作数不是数值时抛出。</exception>
    public static object ComputeNextBoxed(object? current, bool isIncrement, int line, int column)
    {
        switch (current)
        {
            case int intValue:
            {
                // 与 IntLangValue.Plus/Minus 一致：溢出提升为 double
                var next = (long)intValue + (isIncrement ? 1 : -1);
                return next is >= int.MinValue and <= int.MaxValue ? (int)next : (double)next;
            }
            case double doubleValue:
                return doubleValue + (isIncrement ? 1 : -1);
            default:
                throw new InvalidOperationError(
                    new SourcePosition(line, column),
                    BuildNonNumericMessage(DescribeBoxed(current)));
        }
    }

    /// <summary>描述语言值，用于错误消息。</summary>
    public static string Describe(LangValueType? value) => value switch
    {
        null => "null",
        NullLangValue => "null",
        StringLangValue s => $"'{s.Value}'",
        _ => $"'{value.ToDisplayString()}'"
    };

    /// <summary>描述 <c>object</c> 槽位里的装箱值，用于错误消息。</summary>
    public static string DescribeBoxed(object? value) => value switch
    {
        null => "null",
        string s => $"'{s}'",
        bool b => $"'{b.ToString().ToLowerInvariant()}'",
        char c => $"'{c}'",
        LangValueType langValue => Describe(langValue),
        _ => $"'{value}'"
    };
}
