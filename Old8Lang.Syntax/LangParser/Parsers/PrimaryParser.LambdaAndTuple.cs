using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// Primary 表达式解析器 - Lambda和元组解析
/// </summary>
public partial class PrimaryParser
{
    /// <summary>
    /// 解析 Lambda 体：函数体是 break / continue 的边界，跨边界引用在解析期即被拒绝
    /// </summary>
    private BlockStatement ParseLambdaBody()
    {
        var savedFunctionScope = Context.EnterFunctionBody();
        try
        {
            return ParseFunctionScopeBody(() => statementParserFactory().ParseBlock());
        }
        finally
        {
            Context.ExitFunctionBody(savedFunctionScope);
        }
    }

    /// <summary>
    /// 解析表达式体 lambda：把表达式包装成 return 语句块。
    /// 表达式体不经 <c>ParseFunctionScopeBody</c>，需在此建立独立的 throw 表达式
    /// 跟踪边界并把标记写入合成块，供 <c>ErrorSyntaxScanner</c> 在函数体编译入口判断捕获信息开关。
    /// </summary>
    private BlockStatement ParseExpressionLambdaBody(SourcePosition position)
    {
        var throwTracking = Context.EnterThrowExpressionScope(functionScope: true);
        try
        {
            var expr = expressionParserFactory().ParseExpression();
            var returnStmt = new ReturnStatement(ScalarLiteralExpression.RewriteBareVoidBody(expr, position), position);
            return new BlockStatement([returnStmt])
            {
                HasThrowExpression = throwTracking.HasThrowExpression,
                HasExplicitCauseThrowExpression = throwTracking.HasExplicitCauseThrowExpression
            };
        }
        finally
        {
            Context.ExitThrowExpressionScope();
        }
    }

