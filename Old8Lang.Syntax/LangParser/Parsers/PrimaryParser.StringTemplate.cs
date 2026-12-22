using System.Globalization;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Syntax;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// Primary 表达式解析器 - 字符串模板解析
/// </summary>
public partial class PrimaryParser
{
    private sealed class TemplateSourceMap
    {
        private readonly List<(int Start, int Line, int Column)> _lines;

        public TemplateSourceMap(List<(int Start, int Line, int Column)> lines) => _lines = lines;

        public SourcePosition Map(int offset)
        {
            if (_lines.Count == 0) return new SourcePosition(1, 0);
            var selected = _lines[0];
            foreach (var entry in _lines)
            {
                if (entry.Start <= offset) selected = entry;
                else break;
            }

            return new SourcePosition(selected.Line, selected.Column + Math.Max(0, offset - selected.Start));
        }
    }

    private sealed class RawStringDecoded
    {
        public RawStringDecoded(string text, TemplateSourceMap map)
        {
            Text = text;
            Map = map;
        }

        public string Text { get; }
        public TemplateSourceMap Map { get; }
    }

    public LangExpression ParseStringTemplate()
    {
        // 检查当前token是否是Dollar（用于字符串插值）
        if (CurrentToken.Type == LangTokenType.Dollar)
        {
            var dollarToken = CurrentToken;
            var position = new SourcePosition(dollarToken.Line, dollarToken.Column, tokenValue: dollarToken.Value);

            // 跳过$符号
            Expect(LangTokenType.Dollar);

            // 处理$"string" 格式（字符串插值）
            if (CurrentToken.Type == LangTokenType.String)
            {
                var stringToken = CurrentToken;
                var stringValue = stringToken.Value;
                Expect(LangTokenType.String);
                var map = BuildNormalTemplateMap(stringToken, stringValue);
                return ParseTemplateParts(stringValue, map, position, isRaw: false);
            }

            // 处理$"""...""" 格式（原始字符串插值）：先按原始字符串规则去缩进，再解析模板
            if (CurrentToken.Type == LangTokenType.RawString)
            {
                var rawToken = CurrentToken;
                var rawValue = rawToken.Value;
                Expect(LangTokenType.RawString);
                var decoded = DecodeRawStringBody(rawToken, rawValue);
                return ParseTemplateParts(decoded.Text, decoded.Map, position, isRaw: true);
            }
        }

        // 如果不是字符串插值，返回普通表达式
        return ParsePrimary();
    }

    private ScalarLiteralExpression ParseRegularStringLiteralFromTemplate()
    {
        var stringToken = CurrentToken;
        var position = CreateSourcePosition(stringToken);
        var value = stringToken.Value;
        Expect(LangTokenType.String);
        return new ScalarLiteralExpression(LiteralSyntax.String(value, position));
    }

    private TemplateSourceMap BuildNormalTemplateMap(LangToken token, string content)
    {
        var lines = new List<(int Start, int Line, int Column)>
        {
            (0, token.Line, token.Column + 1)
        };
        var line = token.Line + 1;
        for (var i = 0; i < content.Length; i++)
        {
            if (content[i] == '\n')
            {
                lines.Add((i + 1, line, 0));
                line++;
            }
        }

        return new TemplateSourceMap(lines);
    }

