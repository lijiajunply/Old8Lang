using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;

namespace Old8Lang.LangParser.Parsers;

/// <summary>Primary 表达式解析器 - or 模式（|）解析</summary>
public partial class PrimaryParser
{
    /// <summary>
    /// 在当前 case 模式范围内查找顶层的 <c>|</c>（括号/花括号/方括号内部属于嵌套模式或类型注解）。
    /// 用于把 <c>case 1 | 2</c> 等分支交给模式级解析，而不是普通表达式解析。
    /// </summary>
    private bool HasTopLevelPatternPipe()
    {
        var depth = 0;
        for (var index = CurrentIndex; index < Context.Tokens.Count; index++)
        {
            var type = Context.Tokens[index].Type;
            if (type is LangTokenType.LeftParen or LangTokenType.LeftBracket or LangTokenType.LeftBrace)
            {
                depth++;
                continue;
            }

            if (type is LangTokenType.RightParen or LangTokenType.RightBracket or LangTokenType.RightBrace)
            {
                if (depth > 0) depth--;
                continue;
            }

            if (depth != 0) continue;
            if (type == LangTokenType.Pipe) return true;
            if (type is LangTokenType.Arrow or LangTokenType.If or LangTokenType.EndOfFile) return false;
        }

        return false;
    }

    private MatchCase ParseMatchOrPatternCase(bool isSwitchSyntax)
    {
        var bindings = new List<(string Name, SourcePosition Position)>();
        var pattern = ParseStructuralPatternElement(bindings);
        EnsureUniqueStructuralBindings(bindings);
        var guard = ParseOptionalStructuralGuard();
        ExpectMatchArrow(isSwitchSyntax);
        var resultExpr = ParseMatchResultExpression();
        if (pattern is StructuralOrPattern orPattern)
            return new MatchCase(orPattern, resultExpr, guard);
        if (pattern is StructuralTypePattern typedPattern)
            return new MatchCase(typedPattern.BindingName ?? "_", typedPattern.TypeName, resultExpr, guard);
        return new MatchCase(new StructuralOrPattern([pattern], pattern.Position), resultExpr, guard);
    }