    public LangExpression ParseLambdaOrTuple()
    {
        var leftParenToken = CurrentToken;
        var position = new SourcePosition(leftParenToken.Line, leftParenToken.Column, tokenValue: leftParenToken.Value);
        Expect(LangTokenType.LeftParen);

        // 保存当前位置，用于回滚
        var savedIndex = CurrentIndex;

        // 检查是否是异步Lambda表达式
        var isAsync = false;
        if (CurrentToken.Type == LangTokenType.Async && Peek().Type == LangTokenType.RightParen &&
            Peek(2).Type == LangTokenType.Arrow)
        {
            // 异步无参数Lambda：async () -> block 或 async () -> expression
            isAsync = true;
            Expect(LangTokenType.Async);
        }

        // 检查是否是Lambda表达式：() -> block 或 (params) -> block
        if (CurrentToken.Type == LangTokenType.RightParen)
        {
            Expect(LangTokenType.RightParen);

            // 检查是否有返回类型注解：():returnType -> ...
            LangId? returnTypeAnnotation = null;
            if (CurrentToken.Type == LangTokenType.Colon && Peek().Type == LangTokenType.Identifier)
            {
                Expect(LangTokenType.Colon);
                var returnTypeName = CurrentToken.Value;
                Expect(LangTokenType.Identifier);
                returnTypeAnnotation = new LangId("", returnTypeName,  position: position);
            }

            // 检查箭头符号
            if (CurrentToken.Type == LangTokenType.Arrow)
            {
                Expect(LangTokenType.Arrow);

                // 兼容箭头后直接写返回类型的形式：() -> void { ... }
                returnTypeAnnotation ??= TryParseArrowReturnTypeAnnotation(position);

                BlockStatement block;

                // 检查是块语句还是表达式
                if (CurrentToken.Type == LangTokenType.LeftBrace)
                {
                    // 块语句：():returnType -> { ... }（Lambda 体是 break / continue 的边界）
                    block = ParseLambdaBody();
                }
                else
                {
                    // 表达式：():returnType -> expression
                    block = ParseExpressionLambdaBody(position);
                }

                // 创建Lambda表达式，根据isAsync标志决定创建AsyncFuncLangValue还是FuncLangValue
                if (isAsync)
                {
                    return new LambdaExpression(returnTypeAnnotation, [], block, isAsync: true, position);
                }
                else
                {
                    return new LambdaExpression(returnTypeAnnotation, [], block, isAsync: false, position);
                }
            }
        }

        // 检查是否是有参数的Lambda表达式
        // 只有当括号内的内容是标识符列表时，才可能是Lambda表达式
        // 如果是其他表达式（如数字、字符串、表达式调用等），则是元组
        var isLambda = true;
        var ids = new List<LangId>();

        // 检查是否是异步Lambda表达式（有参数）
        if (CurrentToken.Type == LangTokenType.Async && Peek().Type == LangTokenType.Identifier)
        {
            // 异步有参数Lambda：async (params) -> block 或 async (params) -> expression
            isAsync = true;
            Expect(LangTokenType.Async);
        }

        // 检查第一个元素是否是标识符
        if (CurrentToken.Type == LangTokenType.Identifier)
        {
            // 预读检查：如果是 identifier: number/string/... 则不是Lambda，而是命名元组
            if (Peek().Type == LangTokenType.Colon)
            {
                var tokenAfterColon = Peek(2);
                // 如果冒号后不是类型名称（identifier），则是命名元组
                if (tokenAfterColon.Type != LangTokenType.Identifier)
                {
                    isLambda = false;
                }
                else
                {
                    // 冒号后是标识符，但需要检查是否为支持的类型名称
                    var potentialType = tokenAfterColon.Value;
                    // object / function 同样是合法类型注解；漏掉它们会把 (f:object) -> ... 
                    // 误判成命名元组，随后在箭头处报「无法识别的主表达式类型 'Arrow'」。
                    var supportedTypes = new[]
                    {
                        "int", "double", "string", "bool", "char", "void", "list", "dict",
                        "any", "tuple", "array", "object", "function"
                    };
                    var isGenericTypeParameter = potentialType.Length == 1 && char.IsUpper(potentialType[0]);

                    if (!supportedTypes.Contains(potentialType, StringComparer.OrdinalIgnoreCase) &&
                        !isGenericTypeParameter && !IsLambdaArrowAhead())
                    {
                        // 不是支持的类型且括号后没有 ->，说明是命名元组
                        isLambda = false;
                    }
                }
            }

            // 如果还认为是Lambda，继续解析Lambda参数
            if (isLambda)
            {
                // 解析第一个参数，允许类型注解
                ids.Add(ParseLambdaParameter());

                // 解析更多参数，允许类型注解
                while (CurrentToken.Type == LangTokenType.Comma)
                {
                    Expect(LangTokenType.Comma);
                    if (CurrentToken.Type != LangTokenType.Identifier)
                    {
                        // 不是标识符，不是Lambda表达式
                        isLambda = false;
                        break;
                    }

                    ids.Add(ParseLambdaParameter());
                }
            }

            // 检查是否有箭头符号或返回类型注解
            if (isLambda && CurrentToken.Type == LangTokenType.RightParen)
            {
                Expect(LangTokenType.RightParen);

                // 检查是否有返回类型注解：(params):returnType -> ...
                LangId? returnTypeAnnotation = null;
                if (CurrentToken.Type == LangTokenType.Colon)
                {
                    Expect(LangTokenType.Colon);

                    // 解析简单返回类型注解
                    if (CurrentToken.Type == LangTokenType.Identifier)
                    {
                        var returnTypeName = CurrentToken.Value;
                        Expect(LangTokenType.Identifier);

                        // 验证是否为支持的类型
                        var supportedTypes = new[]
                        {
                            "int", "double", "string", "bool", "char", "void", "list", "dict",
                            "any", "tuple", "array", "object", "function"
                        };
                        if (!supportedTypes.Contains(returnTypeName, StringComparer.OrdinalIgnoreCase))
                        {
                            throw CreateSyntaxError(
                                $"不支持的返回类型注解: {returnTypeName}。支持的类型: int, double, string, bool, char, void, list, dict, any, tuple, array, object, function");
                        }

                        returnTypeAnnotation = new LangId("", returnTypeName,  position: position);
                    }
                    else
                    {
                        throw CreateSyntaxError($"期望返回类型名称，但得到 {CurrentToken.Type}");
                    }
                }

                // 检查箭头符号
                if (CurrentToken.Type == LangTokenType.Arrow)
                {
                    Expect(LangTokenType.Arrow);

                    // 兼容箭头后直接写返回类型的形式：(params) -> void { ... }
                    returnTypeAnnotation ??= TryParseArrowReturnTypeAnnotation(position);

                    BlockStatement block;

                    // 检查是块语句还是表达式；Lambda 形参在当前 Lambda 体内可见
                    Context.EnterDeclaredScope();
                    foreach (var id in ids)
                        Context.RecordDeclaredName(id.IdName);
                    try
                    {
                        if (CurrentToken.Type == LangTokenType.LeftBrace)
                        {
                            // 块语句：(params):returnType -> { ... }（Lambda 体是 break / continue 的边界）
                            block = ParseLambdaBody();
                        }
                        else
                        {
                            // 表达式：(params):returnType -> expression
                            block = ParseExpressionLambdaBody(position);
                        }
                    }
                    finally
                    {
                        Context.ExitDeclaredScope();
                    }

                    // 创建Lambda表达式，根据isAsync标志决定创建AsyncFuncLangValue还是FuncLangValue
                    if (isAsync)
                    {
                        return new LambdaExpression(returnTypeAnnotation, ids, block, isAsync: true, position);
                    }
                    else
                    {
                        return new LambdaExpression(returnTypeAnnotation, ids, block, isAsync: false, position);
                    }
                }
            }

            // 严格检查：如果看起来像 Lambda 参数列表但缺少 ->
            if (isLambda && CurrentToken.Type == LangTokenType.RightParen)
            {
                var rightParenLine = CurrentToken.Line;
                var nextToken = Peek();

                // 检查右括号后是否还有内容，且在同一行，且不是分号
                if (nextToken.Type != LangTokenType.Semicolon &&
                    nextToken.Type != LangTokenType.EndOfFile &&
                    nextToken.Type != LangTokenType.RightParen &&
                    nextToken.Type != LangTokenType.Comma &&
                    nextToken.Type != LangTokenType.Assignment &&
                    nextToken.Line == rightParenLine)
                {
                    // 构建参数列表字符串用于错误消息
                    var paramList = string.Join(", ", ids.Select(id => id.IdName));

                    throw CreateSyntaxError(
                        $"语法错误：Lambda 表达式缺少箭头 '->'。\n" +
                        $"检测到参数列表 '({paramList})'，但缺少 '->' 符号。\n" +
                        $"建议：使用 '({paramList}) -> expression' 或 '({paramList}) -> {{ ... }}' 格式定义 Lambda 表达式。\n" +
                        $"如果这不是 Lambda 表达式，请在参数列表后添加分号 ';' 或换行符。");
                }
            }
        }
        else
        {
            // 第一个元素不是标识符，不是Lambda表达式
            // isLambda = false;
        }

        // 元组：(expr1, expr2, ...) 或命名元组：(x: expr1, y: expr2, ...)
        // 回滚到左括号后，重新解析为表达式列表
        CurrentIndex = savedIndex;

        var elements = new List<LangExpression>();
        var fieldNames = new List<string?>(); // 字段名列表，null表示未命名
        var fieldNamePositions = new List<SourcePosition>();
        bool hasAnyFieldName = false; // 标记是否有任何命名字段

        // 空括号情况：()
        if (CurrentToken.Type == LangTokenType.RightParen)
        {
            // 空括号没有箭头，语义不明确，抛出错误
            // 注意：() -> expr 的Lambda形式在前面已经处理过了（第1890行）
            throw CreateSyntaxError(
                "语法错误：空括号 '()' 不能作为表达式。建议：如果要定义无参Lambda，请使用 '() -> expression' 或 '() -> { ... }' 格式。");
        }

        // 解析第一个元素（可能是命名字段）
        var firstElement = ParseTupleElementWithOptionalName(out string? firstName, out var firstNamePosition);
        elements.Add(firstElement);
        fieldNames.Add(firstName);
        fieldNamePositions.Add(firstNamePosition);
        if (firstName is not null) hasAnyFieldName = true;

        // 惰性推导式：(projection for id in source [if cond] ...)
        if (firstName is null && CurrentToken.Type == LangTokenType.For)
        {
            return ParseLazyComprehension(firstElement, position);
        }

        // 检查是否有逗号
        bool hasComma = CurrentToken.Type == LangTokenType.Comma;

        // 解析更多元素
        while (CurrentToken.Type == LangTokenType.Comma)
        {
            Expect(LangTokenType.Comma);

            // 检查是否还有元素，或者是单元素元组的结束
            if (CurrentToken.Type == LangTokenType.RightParen)
            {
                // 单元素元组，没有更多元素
                break;
            }

            var element = ParseTupleElementWithOptionalName(out string? fieldName, out var fieldNamePosition);
            elements.Add(element);
            fieldNames.Add(fieldName);
            fieldNamePositions.Add(fieldNamePosition);
            if (fieldName is not null) hasAnyFieldName = true;
        }

        // 必须是右括号，否则抛出语法错误
        Expect(LangTokenType.RightParen);

        // 构建元组，支持任意数量元素
        if (elements.Count == 1)
        {
            // 检查是否是单元素元组还是括号表达式
            // 如果没有逗号，那么是括号表达式：(expr)
            // 如果有逗号，那么是单元素元组：(expr,)
            if (!hasComma)
            {
                // 单个表达式，返回表达式本身，不是元组
                return elements[0];
            }

            // 单元素元组：(expr,) 或 (x: expr,)
            // 注意：单元素元组不支持命名字段，因为命名字段需要多个元素才有意义
            // 使用列表构造函数创建单元素元组，避免引入 NullLangValue
            return new TupleLiteralExpression([elements[0]], position: position);
        }

        // 多元素元组：使用支持命名字段的构造函数
        if (hasAnyFieldName)
        {
            // 有命名字段，使用命名元组构造函数
            return new TupleLiteralExpression(elements, fieldNames, position, fieldNamePositions);
        }
        else
        {
            // 无命名字段，统一使用列表构造函数
            return new TupleLiteralExpression(elements, position: position);
        }
    }

