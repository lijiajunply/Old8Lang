using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Syntax;

namespace Old8Lang.LangParser.Parsers;

public partial class StatementParser
{
    internal OldStatement? TryParseTypeDeclaration()
    {
        if (Context.IsInsideClassBody || Context.IsInsideInterfaceBody || Context.FunctionScopeDepth > 0 ||
            Context.BlockNestingDepth > 0)
        {
            if (ContextualKeywordRegistry.HasIdentity(CurrentToken, ContextualKeywordType.Distinct) &&
                Peek().Type == LangTokenType.Identifier && Peek(2).Type == LangTokenType.Assignment ||
                ContextualKeywordRegistry.HasIdentity(CurrentToken, ContextualKeywordType.Type) &&
                Peek().Type == LangTokenType.Identifier &&
                (Peek(2).Type == LangTokenType.Assignment ||
                 Peek(2).Type == LangTokenType.LessThan && HasGenericHeaderBeforeAssignment()))
            {
                throw CreateSyntaxError("类型声明只能在模块顶层书写，不能放在函数、类或嵌套块内");
            }

            return null;
        }

        if (ContextualKeywordRegistry.HasIdentity(CurrentToken, ContextualKeywordType.Distinct))
        {
            if (Peek().Type != LangTokenType.Identifier || Peek(2).Type != LangTokenType.Assignment)
                return null;
            return ParseTypeDeclaration(isDistinct: true);
        }

        if (!ContextualKeywordRegistry.HasIdentity(CurrentToken, ContextualKeywordType.Type))
            return null;
        if (Peek().Type != LangTokenType.Identifier)
            return null;
        var afterName = Peek(2);
        if (afterName.Type == LangTokenType.Assignment)
            return ParseTypeDeclaration(isDistinct: false);
        if (afterName.Type == LangTokenType.LessThan && HasGenericHeaderBeforeAssignment())
            return ParseTypeDeclaration(isDistinct: false);
        return null;
    }

    private bool HasGenericHeaderBeforeAssignment()
    {
        var index = CurrentIndex + 2;
        var depth = 0;
        while (index < Tokens.Count)
        {
            var type = Tokens[index].Type;
            if (type == LangTokenType.LessThan) depth++;
            else if (type == LangTokenType.GreaterThan)
            {
                depth--;
                if (depth == 0)
                    return index + 1 < Tokens.Count && Tokens[index + 1].Type == LangTokenType.Assignment;
            }
            else if (type is LangTokenType.EndOfFile or LangTokenType.Semicolon)
                return false;
            index++;
        }
        return false;
    }

    private TypeAliasDeclaration ParseTypeDeclaration(bool isDistinct)
    {
        var keywordToken = CurrentToken;
        var position = CreateSourcePosition(keywordToken);
        CurrentIndex++;

        if (CurrentToken.Type != LangTokenType.Identifier)
            throw CreateSyntaxError("类型声明缺少类型名称");
        var name = CurrentToken.Value;
        CurrentIndex++;

        var typeParameters = new List<string>();
        if (CurrentToken.Type == LangTokenType.LessThan)
        {
            CurrentIndex++;
            while (true)
            {
                if (CurrentToken.Type != LangTokenType.Identifier)
                    throw CreateSyntaxError("类型参数必须是标识符");
                typeParameters.Add(CurrentToken.Value);
                CurrentIndex++;
                if (CurrentToken.Type == LangTokenType.Assignment)
                {
                    CurrentIndex++;
                    _ = ParseTypeExpression([], []);
                }
                if (CurrentToken.Type == LangTokenType.Comma)
                {
                    CurrentIndex++;
                    continue;
                }
                break;
            }
            Expect(LangTokenType.GreaterThan);
        }

        Expect(LangTokenType.Assignment);

        if (isDistinct)
        {
            var baseType = ParseTypeExpression([], []);
            return new TypeAliasDeclaration(name, typeParameters, baseType, [], [baseType], null, true,
                baseType, position);
        }

        var literals = new List<TypeAliasLiteralConstraint>();
        var broadTypes = new List<string>();
        var targetType = ParseTypeExpression(literals, broadTypes);
        LangExpression? refinement = null;
        if (CurrentToken.Type == LangTokenType.Where)
        {
            CurrentIndex++;
            refinement = _expressionParser.ParseExpression();
        }

        return new TypeAliasDeclaration(name, typeParameters, targetType, literals, broadTypes, refinement,
            false, null, position);
    }

    private string ParseTypeExpression(List<TypeAliasLiteralConstraint> literals, List<string> broadTypes)
    {
        var first = ParseIntersectionTypeExpression(literals, broadTypes);
        var parts = new List<string> { first };
        while (CurrentToken.Type == LangTokenType.Pipe)
        {
            CurrentIndex++;
            parts.Add(ParseIntersectionTypeExpression(literals, broadTypes));
        }
        return string.Join("|", parts.Distinct(StringComparer.Ordinal));
    }

    private string ParseIntersectionTypeExpression(List<TypeAliasLiteralConstraint> literals,
        List<string> broadTypes)
    {
        var first = ParsePrimaryTypeExpression(literals, broadTypes);
        var parts = new List<string> { first };
        while (CurrentToken.Type == LangTokenType.Ampersand)
        {
            CurrentIndex++;
            parts.Add(ParsePrimaryTypeExpression(literals, broadTypes));
        }
        return string.Join("&", parts.Distinct(StringComparer.Ordinal));
    }

