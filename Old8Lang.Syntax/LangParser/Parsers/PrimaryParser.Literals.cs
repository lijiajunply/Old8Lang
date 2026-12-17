using Old8Lang.AST.Expression;
using Old8Lang.Syntax;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// Primary 表达式解析器 - 字面量解析
/// </summary>
public partial class PrimaryParser
{
    public LangId ParseIdentifier()
    {
        if (CurrentToken.Type == LangTokenType.Identifier &&
            Context.IsNameBlockedOutsideBranch(CurrentToken.Value) &&
            !Context.IsAllowedInCurrentIfCondition(CurrentToken.Value))
            throw CreateSyntaxError(
                $"语法错误：条件模式绑定 '{CurrentToken.Value}' 只能在匹配成功的分支及其后续 and 项内读取");
        return ParseIdentifierToken();
    }

    /// <summary>
    /// 解析字符串字面量
    /// </summary>
    /// <returns>字符串值</returns>

    public ScalarLiteralExpression ParseStringLiteral()
    {
        var stringToken = CurrentToken;
        var position = new SourcePosition(stringToken.Line, stringToken.Column, tokenValue: stringToken.Value);
        var value = stringToken.Value;
        Expect(LangTokenType.String);
        return new ScalarLiteralExpression(LiteralSyntax.String(value, position));
    }

    public ScalarLiteralExpression ParseRawStringLiteral()
    {
        var rawToken = CurrentToken;
        var position = CreateSourcePosition(rawToken);
        var body = rawToken.Value;
        Expect(LangTokenType.RawString);
        var decoded = DecodeRawStringBody(rawToken, body);
        return new ScalarLiteralExpression(LiteralSyntax.RawString(decoded.Text, position));
    }

    /// <summary>
    /// 解析字符字面量
    /// </summary>
    /// <returns>字符值</returns>

    public ScalarLiteralExpression ParseCharLiteral()
    {
        var charToken = CurrentToken;
        var position = new SourcePosition(charToken.Line, charToken.Column, tokenValue: charToken.Value);
        var value = charToken.Value;
        Expect(LangTokenType.Char);

        return new ScalarLiteralExpression(LiteralSyntax.Char(value, position));
    }

    /// <summary>
    /// 解析整数字面量
    /// </summary>
    /// <returns>整数值或双精度浮点数值</returns>

    public ScalarLiteralExpression ParseIntLiteral()
    {
        var numberToken = CurrentToken;
        var position = CreateSourcePosition(numberToken);
        var value = numberToken.Value;
        Expect(LangTokenType.Number);

        if (LiteralSyntax.TryParseInteger(value, position, out var literal))
            return new ScalarLiteralExpression(literal);

        throw CreateSyntaxError($"无法解析数字字面量 '{value}'");
    }

    /// <summary>
    /// 解析双精度字面量
    /// </summary>
    /// <returns>双精度值</returns>

    public ScalarLiteralExpression ParseDoubleLiteral()
    {
        var numberToken = CurrentToken;
        var position = CreateSourcePosition(numberToken);
        var value = numberToken.Value;
        Expect(LangTokenType.Number);
        if (LiteralSyntax.TryParseDouble(value, position, out var literal))
            return new ScalarLiteralExpression(literal);

        throw CreateSyntaxError("无法解析双精度字面量");
    }

    /// <summary>
    /// 解析布尔字面量
    /// </summary>
    /// <returns>布尔值</returns>

    public ScalarLiteralExpression ParseBoolLiteral()
    {
        var boolToken = CurrentToken;
        var position = CreateSourcePosition(boolToken);
        var value = boolToken.Type == LangTokenType.True;
        Expect(boolToken.Type);
        return new ScalarLiteralExpression(LiteralSyntax.Bool(value, position));
    }


    public ScalarLiteralExpression ParseNullLiteral()
    {
        var nullToken = CurrentToken;
        var position = CreateSourcePosition(nullToken);
        Expect(LangTokenType.Null);
        return new ScalarLiteralExpression(LiteralSyntax.Null(position));
    }
}
