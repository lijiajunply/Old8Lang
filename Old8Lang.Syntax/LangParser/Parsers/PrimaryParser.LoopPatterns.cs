using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Syntax;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// Primary 表达式解析器 - 循环与结构模式辅助解析
/// </summary>
public partial class PrimaryParser
{
    private string ParseStructuralTypeName()
    {
        if (CurrentToken.Type is not (LangTokenType.Identifier or LangTokenType.Null))
            throw CreateSyntaxError($"期望类型名称，但得到 {CurrentToken.Type}");
        var typeName = functionParser.ParseStructuralPatternTypeAnnotation();
        if (string.IsNullOrEmpty(typeName))
            throw CreateSyntaxError("类型注解不能为空");
        return typeName;
    }

    private object? ParseStructuralLiteralValue()
    {
        var negative = false;
        if (CurrentToken.Type == LangTokenType.Minus)
        {
            negative = true;
            CurrentIndex++;
        }
        var token = CurrentToken;
        object? value = token.Type switch
        {
            LangTokenType.Number => token.Value.Contains('.') || token.Value.Contains('e') || token.Value.Contains('E')
                ? double.Parse(token.Value, System.Globalization.CultureInfo.InvariantCulture)
                : long.Parse(token.Value, System.Globalization.CultureInfo.InvariantCulture),
            LangTokenType.String => token.Value,
            LangTokenType.Char => LiteralSyntax.Char(token.Value, CreateSourcePosition(token)).LiteralValue,
            LangTokenType.True => true,
            LangTokenType.False => false,
            LangTokenType.Null => null,
            _ => throw CreateSyntaxError($"期望字面量，但得到 {token.Type}")
        };
        CurrentIndex++;
        if (negative)
        {
            if (value is long l) value = -l;
            else if (value is double d) value = -d;
            else throw CreateSyntaxError("负号只能用于数字字面量模式");
        }
        return value;
    }

