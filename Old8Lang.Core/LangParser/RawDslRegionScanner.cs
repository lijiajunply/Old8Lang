namespace Old8Lang.LangParser;

/// <summary>
/// 原文 DSL 区域的扫描结果类型。
/// </summary>
public enum RawDslScanKind
{
    /// <summary>当前位置不是 <c>dsl &lt;id&gt; """</c> 前缀。</summary>
    NoMatch,

    /// <summary>找到完整且布局合法的原文块。</summary>
    Matched,

    /// <summary>找到原文块，但开启行在结束引号后还有非水平空白内容。</summary>
    Malformed,

    /// <summary>匹配到开启前缀，但没有找到关闭行。</summary>
    Unterminated
}

/// <summary>
/// 原文 DSL 区域的字符偏移信息。
/// </summary>
/// <param name="PrefixStart">表达式前缀 <c>dsl</c> 的起始偏移。</param>
/// <param name="IdentifierStart">DSL id 的起始偏移。</param>
/// <param name="IdentifierLength">DSL id 的长度。</param>
/// <param name="OpeningQuoteStart">开启行引号串的起始偏移。</param>
/// <param name="QuoteCount">开启行连续双引号的数量（N）。</param>
/// <param name="BodyStart">正文起始偏移（开启行换行之后）。</param>
/// <param name="BodyLength">正文长度；正文到关闭行起始之前结束。</param>
/// <param name="ClosingLineStart">关闭行起始偏移（关闭行缩进的首字符）。</param>
/// <param name="End">关闭行（含行尾换行）之后的偏移；未闭合时为输入末尾。</param>
/// <param name="BodyStartLineOffset">正文起始相对前缀所在行的换行偏移。</param>
/// <param name="ClosingLineLineOffset">关闭行起始相对前缀所在行的换行偏移。</param>
public readonly record struct RawDslRegion(
    int PrefixStart,
    int IdentifierStart,
    int IdentifierLength,
    int OpeningQuoteStart,
    int QuoteCount,
    int BodyStart,
    int BodyLength,
    int ClosingLineStart,
    int End,
    int BodyStartLineOffset,
    int ClosingLineLineOffset);

/// <summary>
/// 原文 DSL 区域的扫描结果。
/// </summary>
/// <param name="Kind">结果类型。</param>
/// <param name="Region">区域信息；<see cref="RawDslScanKind.NoMatch"/> 时无意义。</param>
/// <param name="ErrorMessage">错误信息；仅错误类型有值。</param>
public readonly record struct RawDslScanResult(
    RawDslScanKind Kind,
    RawDslRegion Region,
    string? ErrorMessage)
{
    /// <summary>是否找到完整合法的原文块。</summary>
    public bool IsMatched => Kind == RawDslScanKind.Matched;
}

/// <summary>
/// 扫描 <c>dsl &lt;identifier&gt; """ ... """</c> 原文区域。
/// </summary>
/// <remarks>
/// 预处理器、注释过滤器和词法器共用本扫描器，保证块内文本不参与宿主词法规则。
/// 扫描器只认字符边界，不依赖运行期状态；调用方负责只在宿主普通代码位置调用它。
/// </remarks>
public static class RawDslRegionScanner
{
    private static readonly string Prefix =
        ContextualKeywordRegistry.GetSpelling(ContextualKeywordType.Dsl);