    private RawStringDecoded DecodeRawStringBody(LangToken token, string body)
    {
        var segments = new List<string>();
        var lineNumbers = new List<int>();
        var current = new List<char>();
        var currentLine = token.Line;
        for (var i = 0; i < body.Length; i++)
        {
            var ch = body[i];
            if (ch is '\r' or '\n')
            {
                segments.Add(new string([.. current]));
                lineNumbers.Add(currentLine);
                current.Clear();
                if (ch == '\r' && i + 1 < body.Length && body[i + 1] == '\n') i++;
                currentLine++;
            }
            else
            {
                current.Add(ch);
            }
        }

        segments.Add(new string([.. current]));
        lineNumbers.Add(currentLine);

        if (segments.Count == 1)
        {
            throw CreateSyntaxError(
                new SourcePosition(token.Line, token.Column, tokenValue: token.Value),
                token.Value,
                "语法错误：多行原始字符串的首尾定界符必须各自独立一行");
        }

        if (!IsHorizontalWhitespace(segments[0]))
        {
            throw CreateSyntaxError(
                new SourcePosition(token.Line, token.Column + 3, tokenValue: token.Value),
                token.Value,
                "语法错误：多行原始字符串的起始定界符必须独立一行");
        }

        if (!IsHorizontalWhitespace(segments[^1]))
        {
            throw CreateSyntaxError(
                new SourcePosition(lineNumbers[^1], 0, tokenValue: token.Value),
                token.Value,
                "语法错误：多行原始字符串的结束定界符必须独立一行");
        }

        var indent = segments[^1];
        var outputLines = new List<string>();
        var mapLines = new List<(int Start, int Line, int Column)>();
        var offset = 0;

        for (var i = 1; i < segments.Count - 1; i++)
        {
            var segment = segments[i];
            var sourceLine = lineNumbers[i];
            string output;
            int sourceColumn;
            if (IsHorizontalWhitespace(segment))
            {
                output = string.Empty;
                sourceColumn = 0;
            }
            else
            {
                if (!segment.StartsWith(indent, StringComparison.Ordinal))
                {
                    throw CreateSyntaxError(
                        new SourcePosition(sourceLine, 0, tokenValue: token.Value),
                        token.Value,
                        $"语法错误：多行原始字符串第 {sourceLine} 行缺少闭合定界符共同的缩进前缀 \"{indent}\"");
                }

                output = segment[indent.Length..];
                sourceColumn = indent.Length;
            }

            mapLines.Add((offset, sourceLine, sourceColumn));
            outputLines.Add(output);
            offset += output.Length + 1;
        }

        if (mapLines.Count == 0)
        {
            mapLines.Add((0, lineNumbers[^1], 0));
        }

        return new RawStringDecoded(string.Join("\n", outputLines), new TemplateSourceMap(mapLines));
    }

    private static bool IsHorizontalWhitespace(string text)
    {
        foreach (var ch in text)
        {
            if (ch is not (' ' or '\t')) return false;
        }

        return true;
    }

    private StringTemplateValue ParseTemplateParts(
        string content,
        TemplateSourceMap map,
        SourcePosition templatePosition,
        bool isRaw)
    {
        var parts = new List<LangExpression>();
        var specs = new List<TemplateFormatSpec?>();
        var i = 0;
        var len = content.Length;

        void AddLiteral(string text, int startOffset)
        {
            if (string.IsNullOrEmpty(text)) return;
            var literal = isRaw
                ? LiteralSyntax.RawString(text, map.Map(startOffset))
                : LiteralSyntax.String(text, map.Map(startOffset));
            parts.Add(new ScalarLiteralExpression(literal));
            specs.Add(null);
        }

        while (i < len)
        {
            var iterationStart = i;
            var c = content[i];

            if (c == '{' && i + 1 < len && content[i + 1] == '{')
            {
                AddLiteral("{", i);
                i += 2;
            }
            else if (c == '}')
            {
                if (i + 1 < len && content[i + 1] == '}')
                {
                    AddLiteral("}", i);
                    i += 2;
                }
                else
                {
                    AddLiteral("}", i);
                    i++;
                }
            }
            else if (c == '{')
            {
                // 查找匹配的 }
                i += 1;
                var exprStart = i;
                var braceCount = 1;
                var inString = false;
                var stringChar = '\0';

                while (i < len && braceCount > 0)
                {
                    c = content[i];

                    if (inString)
                    {
                        if (c == '\\' && i + 1 < len)
                        {
                            i += 2;
                            continue;
                        }

                        if (c == stringChar)
                        {
                            inString = false;
                            stringChar = '\0';
                        }

                        i++;
                        continue;
                    }

                    if (c is '"' or '\'')
                    {
                        inString = true;
                        stringChar = c;
                        i++;
                        continue;
                    }

                    if (c == '{')
                    {
                        braceCount++;
                    }
                    else if (c == '}')
                    {
                        braceCount--;
                        if (braceCount == 0) break;
                    }

                    i++;
                }

                if (braceCount != 0)
                {
                    throw CreateSyntaxError(
                        map.Map(Math.Max(0, exprStart - 1)),
                        content.Substring(Math.Max(0, exprStart - 1), Math.Min(2, len - Math.Max(0, exprStart - 1))),
                        "字符串模板中缺少匹配的右花括号 '}'");
                }

                var exprText = content.Substring(exprStart, i - exprStart);
                if (string.IsNullOrWhiteSpace(exprText))
                {
                    throw CreateSyntaxError(
                        map.Map(exprStart),
                        exprText,
                        "语法错误：字符串模板的花括号内不能为空。建议：在花括号内提供有效的表达式，如 ${variableName}。");
                }

                var (expression, spec) = ParseTemplateInterpolation(exprText, exprStart, map, content, isRaw);
                parts.Add(expression);
                specs.Add(spec);
                i++;
            }
            else if (c == '{' && i + 1 >= len)
            {
                throw CreateSyntaxError(
                    map.Map(i),
                    "{",
                    "字符串模板中的花括号未闭合：缺少 '}'");
            }
            else
            {
                var start = i;
                while (i < len && content[i] != '{' && content[i] != '}')
                {
                    i++;
                }

                AddLiteral(content.Substring(start, i - start), start);
            }

            if (i == iterationStart)
            {
                throw CreateSyntaxError(
                    map.Map(i),
                    content.Substring(i, 1),
                    "字符串模板无法继续解析：请检查花括号与引号是否配对");
            }
        }

        return new StringTemplateValue(parts, templatePosition, isRaw, specs);
    }

