using System.Globalization;

namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// “转到行”输入解析结果。
/// </summary>
/// <param name="Line">解析得到的行号（从 1 开始）；失败时为 <c>null</c>。</param>
/// <param name="Error">中文错误信息；成功时为 <c>null</c>。</param>
/// <param name="Notice">中文成功提示（含行号）；失败时为 <c>null</c>。</param>
public sealed record GoToLineResult(int? Line, string? Error, string? Notice);

/// <summary>
/// “转到行”命令的输入解析纯逻辑。
/// <para>
/// 规则：先去除输入两端空白，再按正整数解析；空白输入、非整数、非正数以及超过文档行数的输入分别返回中文错误，
/// 超范围提示包含合法范围 <c>1–lineCount</c>。合法输入返回行号与成功提示。
/// 文档没有行（<c>lineCount &lt; 1</c>）时直接返回中文错误。
/// </para>
/// <para>
/// 错误与成功提示互斥：失败时 <see cref="GoToLineResult.Line"/> 与 <see cref="GoToLineResult.Notice"/> 为 <c>null</c>，
/// 成功时 <see cref="GoToLineResult.Line"/> 有值且 <see cref="GoToLineResult.Error"/> 为 <c>null</c>。
/// 解析使用不受区域设置影响的整数格式：允许前导 <c>+</c> / <c>-</c> 号，不接受小数、千位分隔符或其它符号。
/// 超出 <see cref="long"/> 范围的纯数字串按“超过文档行数”处理（负号开头按非正数处理）。
/// </para>
/// </summary>
public static class GoToLineNavigation
{
    /// <summary>
    /// 解析“转到行”输入。
    /// </summary>
    /// <param name="input">用户输入的文本；为 <c>null</c> 或空白时返回“请输入行号”错误。</param>
    /// <param name="lineCount">当前文档的总行数；小于 1 时返回“没有可跳转的行”错误。</param>
    /// <returns>解析结果：成功时带行号与提示，失败时带中文错误。</returns>
    public static GoToLineResult Parse(string? input, int lineCount)
    {
        if (lineCount < 1)
        {
            return new GoToLineResult(null, "当前文档没有可跳转的行", null);
        }

        var trimmed = (input ?? "").Trim();
        if (trimmed.Length == 0)
        {
            return new GoToLineResult(null, "请输入行号", null);
        }

        if (!long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            // 纯数字（可带正负号）但超出 long 范围时，区分非正数与超范围，而不是笼统报“非整数”。
            if (IsSignedDecimalDigits(trimmed))
            {
                return trimmed[0] == '-'
                    ? new GoToLineResult(null, "行号必须大于 0", null)
                    : new GoToLineResult(null, $"行号超出范围，请输入 1–{lineCount} 之间的行号", null);
            }

            return new GoToLineResult(null, "请输入有效的行号（正整数）", null);
        }

        if (parsed <= 0)
        {
            return new GoToLineResult(null, "行号必须大于 0", null);
        }

        if (parsed > lineCount)
        {
            return new GoToLineResult(null, $"行号超出范围，请输入 1–{lineCount} 之间的行号", null);
        }

        var line = (int)parsed;
        return new GoToLineResult(line, null, $"已跳转到第 {line} 行");
    }

    private static bool IsSignedDecimalDigits(string value)
    {
        var start = value[0] is '+' or '-' ? 1 : 0;
        if (start >= value.Length)
        {
            return false;
        }

        for (var index = start; index < value.Length; index++)
        {
            if (value[index] is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }
}