    /// <summary>
    /// 解析括号惰性推导式：<c>(projection for id in source [if cond] (for ...)*)</c>。
    /// 进入本方法时 projection 已解析，当前 token 是第一个 for。
    /// </summary>
    private LazyComprehension ParseLazyComprehension(LangExpression projection, SourcePosition position)
    {
        var loops = new List<LazyComprehension>();

        while (CurrentToken.Type == LangTokenType.For)
        {
            Expect(LangTokenType.For);
            var variable = ParseIdentifier();
            Expect(LangTokenType.In);

            var iterable = expressionParserFactory().ParseExpression();

            var conditions = new List<LangExpression>();
            while (CurrentToken.Type == LangTokenType.If)
            {
                Expect(LangTokenType.If);
                conditions.Add(expressionParserFactory().ParseExpression());
            }

            LangExpression? condition = null;
            if (conditions.Count > 0)
            {
                condition = conditions[0];
                for (var i = 1; i < conditions.Count; i++)
                {
                    condition = new Operation(
                        condition,
                        LangTokenType.And,
                        conditions[i],
                        new SourcePosition(CurrentToken.Line, CurrentToken.Column));
                }
            }

            loops.Add(new LazyComprehension(projection, variable, iterable, condition, null, position));
        }

        Expect(LangTokenType.RightParen);

        if (loops.Count == 0)
        {
            throw CreateSyntaxError("惰性推导式必须包含至少一个 for 循环");
        }

        for (var i = loops.Count - 2; i >= 0; i--)
        {
            var currentLoop = loops[i];
            loops[i] = new LazyComprehension(
                currentLoop.Expression,
                currentLoop.Variable,
                currentLoop.Iterable,
                currentLoop.Condition,
                [loops[i + 1]],
                currentLoop.Position);
        }

        return loops[0];
    }