    private (LangExpression Expression, TemplateFormatSpec? Spec) ParseTemplateInterpolation(
        string exprText,
        int exprStartOffset,
        TemplateSourceMap map,
        string templateContent,
        bool isRaw)
    {
        _ = templateContent;
        _ = isRaw;
        var leading = 0;
        while (leading < exprText.Length && char.IsWhiteSpace(exprText[leading])) leading++;
        var trimmed = exprText.Trim();
        var absoluteTrimStart = exprStartOffset + leading;

        var expressionStartPosition = map.Map(absoluteTrimStart);
        var delimiters = FindTopLevelDelimiters(trimmed);
        var colonPositions = delimiters.Where(d => d.Char == ':').Select(d => d.Index).ToList();
        var commaPositions = delimiters.Where(d => d.Char == ',').Select(d => d.Index).ToList();

        // 先按完整表达式解析；成功说明没有格式子句（例如顶层三元表达式的冒号）。
        var direct = TryParseTemplateExpression(trimmed, expressionStartPosition);
        if (direct is not null && colonPositions.Count == 0 && commaPositions.Count == 0)
        {
            return (direct, null);
        }

        foreach (var colon in colonPositions.AsEnumerable().Reverse())
        {
            var left = trimmed[..colon].TrimEnd();
            var right = trimmed[(colon + 1)..].Trim();
            if (left.Length == 0) continue;

            int? alignment = null;
            string? expressionPart = null;
            var alignmentOffset = colon;
            var leftDirect = default(LangExpression);
            if (TrySplitTrailingAlignment(left, commaPositions.Where(p => p < colon), out var splitExpr, out var width, out var commaIndex, map, absoluteTrimStart))
            {
                leftDirect = TryParseTemplateExpression(splitExpr, expressionStartPosition);
                if (leftDirect is not null)
                {
                    expressionPart = splitExpr;
                    alignment = width;
                    alignmentOffset = commaIndex;
                }
            }

            if (expressionPart is null)
            {
                leftDirect = TryParseTemplateExpression(left, expressionStartPosition);
                if (leftDirect is not null)
                {
                    expressionPart = left;
                }
            }

            if (expressionPart is null) continue;

            if (right.Length == 0)
            {
                throw CreateSyntaxError(
                    map.Map(absoluteTrimStart + colon),
                    ":",
                    "语法错误：字符串模板的格式说明符不能为空");
            }

            ValidateFormatSpecifier(right, map.Map(absoluteTrimStart + colon));
            var expression = leftDirect ?? TryParseTemplateExpression(expressionPart, expressionStartPosition);
            if (expression is null)
            {
                throw CreateSyntaxError(
                    map.Map(absoluteTrimStart),
                    expressionPart,
                    "无法解析字符串模板中的表达式");
            }

            var specPosition = map.Map(absoluteTrimStart + (alignment.HasValue ? alignmentOffset : colon));
            return (expression, new TemplateFormatSpec(right, alignment, specPosition));
        }

        // 仅对齐：expr,width
        if (TrySplitTrailingAlignment(trimmed, commaPositions, out var alignedExpr, out var alignedWidth, out var alignedComma, map, absoluteTrimStart))
        {
            var expression = TryParseTemplateExpression(alignedExpr, expressionStartPosition);
            if (expression is not null)
            {
                return (expression, new TemplateFormatSpec(null, alignedWidth,
                    map.Map(absoluteTrimStart + alignedComma)));
            }
        }

        var parsed = TryParseTemplateExpression(trimmed, expressionStartPosition);
        if (parsed is not null)
        {
            return (parsed, null);
        }

        throw CreateSyntaxError(
            map.Map(absoluteTrimStart),
            trimmed,
            "无法解析字符串模板中的表达式");
    }