    private StructuralTuplePattern ParseStructuralTuplePattern(
        List<(string Name, SourcePosition Position)> bindings)
    {
        var openToken = CurrentToken;
        var position = new SourcePosition(openToken.Line, openToken.Column, tokenValue: openToken.Value);
        Expect(LangTokenType.LeftParen);
        var elements = new List<StructuralPattern>();
        if (CurrentToken.Type == LangTokenType.RightParen)
            throw CreateSyntaxError("元组模式至少需要 2 个元素");

        while (true)
        {
            if (CurrentToken.Type == LangTokenType.EndOfFile)
                throw CreateSyntaxError("元组模式缺少右括号 ')'");
            elements.Add(ParseStructuralPatternElement(bindings));
            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
                if (CurrentToken.Type == LangTokenType.RightParen)
                    break;
                continue;
            }
            break;
        }
        Expect(LangTokenType.RightParen);
        if (elements.Count < 2)
            throw CreateSyntaxError("元组模式至少需要 2 个元素");
        return new StructuralTuplePattern(elements, position);
    }

    private StructuralRangePattern ParseStructuralRangePattern()
    {
        var openToken = CurrentToken;
        var position = new SourcePosition(openToken.Line, openToken.Column, tokenValue: openToken.Value);
        Expect(LangTokenType.LeftBracket);
        var start = ParseStructuralLiteralValue();
        bool includeStart, includeEnd;
        switch (CurrentToken.Type)
        {
            case LangTokenType.Wavy:
                includeStart = true; includeEnd = true; break;
            case LangTokenType.WavyLessThan:
                includeStart = true; includeEnd = false; break;
            case LangTokenType.GreaterThanWavy:
                includeStart = false; includeEnd = true; break;
            case LangTokenType.GreaterThanWavyLessThan:
                includeStart = false; includeEnd = false; break;
            default:
                throw CreateSyntaxError($"期望范围操作符 (~, ~<, >~, >~<)，但得到 {CurrentToken.Type}");
        }
        CurrentIndex++;
        var end = ParseStructuralLiteralValue();
        Expect(LangTokenType.RightBracket);
        return new StructuralRangePattern(start, end, includeStart, includeEnd, position);
    }

    private StructuralUnionPattern ParseQualifiedTagPattern(
        List<(string Name, SourcePosition Position)> bindings)
    {
        var first = CurrentToken;
        var position = new SourcePosition(first.Line, first.Column, tokenValue: first.Value);
        var segments = new List<string> { first.Value };
        Expect(LangTokenType.Identifier);
        while (CurrentToken.Type == LangTokenType.Dot)
        {
            Expect(LangTokenType.Dot);
            if (CurrentToken.Type != LangTokenType.Identifier)
                throw CreateSyntaxError($"限定的标签模式期望标签名，但得到 {CurrentToken.Type}");
            var segment = CurrentToken.Value;
            CurrentIndex++;
            if (CurrentToken.Type == LangTokenType.LeftParen)
            {
                var payloads = new List<StructuralPattern>();
                Expect(LangTokenType.LeftParen);
                while (CurrentToken.Type != LangTokenType.RightParen)
                {
                    if (CurrentToken.Type == LangTokenType.EndOfFile)
                        throw CreateSyntaxError("限定标签模式缺少右括号 ')'");
                    payloads.Add(ParseStructuralPatternElement(bindings));
                    if (CurrentToken.Type == LangTokenType.Comma)
                    {
                        Expect(LangTokenType.Comma);
                        if (CurrentToken.Type == LangTokenType.RightParen)
                            break;
                    }
                    else break;
                }
                Expect(LangTokenType.RightParen);
                return new StructuralUnionPattern(string.Join('.', segments), segment, payloads, position);
            }
            segments.Add(segment);
        }
        if (segments.Count < 2)
            throw CreateSyntaxError("限定的标签模式需要 '类型.标签' 形式");
        var tag = segments[^1];
        segments.RemoveAt(segments.Count - 1);
        return new StructuralUnionPattern(string.Join('.', segments), tag, [], position);
    }

    /// <summary>解析 for-in / async for-in 头部的模式，并校验重复绑定。</summary>
    internal StructuralPattern ParseLoopPattern(out List<(string Name, SourcePosition Position)> bindings)
    {
        bindings = [];
        var pattern = ParseStructuralPatternElement(bindings);
        EnsureUniqueStructuralBindings(bindings);
        return pattern;
    }

    /// <summary>
    /// 解析剩余捕获 '..rest' 或 '.._'。
    /// </summary>
    private StructuralRestPattern ParseStructuralRest(List<(string Name, SourcePosition Position)> bindings)
    {
        var dotToken = CurrentToken;
        var position = new SourcePosition(dotToken.Line, dotToken.Column, tokenValue: dotToken.Value);
        Expect(LangTokenType.DotDot);

        if (CurrentToken.Type != LangTokenType.Identifier)
            throw CreateSyntaxError($"剩余捕获 '..' 后必须是标识符或 '_'，但得到 {CurrentToken.Type}");

        var nameToken = CurrentToken;
        var namePosition = new SourcePosition(nameToken.Line, nameToken.Column, tokenValue: nameToken.Value);
        var name = nameToken.Value;
        Expect(LangTokenType.Identifier);

        var isDiscard = name == "_";
        if (!isDiscard)
            bindings.Add((name, namePosition));

        return new StructuralRestPattern(name, isDiscard, position);
    }

    /// <summary>
    /// 解析结构模式 case 的可选守卫：if 条件。
    /// </summary>
    private LangExpression? ParseOptionalStructuralGuard()
    {
        if (CurrentToken.Type != LangTokenType.If)
            return null;
        Expect(LangTokenType.If);
        var savedGuardDepth = Context.EnterMatchGuard();
        try
        {
            return expressionParserFactory().ParseExpression();
        }
        finally
        {
            Context.ExitMatchGuard(savedGuardDepth);
        }
    }

    /// <summary>
    /// 校验同一结构模式内绑定变量不重复。
    /// </summary>
    private void EnsureUniqueStructuralBindings(List<(string Name, SourcePosition Position)> bindings)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, position) in bindings)
        {
            if (!seen.Add(name))
                throw CreateSyntaxError($"结构模式中重复绑定变量 '{name}'（行 {position.Line}）");
        }
    }
}