    /// <summary>
    /// 解析元组元素，支持可选的命名语法：name: expression 或 expression
    /// </summary>
    /// <param name="fieldNamePosition">参数。</param>
    /// <param name="fieldName">输出参数，字段名（如果有）</param>
    /// <returns>元组元素表达式</returns>

    private LangExpression ParseTupleElementWithOptionalName(out string? fieldName, out SourcePosition fieldNamePosition)
    {
        fieldName = null;
        fieldNamePosition = default;

        // 尝试预读：检查模式是否为 identifier: expression
        int savedIndex = CurrentIndex;

        // 检查当前token是否是标识符
        if (CurrentToken.Type == LangTokenType.Identifier)
        {
            string potentialFieldName = CurrentToken.Value;
            var potentialFieldPosition = new SourcePosition(CurrentToken.Line, CurrentToken.Column);
            CurrentIndex++; // 移动到下一个token

            // 检查是否紧跟冒号
            if (CurrentToken.Type == LangTokenType.Colon)
            {
                // 确认是命名元组语法：name: expression
                Expect(LangTokenType.Colon);
                fieldName = potentialFieldName;
                fieldNamePosition = potentialFieldPosition;

                // 解析冒号后的表达式
                return expressionParserFactory().ParseExpression();
            }
            else
            {
                // 不是命名元组语法，回滚并正常解析表达式
                CurrentIndex = savedIndex;
            }
        }

        // 普通元组元素，没有命名
        return expressionParserFactory().ParseExpression();
    }

