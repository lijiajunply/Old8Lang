using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// Primary 表达式解析器 - 模式匹配解析
/// </summary>
public partial class PrimaryParser
{
    private void ExpectMatchArrow(bool isSwitchSyntax)
    {
        if (CurrentToken.Type == LangTokenType.LeftBrace)
        {
            var keyword = isSwitchSyntax ? "switch" : "match";
            throw CreateSyntaxError(
                $"语法错误：{keyword} 表达式分支必须使用 '->'，不能混写块分支 '{{ ... }}'");
        }

        Expect(LangTokenType.Arrow);
    }

    private LangExpression ParseMatchResultExpression()
    {
        return CurrentToken.Type == LangTokenType.Throw
            ? expressionParserFactory().ParseThrowExpression()
            : expressionParserFactory().ParseExpression();
    }

    private LangExpression ParseMatchExpression()
    {
        var matchToken = CurrentToken;
        var isSwitchSyntax = matchToken.Type == LangTokenType.Switch;
        var position = new SourcePosition(matchToken.Line, matchToken.Column, tokenValue: matchToken.Value);
        Expect(isSwitchSyntax ? LangTokenType.Switch : LangTokenType.Match);

        // 解析被匹配的表达式
        var matchValue = expressionParserFactory().ParseExpression();

        // 期望左花括号
        Expect(LangTokenType.LeftBrace);

        // 解析所有 case 分支
        var cases = new List<MatchCase>();
        while (CurrentToken.Type == LangTokenType.Case || CurrentToken.Type == LangTokenType.Default)
        {
            // 处理 default 分支 (相当于通配符)
            if (CurrentToken.Type == LangTokenType.Default)
            {
                Expect(LangTokenType.Default);
                ExpectMatchArrow(isSwitchSyntax);
                var resultExpr = ParseMatchResultExpression();
                cases.Add(new MatchCase("_", resultExpr, isWildcard: true));
                continue;
            }

            Expect(LangTokenType.Case);

            // 检查模式类型
            // 1. 通配符: case _ -> expression
            if (CurrentToken is { Type: LangTokenType.Identifier, Value: "_" })
            {
                Expect(LangTokenType.Identifier); // 消费 _
                ExpectMatchArrow(isSwitchSyntax);
                var resultExpr = ParseMatchResultExpression();
                cases.Add(new MatchCase("_", resultExpr, isWildcard: true));
            }
            // 2. 范围匹配: case [start~end] -> expression
            //    或列表结构模式: case [first, ..rest] -> expression
            else if (CurrentToken.Type == LangTokenType.LeftBracket)
            {
                if (LooksLikeListPattern())
                {
                    var bindings = new List<(string Name, SourcePosition Position)>();
                    var listPattern = ParseListPattern(bindings);
                    EnsureUniqueStructuralBindings(bindings);
                    var guard = ParseOptionalStructuralGuard();
                    ExpectMatchArrow(isSwitchSyntax);
                    var resultExpr = ParseMatchResultExpression();
                    cases.Add(new MatchCase(listPattern, resultExpr, guard));
                }
                else
                {
                    var rangePattern = ParseRangePattern();
                    ExpectMatchArrow(isSwitchSyntax);
                    var resultExpr = ParseMatchResultExpression();
                    cases.Add(new MatchCase(rangePattern, resultExpr));
                }
            }
            // 2b. 对象结构模式: case {name: n, age: a} [if guard] -> expression
            else if (CurrentToken.Type == LangTokenType.LeftBrace)
            {
                if (!LooksLikeObjectPattern())
                {
                    // 键为字面量/表达式的字典字面量值匹配，回退为普通表达式。
                    var pattern = expressionParserFactory().ParseExpression();
                    ExpectMatchArrow(isSwitchSyntax);
                    var resultExpr = ParseMatchResultExpression();
                    cases.Add(new MatchCase(pattern, resultExpr));
                }
                else
                {
                    // 已确认对象模式形态：内部错误（如嵌套列表剩余捕获不在末尾）直接上报，
                    // 不能回退成表达式再报一个无关的诊断。
                    var bindings = new List<(string Name, SourcePosition Position)>();
                    var objectPattern = ParseObjectPattern(bindings);
                    EnsureUniqueStructuralBindings(bindings);
                    var guard = ParseOptionalStructuralGuard();
                    ExpectMatchArrow(isSwitchSyntax);
                    var resultExpr = ParseMatchResultExpression();
                    cases.Add(new MatchCase(objectPattern, resultExpr, guard));
                }
            }
            // 3. 元组解构: case (x, 0) -> expression
            else if (CurrentToken.Type == LangTokenType.LeftParen)
            {
                var tuplePattern = ParseTuplePattern();
                ExpectMatchArrow(isSwitchSyntax);
                var resultExpr = ParseMatchResultExpression();
                cases.Add(new MatchCase(tuplePattern, resultExpr));
            }
            // 3b. 联合标签构造模式: case LoadState.Success(text) -> expression
            else if (LooksLikeUnionPattern())
            {
                var bindings = new List<(string Name, SourcePosition Position)>();
                var unionPattern = ParseUnionPattern(bindings);
                EnsureUniqueStructuralBindings(bindings);
                var guard = ParseOptionalStructuralGuard();
                ExpectMatchArrow(isSwitchSyntax);
                var resultExpr = ParseMatchResultExpression();
                cases.Add(new MatchCase(unionPattern, resultExpr, guard));
            }
            // 4. 常量成员表达式（如枚举 Color.Red）与类型匹配
            else if (CurrentToken.Type == LangTokenType.Identifier && Peek().Type == LangTokenType.Dot)
            {
                var pattern = expressionParserFactory().ParseExpression();
                var guard = ParseOptionalStructuralGuard();
                ExpectMatchArrow(isSwitchSyntax);
                var resultExpr = ParseMatchResultExpression();
                var matchCase = new MatchCase(pattern, resultExpr, guard);
                // 无负载标签 case Type.Tag 在值比较前先按联合声明/标签匹配（泛型实参由接收者推断）；
                // 非联合目标（如枚举 Color.Red）回退既有值匹配。
                if (TryExtractNullaryUnionPattern(pattern, out var nullaryPattern))
                {
                    matchCase.UnionPattern = nullaryPattern;
                }
                cases.Add(matchCase);
            }
            else if (CurrentToken.Type == LangTokenType.Identifier)
            {
                var varName = CurrentToken.Value;
                Expect(LangTokenType.Identifier);

                // 检查是否有类型注解
                if (CurrentToken.Type == LangTokenType.Colon)
                {
                    Expect(LangTokenType.Colon);

                    if (CurrentToken.Type != LangTokenType.Identifier)
                    {
                        throw CreateSyntaxError($"期望类型名称，但得到 {CurrentToken.Type}");
                    }

                    var typeAnnotation = CurrentToken.Value;
                    Expect(LangTokenType.Identifier);

                    // 检查是否有守卫条件
                    LangExpression? guardCondition = null;
                    if (CurrentToken.Type == LangTokenType.If)
                    {
                        Expect(LangTokenType.If);
                        var savedGuardDepth = Context.EnterMatchGuard();
                        try
                        {
                            guardCondition = expressionParserFactory().ParseExpression();
                        }
                        finally
                        {
                            Context.ExitMatchGuard(savedGuardDepth);
                        }
                    }

                    ExpectMatchArrow(isSwitchSyntax);
                    var resultExpr = ParseMatchResultExpression();
                    cases.Add(new MatchCase(varName, typeAnnotation, resultExpr, guardCondition));
                }
                // 5. 变量绑定: case identifier -> expression
                else if (CurrentToken.Type == LangTokenType.Arrow)
                {
                    Expect(LangTokenType.Arrow);
                    var resultExpr = ParseMatchResultExpression();
                    cases.Add(new MatchCase(varName, resultExpr));
                }
                else if (CurrentToken.Type == LangTokenType.LeftBrace)
                {
                    var keyword = isSwitchSyntax ? "switch" : "match";
                    throw CreateSyntaxError(
                        $"语法错误：{keyword} 表达式分支必须使用 '->'，不能混写块分支 '{{ ... }}'");
                }
                else
                {
                    // 不是箭头也不是冒号，回退并按值匹配处理
                    // 但这种情况不应该发生，因为我们已经消费了标识符
                    // 实际上这是一个语法错误
                    throw CreateSyntaxError($"语法错误：case 后的标识符 '{varName}' 后应跟 ':' (类型注解) 或 '->' (变量绑定/箭头)");
                }
            }
            // 6. 值匹配: case expression -> expression
            else
            {
                var pattern = expressionParserFactory().ParseExpression();
                var guard = ParseOptionalStructuralGuard();
                ExpectMatchArrow(isSwitchSyntax);
                var resultExpr = ParseMatchResultExpression();
                cases.Add(new MatchCase(pattern, resultExpr, guard));
            }
        }

        // 期望右花括号
        Expect(LangTokenType.RightBrace);

        // 检查是否至少有一个 case
        if (cases.Count == 0)
        {
            var keyword = isSwitchSyntax ? "switch" : "Match";
            throw CreateSyntaxError($"{keyword} 表达式至少需要一个 case 或 default 分支");
        }

        return new MatchExpression(matchValue, cases, position, isSwitchSyntax);
    }