    private bool HasTopLevelIfPatternPipe()
    {
        var depth = 0;
        for (var index = CurrentIndex; index < Context.Tokens.Count; index++)
        {
            var type = Context.Tokens[index].Type;
            if (type is LangTokenType.LeftParen or LangTokenType.LeftBracket or LangTokenType.LeftBrace)
            {
                depth++;
                continue;
            }

            if (type is LangTokenType.RightParen or LangTokenType.RightBracket or LangTokenType.RightBrace)
            {
                if (depth == 0) return false;
                depth--;
                continue;
            }

            if (depth != 0) continue;
            if (type == LangTokenType.Pipe) return true;
            if (type is LangTokenType.Arrow or LangTokenType.And or LangTokenType.Or or LangTokenType.Xor
                or LangTokenType.Semicolon or LangTokenType.EndOfFile)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// 解析 <c>if x is P1 | P2</c> 的 or 模式：裸标识符按类型名处理，联合标签/字面量与结构模式沿用统一原子解析。
    /// </summary>
    private StructuralPattern ParseIfOrPattern(List<(string Name, SourcePosition Position)> bindings)
    {
        var position = CreateSourcePosition(CurrentToken);
        var firstBindings = new List<(string Name, SourcePosition Position)>();
        var first = ParseIfPatternAlternative(firstBindings);
        EnsureUniqueStructuralBindings(firstBindings);
        var expectedNames = firstBindings.Select(static binding => binding.Name).ToHashSet(StringComparer.Ordinal);
        var alternatives = new List<StructuralPattern> { first };
        while (CurrentToken.Type == LangTokenType.Pipe)
        {
            Expect(LangTokenType.Pipe);
            if (CurrentToken.Type is LangTokenType.EndOfFile or LangTokenType.RightParen)
                throw CreateSyntaxError(position, "|", "or 模式运算符 '|' 后缺少模式");
            var alternativeBindings = new List<(string Name, SourcePosition Position)>();
            var alternative = ParseIfPatternAlternative(alternativeBindings);
            EnsureUniqueStructuralBindings(alternativeBindings);
            var actualNames = alternativeBindings.Select(static binding => binding.Name).ToHashSet(StringComparer.Ordinal);
            if (!expectedNames.SetEquals(actualNames))
            {
                var expected = string.Join(", ", expectedNames.OrderBy(static name => name, StringComparer.Ordinal));
                var actual = string.Join(", ", actualNames.OrderBy(static name => name, StringComparer.Ordinal));
                throw CreateSyntaxError(position, "|",
                    $"or 模式各分支绑定的变量集合必须一致（期望 [{expected}]，实际 [{actual}]）");
            }

            alternatives.Add(alternative);
        }

        bindings.AddRange(firstBindings);
        return new StructuralOrPattern(alternatives, position);
    }

    private StructuralPattern ParseIfPatternAlternative(List<(string Name, SourcePosition Position)> bindings)
    {
        var token = CurrentToken;
        var position = CreateSourcePosition(token);
        if (token.Type == LangTokenType.Identifier && token.Value != "_" &&
            Peek().Type is not (LangTokenType.Colon or LangTokenType.Dot) &&
            !LooksLikeUnionPattern())
        {
            Expect(LangTokenType.Identifier);
            var typeName = token.Value;
            if (CurrentToken.Type == LangTokenType.LessThan)
            {
                var raw = ParseGenericTypeArguments();
                typeName = typeName + "<" + raw + ">";
            }

            return new StructuralTypePattern(typeName, null, position);
        }

        return ParseStructuralPatternAtom(bindings);
    }

    /// <summary>
    /// 解析结构模式元素，并支持模式级 <c>|</c> 多选一组合（各分支绑定变量集合必须一致）。
    /// </summary>
    private StructuralPattern ParseStructuralPatternElement(List<(string Name, SourcePosition Position)> bindings)
    {
        var position = CreateSourcePosition(CurrentToken);
        var firstBindings = new List<(string Name, SourcePosition Position)>();
        var first = ParseStructuralPatternAtom(firstBindings);
        if (CurrentToken.Type != LangTokenType.Pipe)
        {
            bindings.AddRange(firstBindings);
            return first;
        }

        EnsureUniqueStructuralBindings(firstBindings);
        var expectedNames = firstBindings.Select(static binding => binding.Name).ToHashSet(StringComparer.Ordinal);
        var alternatives = new List<StructuralPattern> { first };
        while (CurrentToken.Type == LangTokenType.Pipe)
        {
            Expect(LangTokenType.Pipe);
            if (CurrentToken.Type is LangTokenType.Arrow or LangTokenType.If or LangTokenType.EndOfFile)
                throw CreateSyntaxError("or 模式运算符 '|' 后缺少模式");
            var alternativeBindings = new List<(string Name, SourcePosition Position)>();
            var alternative = ParseStructuralPatternAtom(alternativeBindings);
            EnsureUniqueStructuralBindings(alternativeBindings);
            var actualNames = alternativeBindings.Select(static binding => binding.Name).ToHashSet(StringComparer.Ordinal);
            if (!expectedNames.SetEquals(actualNames))
            {
                var expected = string.Join(", ", expectedNames.OrderBy(static name => name, StringComparer.Ordinal));
                var actual = string.Join(", ", actualNames.OrderBy(static name => name, StringComparer.Ordinal));
                throw CreateSyntaxError(position, "|",
                    $"or 模式各分支绑定的变量集合必须一致（期望 [{expected}]，实际 [{actual}]）");
            }

            alternatives.Add(alternative);
        }

        bindings.AddRange(firstBindings);
        return new StructuralOrPattern(alternatives, position);
    }

    /// <summary>
    /// 解析单个结构模式元素（不含顶层 <c>|</c> 组合）：变量、类型绑定、'_'、字面量、元组、对象/列表/范围或联合标签。
    /// </summary>
    private StructuralPattern ParseStructuralPatternAtom(List<(string Name, SourcePosition Position)> bindings)
    {
        var token = CurrentToken;
        var position = new SourcePosition(token.Line, token.Column, tokenValue: token.Value);

        if (token.Type == LangTokenType.LeftParen)
            return ParseStructuralTuplePattern(bindings);

        if (token.Type == LangTokenType.LeftBrace)
            return ParseObjectPattern(bindings);

        if (token.Type == LangTokenType.LeftBracket)
        {
            if (LooksLikeListPattern())
                return ParseListPattern(bindings);
            return ParseStructuralRangePattern();
        }

        if (token.Type == LangTokenType.Identifier)
        {
            if (LooksLikeUnionPattern())
                return ParseUnionPattern(bindings);
            if (Peek().Type == LangTokenType.Dot)
                return ParseQualifiedTagPattern(bindings);

            Expect(LangTokenType.Identifier);
            if (token.Value == "_")
            {
                if (CurrentToken.Type == LangTokenType.Colon)
                {
                    Expect(LangTokenType.Colon);
                    var typeName = ParseStructuralTypeName();
                    return new StructuralTypePattern(typeName, null, position);
                }
                return new StructuralWildcardPattern(position);
            }
            if (CurrentToken.Type == LangTokenType.Colon)
            {
                Expect(LangTokenType.Colon);
                var typeName = ParseStructuralTypeName();
                bindings.Add((token.Value, position));
                return new StructuralTypePattern(typeName, token.Value, position);
            }
            bindings.Add((token.Value, position));
            return new StructuralBindingPattern(token.Value, position);
        }

        if (token.Type is LangTokenType.Number or LangTokenType.String
            or LangTokenType.Char or LangTokenType.True or LangTokenType.False
            or LangTokenType.Null or LangTokenType.Minus)
        {
            return new StructuralLiteralPattern(ParseStructuralLiteralValue(), position);
        }

        throw CreateSyntaxError($"结构模式元素仅支持变量、类型绑定、'_'、字面量、元组或嵌套对象/列表/联合模式，但得到 {token.Type}");
    }
}