    /// <summary>
    /// 尝试从 <paramref name="start"/> 处识别原文 DSL 块。
    /// </summary>
    /// <param name="text">待扫描的源代码。</param>
    /// <param name="start">候选前缀的起始偏移。</param>
    /// <returns>扫描结果。</returns>
    public static RawDslScanResult TryScan(string text, int start)
    {
        if (start < 0 || start + Prefix.Length > text.Length)
        {
            return NoMatch();
        }

        if (string.CompareOrdinal(text, start, Prefix, 0, Prefix.Length) != 0)
        {
            return NoMatch();
        }

        // 前缀前必须不是标识符字符，避免把 my_dsl / xdsl 误识别成原文块。
        if (start > 0 && IsIdentifierPart(text[start - 1]))
        {
            return NoMatch();
        }

        var index = start + Prefix.Length;

        // dsl 与 id 之间至少一个水平空白。
        var spaceStart = index;
        while (index < text.Length && IsHorizontalSpace(text[index]))
        {
            index++;
        }

        if (index == spaceStart)
        {
            return NoMatch();
        }

        var identifierStart = index;
        if (index >= text.Length || !IsIdentifierStart(text[index]))
        {
            return NoMatch();
        }

        while (index < text.Length && IsIdentifierPart(text[index]))
        {
            index++;
        }

        var identifierLength = index - identifierStart;

        while (index < text.Length && IsHorizontalSpace(text[index]))
        {
            index++;
        }

        if (index >= text.Length || text[index] != '"')
        {
            return NoMatch();
        }

        var quoteStart = index;
        while (index < text.Length && text[index] == '"')
        {
            index++;
        }

        var quoteCount = index - quoteStart;
        if (quoteCount < 3)
        {
            return NoMatch();
        }

        // 定位开启行行尾。开启行必须换行后才可能有正文与关闭行。
        var openingTailStart = index;
        var newlineIndex = text.IndexOf('\n', openingTailStart);
        if (newlineIndex < 0)
        {
            var unterminatedRegion = new RawDslRegion(
                start, identifierStart, identifierLength, quoteStart, quoteCount,
                text.Length, 0, text.Length, text.Length, 0, 0);
            return new RawDslScanResult(
                RawDslScanKind.Unterminated,
                unterminatedRegion,
                "语法错误：dsl 原文块未闭合，缺少与开启行引号数量相同的关闭行。");
        }

        var openingTailEnd = newlineIndex;
        if (openingTailEnd > openingTailStart && text[openingTailEnd - 1] == '\r')
        {
            openingTailEnd--;
        }

        var openingLayoutValid = true;
        for (var i = openingTailStart; i < openingTailEnd; i++)
        {
            if (IsHorizontalSpace(text[i]))
            {
                continue;
            }

            openingLayoutValid = false;
            break;
        }

        var bodyStart = newlineIndex + 1;
        var bodyStartLineOffset = CountNewlines(text, start, bodyStart);
        var bodyLineCount = 0;

        // 关闭行：水平空白 + 恰好 N 个双引号 + 水平空白 + 行尾。
        var lineStart = bodyStart;
        while (lineStart <= text.Length)
        {
            var lineEnd = lineStart < text.Length ? text.IndexOf('\n', lineStart) : -1;
            var hasNewline = lineEnd >= 0;
            if (!hasNewline)
            {
                lineEnd = text.Length;
            }

            var contentEnd = lineEnd;
            if (contentEnd > lineStart && text[contentEnd - 1] == '\r')
            {
                contentEnd--;
            }

            var cursor = lineStart;
            while (cursor < contentEnd && IsHorizontalSpace(text[cursor]))
            {
                cursor++;
            }

            var quoteBegin = cursor;
            while (cursor < contentEnd && text[cursor] == '"')
            {
                cursor++;
            }

            if (cursor - quoteBegin == quoteCount)
            {
                var tail = cursor;
                while (tail < contentEnd && IsHorizontalSpace(text[tail]))
                {
                    tail++;
                }

                if (tail == contentEnd)
                {
                    var closingLineStart = lineStart;
                    var end = hasNewline ? lineEnd + 1 : text.Length;
                    var region = new RawDslRegion(
                        start,
                        identifierStart,
                        identifierLength,
                        quoteStart,
                        quoteCount,
                        bodyStart,
                        closingLineStart - bodyStart,
                        closingLineStart,
                        end,
                        bodyStartLineOffset,
                        bodyStartLineOffset + bodyLineCount);
                    return openingLayoutValid
                        ? new RawDslScanResult(RawDslScanKind.Matched, region, null)
                        : new RawDslScanResult(
                            RawDslScanKind.Malformed,
                            region,
                            "语法错误：dsl 原文块的开启行在结束引号后只能包含水平空白并换行。");
                }
            }

            if (!hasNewline)
            {
                break;
            }

            lineStart = lineEnd + 1;
            bodyLineCount++;
        }

        var unterminated = new RawDslRegion(
            start,
            identifierStart,
            identifierLength,
            quoteStart,
            quoteCount,
            bodyStart,
            text.Length - bodyStart,
            text.Length,
            text.Length,
            bodyStartLineOffset,
            bodyStartLineOffset + CountNewlines(text, bodyStart, text.Length));
        return new RawDslScanResult(
            RawDslScanKind.Unterminated,
            unterminated,
            "语法错误：dsl 原文块未闭合，缺少与开启行引号数量相同的关闭行。");
    }

    /// <summary>统计 <paramref name="text"/> 在 [start, end) 内的换行数。</summary>
    public static int CountNewlines(string text, int start, int end)
    {
        var count = 0;
        for (var i = start; i < end; i++)
        {
            if (text[i] == '\n')
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsHorizontalSpace(char c) => c is ' ' or '\t';

    private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static RawDslScanResult NoMatch() => new(RawDslScanKind.NoMatch, default, null);
}