    /// <summary>
    /// 解析元组模式: (x, 0) 或 (0, y) 或 (x, y)
    /// </summary>

    private TuplePattern ParseTuplePattern()
    {
        Expect(LangTokenType.LeftParen);

        var elements = new List<TuplePatternElement>();

        while (CurrentToken.Type != LangTokenType.RightParen)
        {
            // 通配符 _
            if (CurrentToken is { Type: LangTokenType.Identifier, Value: "_" })
            {
                Expect(LangTokenType.Identifier);
                elements.Add(new TuplePatternElement("_", isWildcard: true));
            }
            // 变量绑定: identifier (后面不是运算符)
            else if (CurrentToken.Type == LangTokenType.Identifier &&
                     (Peek().Type == LangTokenType.Comma || Peek().Type == LangTokenType.RightParen))
            {
                var varName = CurrentToken.Value;
                Expect(LangTokenType.Identifier);
                elements.Add(new TuplePatternElement(varName));
            }
            // 值匹配: expression
            else
            {
                var valueExpr = expressionParserFactory().ParseExpression();
                elements.Add(new TuplePatternElement(valueExpr));
            }

            // 检查是否有逗号
            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
            }
            else if (CurrentToken.Type != LangTokenType.RightParen)
            {
                throw CreateSyntaxError($"期望 ',' 或 ')'，但得到 {CurrentToken.Type}");
            }
        }