    /// <summary>
    /// 解析字符串树，支持模板字符串
    /// 支持格式：
    /// - $"string" 简单模板字符串
    /// - $"string {placeholder}" 带占位符的模板
    /// - $"string ${expression} string" 混合模板
    /// </summary>
    /// <returns>字符串树</returns>

    /// <summary>
    /// 在箭头之后识别直接书写的返回类型注解：<c>() -> void { ... }</c>。
    /// 只有「受支持的类型名 + 紧随其后的块语句」才视为返回类型，避免把
    /// <c>() -> int</c> 这类已作为表达式体的 lambda 改变语义。
    /// </summary>
    private LangId? TryParseArrowReturnTypeAnnotation(SourcePosition position)
    {
        if (CurrentToken.Type != LangTokenType.Identifier)
        {
            return null;
        }

        var returnTypeName = CurrentToken.Value;
        var supportedTypes = new[]
        {
            "int", "double", "string", "bool", "char", "void", "list", "dict",
            "any", "tuple", "array", "object", "function"
        };
        var isGenericTypeParameter = returnTypeName.Length == 1 && char.IsUpper(returnTypeName[0]);
        if (!supportedTypes.Contains(returnTypeName, StringComparer.OrdinalIgnoreCase) && !isGenericTypeParameter)
        {
            return null;
        }

        if (Peek().Type != LangTokenType.LeftBrace)
        {
            return null;
        }

        CurrentIndex++;
        return new LangId("", returnTypeName,  position: position);
    }

    private bool IsLambdaArrowAhead()
    {
        var depth = 0;
        for (var i = CurrentIndex; i < Tokens.Count; i++)
        {
            var type = Tokens[i].Type;
            if (type == LangTokenType.LeftParen)
            {
                depth++;
            }
            else if (type == LangTokenType.RightParen)
            {
                if (depth > 0)
                {
                    depth--;
                    continue;
                }

                var next = i + 1;
                if (next < Tokens.Count && Tokens[next].Type == LangTokenType.Arrow)
                    return true;
                if (next + 1 < Tokens.Count && Tokens[next].Type == LangTokenType.Colon &&
                    Tokens[next + 1].Type == LangTokenType.Identifier &&
                    next + 2 < Tokens.Count && Tokens[next + 2].Type == LangTokenType.Arrow)
                    return true;
                return false;
            }
        }

        return false;
    }

    private LangId ParseLambdaParameter()
    {
        var identifierToken = CurrentToken;
        var position = new SourcePosition(identifierToken.Line, identifierToken.Column,
            tokenValue: identifierToken.Value);
        var value = identifierToken.Value;

        // 检查当前token是否是标识符或关键字
        if (CurrentToken.Type is LangTokenType.Identifier or LangTokenType.Func or LangTokenType.Class
            or LangTokenType.If or LangTokenType.Else or LangTokenType.While or LangTokenType.For
            or LangTokenType.Return or LangTokenType.Import or LangTokenType.True or LangTokenType.False)
        {
            CurrentIndex++;
        }
        else
        {
            Expect(LangTokenType.Identifier);
        }

        // 处理类型注解：identifier:type (只支持简单类型)
        var typeAnnotation = "";
        if (CurrentToken.Type == LangTokenType.Colon)
        {
            Expect(LangTokenType.Colon);

            // 解析简单类型注解
            if (CurrentToken.Type == LangTokenType.Identifier)
            {
                typeAnnotation = CurrentToken.Value;
                Expect(LangTokenType.Identifier);

            }
            else
            {
                throw CreateSyntaxError($"期望类型名称，但得到 {CurrentToken.Type}");
            }
        }

        return new LangId(value, typeAnnotation,  position: position);
    }
}