    private string ParsePrimaryTypeExpression(List<TypeAliasLiteralConstraint> literals, List<string> broadTypes) =>
        ApplyNullableTypeSuffix(ParsePrimaryTypeExpressionCore(literals, broadTypes));

    private string ApplyNullableTypeSuffix(string typeText)
    {
        var result = typeText;
        while (CurrentToken.Type == LangTokenType.Question)
        {
            CurrentIndex++;
            result = ContainsTopLevelArrowToken(result) ? $"({result})?" : result + "?";
        }

        return result;
    }

    private static bool ContainsTopLevelArrowToken(string text)
    {
        var depth = 0;
        for (var index = 0; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '(' or '<' or '[':
                    depth++;
                    break;
                case ')' or '>' or ']':
                    depth = Math.Max(0, depth - 1);
                    break;
                case '-' when depth == 0 && index + 1 < text.Length && text[index + 1] == '>':
                    return true;
            }
        }

        return false;
    }

    private string ParsePrimaryTypeExpressionCore(List<TypeAliasLiteralConstraint> literals, List<string> broadTypes)
    {
        if (CurrentToken.Type == LangTokenType.Async)
        {
            CurrentIndex++;
            var inner = ParseTypeExpression(literals, broadTypes);
            return $"async {inner}";
        }

        if (CurrentToken.Type == LangTokenType.String)
        {
            var token = CurrentToken;
            var value = token.Value;
            CurrentIndex++;
            literals.Add(new TypeAliasLiteralConstraint(LiteralKind.String, value,
                new SourcePosition(token.Line, token.Column)));
            return "string";
        }

        if (CurrentToken.Type == LangTokenType.Number ||
            (CurrentToken.Type == LangTokenType.Minus && Peek().Type == LangTokenType.Number))
        {
            var negative = CurrentToken.Type == LangTokenType.Minus;
            var token = negative ? Peek() : CurrentToken;
            var tokenPosition = new SourcePosition(token.Line, token.Column);
            if (token.Value.Contains('.') || token.Value.Contains('e') || token.Value.Contains('E'))
                throw CreateSyntaxError(tokenPosition, token.Value, "字面量类型首版不支持浮点数");
            if (!int.TryParse(negative ? "-" + token.Value : token.Value,
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var intValue))
                throw CreateSyntaxError(tokenPosition, token.Value, "整数字面量类型超出 32 位范围");
            CurrentIndex += negative ? 2 : 1;
            literals.Add(new TypeAliasLiteralConstraint(LiteralKind.Int, intValue, tokenPosition));
            return "int";
        }

        if (CurrentToken.Type is LangTokenType.True or LangTokenType.False)
        {
            var token = CurrentToken;
            var value = token.Type == LangTokenType.True;
            CurrentIndex++;
            literals.Add(new TypeAliasLiteralConstraint(LiteralKind.Bool, value,
                new SourcePosition(token.Line, token.Column)));
            return "bool";
        }

        if (CurrentToken.Type == LangTokenType.LeftParen)
        {
            CurrentIndex++;
            var savedBroadCount = broadTypes.Count;
            var savedLiteralCount = literals.Count;
            var parts = new List<string>();
            if (CurrentToken.Type != LangTokenType.RightParen)
            {
                while (true)
                {
                    parts.Add(ParseTypeExpression(literals, broadTypes));
                    if (CurrentToken.Type == LangTokenType.Comma)
                    {
                        CurrentIndex++;
                        continue;
                    }
                    break;
                }
            }
            Expect(LangTokenType.RightParen);
            if (CurrentToken.Type == LangTokenType.Arrow)
            {
                CurrentIndex++;
                var returnType = ParseTypeExpression(literals, broadTypes);
                var functionType = $"({string.Join(",", parts)})->{returnType}";
                if (broadTypes.Count > savedBroadCount)
                    broadTypes.RemoveRange(savedBroadCount, broadTypes.Count - savedBroadCount);
                if (literals.Count > savedLiteralCount)
                    literals.RemoveRange(savedLiteralCount, literals.Count - savedLiteralCount);
                broadTypes.Add(functionType);
                return functionType;
            }
            if (parts.Count == 1)
                return parts[0];
            throw CreateSyntaxError("括号内的类型列表缺少 '->' 函数返回类型");
        }

        if (CurrentToken.Type == LangTokenType.LeftBracket)
        {
            CurrentIndex++;
            var element = ParseTypeExpression(literals, broadTypes);
            Expect(LangTokenType.RightBracket);
            return $"[{element}]";
        }

        if (CurrentToken.Type is LangTokenType.Identifier or LangTokenType.Null)
        {
            var token = CurrentToken;
            var typeName = token.Value;
            CurrentIndex++;
            if (CurrentToken.Type == LangTokenType.LessThan)
            {
                CurrentIndex++;
                var args = new List<string>();
                while (true)
                {
                    args.Add(ParseTypeExpression(literals, broadTypes));
                    if (CurrentToken.Type == LangTokenType.Comma)
                    {
                        CurrentIndex++;
                        continue;
                    }
                    break;
                }
                Expect(LangTokenType.GreaterThan);
                typeName += $"<{string.Join(",", args)}>";
            }
            while (CurrentToken.Type == LangTokenType.Question)
            {
                CurrentIndex++;
                typeName += "?";
            }
            broadTypes.Add(typeName);
            return typeName;
        }

        throw CreateSyntaxError($"期望类型表达式，但得到 {CurrentToken.Type}");
    }
}