        Expect(LangTokenType.RightParen);

        if (elements.Count < 2)
        {
            throw CreateSyntaxError("元组模式至少需要 2 个元素");
        }

        return new TuplePattern(elements);
    }

    /// <summary>
    /// 解析范围模式: [start~end] 或 [start~<end] 等
    /// </summary>

    private RangePattern ParseRangePattern()
    {
        Expect(LangTokenType.LeftBracket);

        var startExpr = expressionParserFactory().ParseExpression();

        // 检查范围操作符
        bool includeStart;
        bool includeEnd;

        var rangeTokenType = CurrentToken.Type;
        switch (rangeTokenType)
        {
            case LangTokenType.Wavy: // [start~end] - 包含两边
                includeStart = true;
                includeEnd = true;
                break;
            case LangTokenType.WavyLessThan: // [start~<end] - 包含start，排除end
                includeStart = true;
                includeEnd = false;
                break;
            case LangTokenType.GreaterThanWavy: // [start>~end] - 排除start，包含end
                includeStart = false;
                includeEnd = true;
                break;
            case LangTokenType.GreaterThanWavyLessThan: // [start>~<end] - 排除两边
                includeStart = false;
                includeEnd = false;
                break;
            default:
                throw CreateSyntaxError($"期望范围操作符 (~, ~<, >~, >~<)，但得到 {rangeTokenType}");
        }

        Expect(rangeTokenType);

        var endExpr = expressionParserFactory().ParseExpression();

        Expect(LangTokenType.RightBracket);

        return new RangePattern(startExpr, endExpr, includeStart, includeEnd);
    }

    /// <summary>
    /// 前瞻判断 '[' 开头的是列表结构模式还是范围模式。
    /// 列表模式形态：[]、[第一元素, ...]、[...rest]、[变量] 等；
    /// 范围模式形态：[start~end]（start 为表达式，随后是范围操作符）。
    /// </summary>
    private bool LooksLikeListPattern()
    {
        // CurrentToken 为 '['
        var index = CurrentIndex + 1;
        if (index >= Context.Tokens.Count)
            return false;

        var first = Context.Tokens[index].Type;
        if (first is LangTokenType.RightBracket or LangTokenType.DotDot or LangTokenType.Ellipsis
            or LangTokenType.LeftBrace or LangTokenType.LeftBracket)
            return true;

        if (first == LangTokenType.Identifier)
        {
            var next = index + 1 < Context.Tokens.Count ? Context.Tokens[index + 1].Type : LangTokenType.EndOfFile;
            if (next is LangTokenType.Comma or LangTokenType.RightBracket or LangTokenType.DotDot)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 前瞻判断 '{' 开头的是对象结构模式还是字典字面量值匹配。
    /// 模式形态：{}、{name}、{name: <标识符/_/嵌套对象/嵌套列表>, ...}；
    /// 键为字面量、计算表达式或目标不像结构元素时按值匹配处理。
    /// </summary>
    private bool LooksLikeObjectPattern()
    {
        // CurrentToken 为 '{'
        var index = CurrentIndex + 1;
        if (index >= Context.Tokens.Count)
            return false;

        var first = Context.Tokens[index].Type;
        if (first == LangTokenType.RightBrace)
            return true;
        if (first != LangTokenType.Identifier)
            return false;

        var next = index + 1 < Context.Tokens.Count
            ? Context.Tokens[index + 1].Type
            : LangTokenType.EndOfFile;

        // 简写绑定 {name} 或后续还有字段
        if (next is LangTokenType.RightBrace or LangTokenType.Comma)
            return true;
        if (next != LangTokenType.Colon)
            return false;

        var target = index + 2 < Context.Tokens.Count
            ? Context.Tokens[index + 2].Type
            : LangTokenType.EndOfFile;
        return target is LangTokenType.Identifier or LangTokenType.LeftBrace or LangTokenType.LeftBracket;
    }

    /// <summary>
    /// 解析列表结构模式：[first, second, ..rest] 或 [] 等。
    /// </summary>
    private StructuralListPattern ParseListPattern(List<(string Name, SourcePosition Position)> bindings)
    {
        var openToken = CurrentToken;
        var position = new SourcePosition(openToken.Line, openToken.Column, tokenValue: openToken.Value);
        Expect(LangTokenType.LeftBracket);

        var elements = new List<StructuralPattern>();
        StructuralRestPattern? rest = null;

        while (CurrentToken.Type != LangTokenType.RightBracket)
        {
            if (CurrentToken.Type == LangTokenType.DotDot)
            {
                if (rest is not null)
                    throw CreateSyntaxError("列表模式最多只能有一个剩余捕获 '..rest'");
                rest = ParseStructuralRest(bindings);
                if (CurrentToken.Type != LangTokenType.RightBracket)
                    throw CreateSyntaxError("列表模式的剩余捕获 '..rest' 必须位于末尾");
                break;
            }

            elements.Add(ParseStructuralPatternElement(bindings));

            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
                if (CurrentToken.Type == LangTokenType.RightBracket)
                    break;
            }
            else if (CurrentToken.Type != LangTokenType.RightBracket)
            {
                throw CreateSyntaxError($"列表模式元素之间期望 ',' 或 ']'，但得到 {CurrentToken.Type}");
            }
        }

        Expect(LangTokenType.RightBracket);
        return new StructuralListPattern(elements, rest, position);
    }

    /// <summary>
    /// 解析对象结构模式：{name: n, age: a}，字段目标支持变量、'_' 与嵌套结构模式。
    /// </summary>
    private StructuralObjectPattern ParseObjectPattern(List<(string Name, SourcePosition Position)> bindings)
    {
        var openToken = CurrentToken;
        var position = new SourcePosition(openToken.Line, openToken.Column, tokenValue: openToken.Value);
        Expect(LangTokenType.LeftBrace);

        var fields = new List<StructuralObjectField>();

        while (CurrentToken.Type != LangTokenType.RightBrace)
        {
            if (CurrentToken.Type != LangTokenType.Identifier)
                throw CreateSyntaxError($"对象模式字段名必须是标识符，但得到 {CurrentToken.Type}");

            var memberToken = CurrentToken;
            var memberPosition = new SourcePosition(memberToken.Line, memberToken.Column, tokenValue: memberToken.Value);
            var memberName = memberToken.Value;
            if (memberName == "_")
                throw CreateSyntaxError("'_' 不能作为对象模式的字段名");
            Expect(LangTokenType.Identifier);

            StructuralPattern target;
            if (CurrentToken.Type == LangTokenType.Colon)
            {
                Expect(LangTokenType.Colon);
                target = ParseStructuralPatternElement(bindings);
            }
            else
            {
                // 简写 {name} 等价于 {name: name}
                bindings.Add((memberName, memberPosition));
                target = new StructuralBindingPattern(memberName, memberPosition);
            }

            fields.Add(new StructuralObjectField(memberName, target, memberPosition));

            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
                if (CurrentToken.Type == LangTokenType.RightBrace)
                    break;
            }
            else if (CurrentToken.Type != LangTokenType.RightBrace)
            {
                throw CreateSyntaxError($"对象模式字段之间期望 ',' 或 '}}'，但得到 {CurrentToken.Type}");
            }
        }

        Expect(LangTokenType.RightBrace);
        return new StructuralObjectPattern(fields, position);
    }

    private static bool TryExtractNullaryUnionPattern(LangExpression pattern, out StructuralUnionPattern unionPattern)
    {
        unionPattern = null!;
        var segments = new List<(string Name, List<string>? TypeArguments)>();
        if (!TryFlattenQualifiedMember(path: pattern, segments) || segments.Count < 2)
            return false;
        var tag = segments[^1];
        if (tag.TypeArguments is { Count: > 0 })
            return false;
        var typeName = string.Join('.', segments.Take(segments.Count - 1).Select(s => s.Name));
        var typeArguments = segments.Take(segments.Count - 1)
            .SelectMany(s => s.TypeArguments ?? []).ToArray();
        unionPattern = new StructuralUnionPattern(typeName, tag.Name, [], typeArguments, pattern.Position);
        return true;
    }

    private static bool TryFlattenQualifiedMember(LangExpression path,
        List<(string Name, List<string>? TypeArguments)> segments)
    {
        switch (path)
        {
            case LangId id:
                segments.Add((id.IdName, null));
                return true;
            case GenericInstanceExpression { IsFunctionCall: false } generic when
                generic.BaseExpression is LangId genericId:
                segments.Add((genericId.IdName, generic.TypeArguments));
                return true;
            case Operation { Opera: LangTokenType.Dot } dot:
                if (!TryFlattenQualifiedMember(dot.Left!, segments))
                    return false;
                if (dot.Right is LangId member)
                {
                    segments.Add((member.IdName, null));
                    return true;
                }
                if (dot.Right is GenericInstanceExpression { IsFunctionCall: false, BaseExpression: LangId genericMember } genericMemberExpr)
                {
                    segments.Add((genericMember.IdName, genericMemberExpr.TypeArguments));
                    return true;
                }
                return false;
            default:
                return false;
        }
    }

    private bool SkipQualifiedTypeSegment(ref int index)
    {
        if (index >= Context.Tokens.Count || Context.Tokens[index].Type != LangTokenType.Identifier)
            return false;
        index++;
        if (index < Context.Tokens.Count && Context.Tokens[index].Type == LangTokenType.LessThan)
        {
            var depth = 0;
            while (index < Context.Tokens.Count)
            {
                var type = Context.Tokens[index].Type;
                if (type == LangTokenType.LessThan) depth++;
                else if (type == LangTokenType.GreaterThan)
                {
                    depth--;
                    if (depth == 0) { index++; break; }
                }
                else if (type is LangTokenType.EndOfFile or LangTokenType.LeftBrace or LangTokenType.Arrow) return false;
                index++;
            }
            if (depth != 0)
                return false;
        }
        return true;
    }

    private bool LooksLikeUnionPattern()
    {
        // CurrentToken 为限定类型名首段；支持 A.B.Type<T>.Tag(...) 形态。
        var index = CurrentIndex;
        if (!SkipQualifiedTypeSegment(ref index))
            return false;
        while (index + 1 < Context.Tokens.Count &&
               Context.Tokens[index].Type == LangTokenType.Dot &&
               Context.Tokens[index + 1].Type == LangTokenType.Identifier)
        {
            if (index + 2 < Context.Tokens.Count &&
                Context.Tokens[index + 2].Type == LangTokenType.LeftParen)
            {
                return true;
            }

            var segmentStart = index + 1;
            if (!SkipQualifiedTypeSegment(ref segmentStart))
                return false;
            index = segmentStart;
        }

        return false;
    }

    private StructuralUnionPattern ParseUnionPattern(List<(string Name, SourcePosition Position)> bindings)
    {
        var typeToken = CurrentToken;
        var position = new SourcePosition(typeToken.Line, typeToken.Column, tokenValue: typeToken.Value);
        var segments = new List<string>();
        var typeArguments = new List<string>();
        segments.Add(CurrentToken.Value);
        Expect(LangTokenType.Identifier);
        if (CurrentToken.Type == LangTokenType.LessThan)
        {
            var raw = ParseGenericTypeArguments();
            typeArguments.AddRange(SplitTypeArguments(raw));
        }

        string tagName;
        while (true)
        {
            Expect(LangTokenType.Dot);
            if (CurrentToken.Type != LangTokenType.Identifier)
                throw CreateSyntaxError($"union 模式期望标签名，但得到 {CurrentToken.Type}");
            if (Peek().Type == LangTokenType.LeftParen)
            {
                tagName = CurrentToken.Value;
                Expect(LangTokenType.Identifier);
                break;
            }

            segments.Add(CurrentToken.Value);
            Expect(LangTokenType.Identifier);
            if (CurrentToken.Type == LangTokenType.LessThan)
            {
                var raw = ParseGenericTypeArguments();
                typeArguments.AddRange(SplitTypeArguments(raw));
            }
        }

        var typeName = string.Join('.', segments);
        Expect(LangTokenType.LeftParen);

        var payloadPatterns = new List<StructuralPattern>();
        while (CurrentToken.Type != LangTokenType.RightParen)
        {
            if (CurrentToken.Type == LangTokenType.EndOfFile)
                throw CreateSyntaxError("union 模式负载缺少右括号 ')'");
            payloadPatterns.Add(ParseStructuralPatternElement(bindings));
            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
                if (CurrentToken.Type == LangTokenType.RightParen)
                    throw CreateSyntaxError("union 模式负载不允许尾随逗号");
            }
            else if (CurrentToken.Type != LangTokenType.RightParen)
            {
                throw CreateSyntaxError($"union 模式负载之间期望 ',' 或 ')'，但得到 {CurrentToken.Type}");
            }
        }
        Expect(LangTokenType.RightParen);
        return new StructuralUnionPattern(typeName, tagName, payloadPatterns, typeArguments, position);
    }

    /// <summary>
    /// 解析结构模式的一个元素：变量、'_'、嵌套对象模式或嵌套列表模式。
    /// </summary>
    private StructuralPattern ParseStructuralPatternElement(List<(string Name, SourcePosition Position)> bindings)
    {
        var token = CurrentToken;
        var position = new SourcePosition(token.Line, token.Column, tokenValue: token.Value);

        if (token.Type == LangTokenType.Identifier)
        {
            Expect(LangTokenType.Identifier);
            if (token.Value == "_")
                return new StructuralWildcardPattern(position);
            bindings.Add((token.Value, position));
            return new StructuralBindingPattern(token.Value, position);
        }

        if (token.Type == LangTokenType.LeftBrace)
            return ParseObjectPattern(bindings);

        if (token.Type == LangTokenType.LeftBracket)
            return ParseListPattern(bindings);

        if (token.Type is LangTokenType.Number or LangTokenType.String
            or LangTokenType.Char or LangTokenType.True or LangTokenType.False
            or LangTokenType.Null)
        {
            object? literalValue = token.Type switch
            {
                LangTokenType.Number => token.Value.Contains('.') || token.Value.Contains('e') || token.Value.Contains('E')
                    ? double.Parse(token.Value, System.Globalization.CultureInfo.InvariantCulture)
                    : long.Parse(token.Value, System.Globalization.CultureInfo.InvariantCulture),
                LangTokenType.String or LangTokenType.Char => token.Value,
                LangTokenType.True => true,
                LangTokenType.False => false,
                _ => null
            };
            CurrentIndex++;
            return new StructuralLiteralPattern(literalValue, position);
        }

        throw CreateSyntaxError($"结构模式元素仅支持变量、'_'、字面量或嵌套对象/列表模式，但得到 {token.Type}");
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