    private bool TrySplitTrailingAlignment(
        string text,
        IEnumerable<int> commaCandidates,
        out string expressionText,
        out int width,
        out int commaOffset,
        TemplateSourceMap map,
        int absoluteTrimStart)
    {
        expressionText = string.Empty;
        width = 0;
        commaOffset = -1;

        foreach (var comma in commaCandidates.Reverse())
        {
            var suffix = text[(comma + 1)..].Trim();
            if (suffix.Length == 0) continue;
            var left = text[..comma].TrimEnd();
            if (left.Length == 0) continue;
            if (!IsSignedIntegerLiteral(suffix)) continue;
            if (!long.TryParse(suffix, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed))
            {
                throw CreateSyntaxError(
                    map.Map(absoluteTrimStart + comma),
                    suffix,
                    "语法错误：字符串模板的对齐宽度超出范围");
            }

            if (Math.Abs(parsed) > 4096)
            {
                throw CreateSyntaxError(
                    map.Map(absoluteTrimStart + comma),
                    suffix,
                    "语法错误：字符串模板的对齐宽度绝对值不能超过 4096");
            }

            expressionText = left;
            width = (int)parsed;
            commaOffset = comma;
            return true;
        }

        return false;
    }

    private static bool IsSignedIntegerLiteral(string text)
    {
        var index = text.Length > 0 && (text[0] == '+' || text[0] == '-') ? 1 : 0;
        if (index == text.Length) return false;
        for (; index < text.Length; index++)
        {
            if (text[index] is < '0' or > '9') return false;
        }

        return true;
    }

    private void ValidateFormatSpecifier(string format, SourcePosition position)
    {
        if (format.Length is < 1 or > 3)
        {
            throw CreateSyntaxError(position, format,
                $"语法错误：不支持的字符串模板格式说明符 '{format}'（支持 F、P、D、X，精度 0-99）");
        }

        var kind = char.ToUpperInvariant(format[0]);
        if (kind is not ('F' or 'P' or 'D' or 'X'))
        {
            throw CreateSyntaxError(position, format,
                $"语法错误：不支持的字符串模板格式说明符 '{format}'（支持 F、P、D、X，精度 0-99）");
        }

        var digits = format[1..];
        if (digits.Length > 0 && !digits.All(char.IsDigit))
        {
            throw CreateSyntaxError(position, format,
                $"语法错误：不支持的字符串模板格式说明符 '{format}'（支持 F、P、D、X，精度 0-99）");
        }

        if (digits.Length > 0 && int.Parse(digits, CultureInfo.InvariantCulture) > 99)
        {
            throw CreateSyntaxError(position, format,
                "语法错误：字符串模板格式精度必须在 0-99 之间");
        }
    }

    private List<(char Char, int Index)> FindTopLevelDelimiters(string text)
    {
        var result = new List<(char Char, int Index)>();
        var parenDepth = 0;
        var bracketDepth = 0;
        var braceDepth = 0;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '"' or '\'')
            {
                var quote = c;
                i++;
                while (i < text.Length)
                {
                    if (text[i] == '\\' && i + 1 < text.Length)
                    {
                        i += 2;
                        continue;
                    }

                    if (text[i] == quote) break;
                    i++;
                }

                continue;
            }

            switch (c)
            {
                case '(':
                    parenDepth++;
                    break;
                case ')':
                    parenDepth = Math.Max(0, parenDepth - 1);
                    break;
                case '[':
                    bracketDepth++;
                    break;
                case ']':
                    bracketDepth = Math.Max(0, bracketDepth - 1);
                    break;
                case '{':
                    braceDepth++;
                    break;
                case '}':
                    braceDepth = Math.Max(0, braceDepth - 1);
                    break;
                case ':' when parenDepth == 0 && bracketDepth == 0 && braceDepth == 0:
                case ',' when parenDepth == 0 && bracketDepth == 0 && braceDepth == 0:
                    result.Add((c, i));
                    break;
            }
        }

        return result;
    }

    private LangExpression? TryParseTemplateExpression(string exprStr, SourcePosition position)
    {
        try
        {
            // 用换行与空格补齐目标位置，使表达式节点的位置映射回模板源码。
            var linePadding = new string('\n', Math.Max(0, position.Line - 1));
            var columnPadding = new string(' ', Math.Max(0, position.Column));
            var source = linePadding + columnPadding + exprStr;
            var exprTokens = LangTokenizer.Tokenize(source);
            var exprParser = new LangParser(exprTokens, source, $"{Context.FileName}:template");
            return exprParser.ParseExpressionEntry();
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return null;
        }
    }
}
