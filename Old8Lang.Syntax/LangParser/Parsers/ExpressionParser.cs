using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.LangParser.Core;
using Old8Lang.Syntax;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// 表达式解析器
/// 负责解析各种表达式，包括算术、逻辑、比较、三元表达式等
/// </summary>
public class ExpressionParser(ParserContext context, PrimaryParser primaryParser, FunctionParser functionParser)
    : ParserBase(context)
{
    #region Expression

    // expression = boolOpera
    //            | nullishCoalescing
    //            | ternaryExpression
    //            | binaryExpression
    //            | dotExpr
    //            | numberOpera1
    //            | numberOpera2
    //            | notBool
    //            | minusPrefix
    //            | primary ;
    public LangExpression ParseExpression()
    {
        return ParseTernaryOperand();
    }

    /// <summary>
    /// 解析三元及更高优先级的完整表达式。
    /// </summary>
    private LangExpression ParseTernaryOperand()
    {
        // 1. 解析逻辑表达式
        var expr = ParseBoolOpera();
        // 2. 解析空值合并表达式
        expr = ParseNullishCoalescing(expr);
        // 3. 解析三元表达式
        expr = ParseTernaryExpression(expr);
        return expr;
    }

    // 逻辑表达式
    public LangExpression ParseBoolOpera()
    {
        var left = ParseBinaryExpression();

        while (CurrentToken.Type == LangTokenType.And || CurrentToken.Type == LangTokenType.Or ||
               CurrentToken.Type == LangTokenType.Xor)
        {
            var operatorToken = CurrentToken;
            var position = CreateSourcePosition(operatorToken);
            Expect(operatorToken.Type);
            var right = ParseBinaryExpression();
            left = new Operation(left, operatorToken.Type, right, position);
        }

        return left;
    }

    /// <summary>
    /// 解析空值合并表达式
    /// nullishCoalescing = expression "??" expression ;
    /// </summary>
    public LangExpression ParseNullishCoalescing(LangExpression left)
    {
        while (CurrentToken.Type == LangTokenType.NullishCoalescing)
        {
            var operatorToken = CurrentToken;
            var position = CreateSourcePosition(operatorToken);
            Expect(LangTokenType.NullishCoalescing);
            // 优先级低于 &&/||：a ?? b && c 解析为 a ?? (b && c)
            // 右侧允许有值 throw：a ?? throw E()，throw 必须是 ?? 链的末项
            var right = CurrentToken.Type == LangTokenType.Throw
                ? ParseThrowExpression()
                : ParseBoolOpera();
            left = new Operation(left, operatorToken.Type, right, position);
        }

        return left;
    }

    /// <summary>
    /// 三元分支：除常规表达式外允许有值 throw（cond ? throw E() : v）。
    /// </summary>
    private LangExpression ParseTernaryBranch()
    {
        return CurrentToken.Type == LangTokenType.Throw
            ? ParseThrowExpression()
            : ParseTernaryOperand();
    }

    /// <summary>
    /// 解析受控表达式位置上的有值 throw：throw 载荷 [from 原因]。
    /// </summary>
    /// <remarks>
    /// 仅由 ?? 右侧、三元分支与 match/switch 结果位置在确认当前 token 为 throw 后调用。
    /// 载荷与原因按 <see cref="ParseBoolOpera"/> 级别解析：可包含普通运算、调用、括号等，
    /// 在分支冒号、右括号、逗号、下一个 case/default、右花括号处终止；
    /// 直接追加 '??' 或三元分支视为边界错误，需给载荷或原因加括号。
    /// </remarks>
    public LangExpression ParseThrowExpression()
    {
        var throwToken = CurrentToken;
        var position = new SourcePosition(throwToken.Line, throwToken.Column, tokenValue: throwToken.Value);
        Expect(LangTokenType.Throw);

        if (CurrentToken.Type == LangTokenType.From)
        {
            throw CreateSyntaxError(
                CreateSourcePosition(CurrentToken),
                CurrentToken.Value,
                "语法错误：throw 缺少要抛出的表达式，不能直接跟 from。");
        }

        if (!StatementParser.CanStartThrowOperand(CurrentToken))
        {
            throw CreateSyntaxError(
                position,
                throwToken.Value,
                "语法错误：throw 表达式缺少要抛出的值。");
        }

        var expression = ParseBoolOpera();
        RejectUnparenthesizedThrowTail(expression: true);

        LangExpression? causeExpression = null;
        var fromPosition = default(SourcePosition);

        if (CurrentToken.Type == LangTokenType.From)
        {
            var fromToken = CurrentToken;
            fromPosition = CreateSourcePosition(fromToken);
            Expect(LangTokenType.From);

            if (!StatementParser.CanStartThrowOperand(CurrentToken) || CurrentToken.Type == LangTokenType.From)
            {
                throw CreateSyntaxError(
                    fromPosition,
                    fromToken.Value,
                    "语法错误：throw 的 from 后缺少原因表达式。");
            }

            causeExpression = ParseBoolOpera();
            RejectUnparenthesizedThrowTail(expression: false);

            if (CurrentToken.Type == LangTokenType.From)
            {
                var duplicateToken = CurrentToken;
                throw CreateSyntaxError(
                    CreateSourcePosition(duplicateToken),
                    duplicateToken.Value,
                    "语法错误：throw 只能指定一次 from 原因。");
            }
        }

        Context.MarkThrowExpression(causeExpression is not null);
        return new ThrowExpression(expression, causeExpression, fromPosition, position);
    }

    private void RejectUnparenthesizedThrowTail(bool expression)
    {
        if (CurrentToken.Type is not (LangTokenType.NullishCoalescing or LangTokenType.Question
            or LangTokenType.QuestionLeftBracket))
            return;

        var position = CreateSourcePosition(CurrentToken);
        var part = expression ? "载荷" : "from 原因";
        var usage = expression ? "载荷" : " from 原因";
        var hint = expression ? "a ?? throw (x ?? y)" : "throw E() from (c ?? d)";
        throw CreateSyntaxError(
            position,
            CurrentToken.Value,
            $"语法错误：throw 表达式的 {part} 不能直接接 '??' 或三元分支；如需在{usage}中使用，请加括号，例如 {hint}。");
    }

    /// <summary>
    /// 解析三元表达式
    /// ternaryExpression = expression "?" expression ":" expression ;
    /// 注意：需要与类型注解区分开，类型注解的形式是 "identifier : type"
    /// </summary>
    /// <returns>三元表达式节点</returns>
    public LangExpression ParseTernaryExpression(LangExpression condition)
    {
        // 检查是否有 ?，这是三元表达式的标志
        if (CurrentToken.Type == LangTokenType.Question)
        {
            // 递归深度检查
            Context.EnterRecursion();
            try
            {
                var questionIndex = CurrentIndex;
                var questionToken = CurrentToken;
                Expect(LangTokenType.Question);

                // 解析问号后的表达式（true分支），记录外层三元层级以便区分真分支内的安全索引与外层冒号
                var trueExpr = ParseTernaryBranchWithPendingQuestion(questionIndex);

                // 检查是否有 :，这是三元表达式的分支分隔符
                if (CurrentToken.Type == LangTokenType.Colon)
                {
                    Expect(LangTokenType.Colon);

                    // 解析冒号后的表达式（false分支）
                    var falseExpr = ParseTernaryBranch();

                    // 创建三元表达式节点
                    // 语法：condition ? trueExpr : falseExpr
                    return new TernaryExpression(
                        condition,
                        trueExpr,
                        falseExpr,
                        new SourcePosition(questionToken.Line, questionToken.Column));
                }

                // 三元表达式缺少冒号，抛出错误
                throw CreateSyntaxError("语法错误：三元表达式不完整，缺少 ':' 和假值分支。建议：使用完整的三元表达式格式 'condition ? trueValue : falseValue'。");
            }
            finally
            {
                Context.ExitRecursion();
            }
        }

        // 旧写法 flag?[1]:[2] 的 '?[' 在同一表达式层构成完整三元时优先保留旧义。
        if (CurrentToken.Type == LangTokenType.QuestionLeftBracket &&
            ClassifyQuestionLeftBracket() == QuestionLeftBracketRole.FullTernary)
        {
            Context.EnterRecursion();
            try
            {
                var questionIndex = CurrentIndex;
                var questionToken = CurrentToken;
                var position = new SourcePosition(questionToken.Line, questionToken.Column, tokenValue: questionToken.Value);
                Expect(LangTokenType.QuestionLeftBracket);
                var trueExpr = ParseArrayOrRangeWithPendingQuestion(questionToken, position, questionIndex);

                if (CurrentToken.Type == LangTokenType.Colon)
                {
                    Expect(LangTokenType.Colon);
                    var falseExpr = ParseTernaryBranch();
                    return new TernaryExpression(condition, trueExpr, falseExpr,
                        new SourcePosition(questionToken.Line, questionToken.Column));
                }

                throw CreateSyntaxError("语法错误：三元表达式不完整，缺少 ':' 和假值分支。建议：使用完整的三元表达式格式 'condition ? trueValue : falseValue'。");
            }
            finally
            {
                Context.ExitRecursion();
            }
        }

        // 不是三元表达式，返回原始条件表达式
        return condition;
    }

    private readonly List<int> _pendingTernaryQuestionDepths = [];
    private readonly List<int> _collectionElementDepths = [];

    internal LangExpression ParseCollectionElementExpression()
    {
        _collectionElementDepths.Add(GetContainerDepthBefore(CurrentIndex));
        try
        {
            return ParseExpression();
        }
        finally
        {
            _collectionElementDepths.RemoveAt(_collectionElementDepths.Count - 1);
        }
    }

    private LangExpression ParseTernaryBranchWithPendingQuestion(int questionIndex)
    {
        _pendingTernaryQuestionDepths.Add(GetContainerDepthBefore(questionIndex));
        try
        {
            return ParseTernaryBranch();
        }
        finally
        {
            _pendingTernaryQuestionDepths.RemoveAt(_pendingTernaryQuestionDepths.Count - 1);
        }
    }

    private LangExpression ParseArrayOrRangeWithPendingQuestion(LangToken questionToken, SourcePosition position,
        int questionIndex)
    {
        _pendingTernaryQuestionDepths.Add(GetContainerDepthBefore(questionIndex));
        try
        {
            return primaryParser.ParseArrayOrRangeAfterLeftBracket(questionToken, position);
        }
        finally
        {
            _pendingTernaryQuestionDepths.RemoveAt(_pendingTernaryQuestionDepths.Count - 1);
        }
    }

    private int GetContainerDepthBefore(int tokenIndex) =>
        Context.GetContainerDepthBefore(tokenIndex);

    private enum QuestionLeftBracketRole
    {
        SafeIndex,
        FullTernary,
        SafeSlice
    }

    /// <summary>
    /// 区分 '?['：同一表达式层完整三元 flag?[1]:[2] 保留旧义；括号内顶层冒号视为不支持的切片。
    /// </summary>
    private QuestionLeftBracketRole ClassifyQuestionLeftBracket()
    {
        var frames = new List<(char Kind, int PendingQuestions)> { ('[', 0) };
        var index = CurrentIndex + 1;
        while (index < Tokens.Count)
        {
            var type = Tokens[index].Type;
            switch (type)
            {
                case LangTokenType.Question:
                    var questionFrame = frames[^1];
                    frames[^1] = (questionFrame.Kind, questionFrame.PendingQuestions + 1);
                    break;
                case LangTokenType.QuestionLeftBracket:
                    var outerFrame = frames[^1];
                    frames[^1] = (outerFrame.Kind, outerFrame.PendingQuestions + 1);
                    frames.Add(('[', 0));
                    break;
                case LangTokenType.LeftBracket:
                    frames.Add(('[', 0));
                    break;
                case LangTokenType.LeftParen:
                    frames.Add(('(', 0));
                    break;
                case LangTokenType.LeftBrace:
                    frames.Add(('{', 0));
                    break;
                case LangTokenType.RightBracket:
                case LangTokenType.RightParen:
                case LangTokenType.RightBrace:
                    if (frames.Count == 1)
                    {
                        if (type != LangTokenType.RightBracket)
                            return QuestionLeftBracketRole.SafeIndex;
                        var nextType = index + 1 < Tokens.Count
                            ? Tokens[index + 1].Type
                            : LangTokenType.EndOfFile;
                        var containerDepth = GetContainerDepthBefore(CurrentIndex);
                        if (nextType == LangTokenType.Colon &&
                            !_pendingTernaryQuestionDepths.Contains(containerDepth) &&
                            !_collectionElementDepths.Contains(containerDepth))
                            return QuestionLeftBracketRole.FullTernary;
                        return QuestionLeftBracketRole.SafeIndex;
                    }

                    frames.RemoveAt(frames.Count - 1);
                    break;
                case LangTokenType.Colon:
                    var colonFrame = frames[^1];
                    if (colonFrame.PendingQuestions > 0)
                        frames[^1] = (colonFrame.Kind, colonFrame.PendingQuestions - 1);
                    else if (frames.Count == 1)
                        return QuestionLeftBracketRole.SafeSlice;
                    break;
            }

            index++;
        }

        return QuestionLeftBracketRole.SafeIndex;
    }

    // 比较表达式
    public LangExpression ParseBinaryExpression()
    {
        var left = ParseNumberOpera1();

        while (CurrentToken.Type is LangTokenType.In or LangTokenType.Is or LangTokenType.IsNot or LangTokenType.LessThanEquals or LangTokenType.GreaterThanEquals
               or LangTokenType.Equals
               or LangTokenType.NotEquals or LangTokenType.LessThan or LangTokenType.GreaterThan)
        {
            var operatorToken = CurrentToken;
            var position = CreateSourcePosition(operatorToken);
            Expect(operatorToken.Type);
            if (operatorToken.Type == LangTokenType.Is && Context.IsInsideIfCondition &&
                primaryParser.TryParseIfPatternRhs(left, position, out var patternCondition))
            {
                left = patternCondition!;
                continue;
            }
            var right = ParseNumberOpera1();
            left = new Operation(left, operatorToken.Type, right, position);
        }

        return left;
    }

    // 加减表达式
    public LangExpression ParseNumberOpera1()
    {
        var left = ParseNumberOpera2();

        while (CurrentToken.Type == LangTokenType.Plus || CurrentToken.Type == LangTokenType.Minus)
        {
            var operatorToken = CurrentToken;
            var position = CreateSourcePosition(operatorToken);
            Expect(operatorToken.Type);
            var right = ParseNumberOpera2();
            left = new Operation(left, operatorToken.Type, right, position);
        }

        return left;
    }

    // 乘除表达式
    public LangExpression ParseNumberOpera2()
    {
        // 处理幂运算（右结合，最高优先级）
        var left = ParsePower();

        // 处理乘法、除法和取模运算（左结合）
        while (CurrentToken.Type is LangTokenType.Star or LangTokenType.Slash or LangTokenType.Percent)
        {
            var operatorToken = CurrentToken;
            var position = CreateSourcePosition(operatorToken);
            Expect(operatorToken.Type);
            var right = ParsePower(); // 右边也需要先处理幂运算
            left = new Operation(left, operatorToken.Type, right, position);
        }

        // 后置自增自减在 ParsePower 中处理（优先级高于乘除），此处不再重复处理

        // 处理 as 操作符
        while (CurrentToken.Type == LangTokenType.As)
        {
            var operatorToken = CurrentToken;
            var position = CreateSourcePosition(operatorToken);
            Expect(LangTokenType.As);
            var right = primaryParser.ParsePrimary();
            // 处理右操作数的点运算符
            right = ParseDotExpr(right);
            left = new Operation(left, operatorToken.Type, right, position);
        }

        return left;
    }

    // 处理幂运算（右结合）
    public LangExpression ParsePower()
    {
        // 递归深度检查
        Context.EnterRecursion();
        try
        {
            // 处理一元运算符（! 和 -）
            if (CurrentToken.Type == LangTokenType.Exclamation || CurrentToken.Type == LangTokenType.Minus)
            {
                var operatorToken = CurrentToken;
                var position = CreateSourcePosition(operatorToken);
                Expect(operatorToken.Type);
                var operand = ParsePower(); // 递归调用以支持多个一元运算符，如 !!a
                return new Operation(null, operatorToken.Type, operand, position);
            }

            var left = primaryParser.ParsePrimary();

            // 处理点运算符（最高优先级）
            left = ParseDotExpr(left);

            // 处理后置自增自减：优先级高于乘除与幂，`k++ * 2` 解析为 `(k++) * 2`
            left = ParsePostfixUpdate(left);

            // 处理右结合的幂运算
            if (CurrentToken.Type == LangTokenType.Caret)
            {
                var operatorToken = CurrentToken;
                var position = CreateSourcePosition(operatorToken);
                Expect(operatorToken.Type);
                var right = ParsePower(); // 递归调用，实现右结合
                left = new Operation(left, operatorToken.Type, right, position);
            }

            return left;
        }
        finally
        {
            Context.ExitRecursion();
        }
    }

    // postfixUpdate = primary ("++" | "--")* ;
    // 后缀自增自减绑定最紧（只弱于点运算），`k++ * 2` 归约为 `(k++) * 2`。
    public LangExpression ParsePostfixUpdate(LangExpression left)
    {
        while (CurrentToken.Type is LangTokenType.PlusPlus or LangTokenType.MinusMinus)
        {
            var operatorToken = CurrentToken;
            var position = CreateSourcePosition(operatorToken);
            Expect(operatorToken.Type);

            // 变量走新的读写回语义；非变量（如 `true++`、`[1,2]++`）沿用旧形式，
            // 由运行时按加法/减法报 INVALID_OPERATION，保持既有错误契约。
            left = left is LangId id
                ? new PostfixUpdateExpression(id, operatorToken.Type == LangTokenType.PlusPlus, position)
                : new Operation(
                    left,
                    operatorToken.Type == LangTokenType.PlusPlus ? LangTokenType.Plus : LangTokenType.Minus,
                    new ScalarLiteralExpression(new LiteralSyntax(LiteralKind.Int, 1, position)),
                    position);
        }

        return left;
    }

// dotExpr = expression ( ("." | "?.") expression )* ;
    public LangExpression ParseDotExpr(LangExpression left)
    {
        while (true)
        {
            if (CurrentToken.Type is LangTokenType.Dot or LangTokenType.QuestionDot)
            {
                // 处理成员访问: left.right / left?.right
                var dotToken = CurrentToken;
                var dotKind = dotToken.Type;
                var position = new SourcePosition(dotToken.Line, dotToken.Column, tokenValue: dotToken.Value);
                Expect(dotKind);

                // `_` 是保留弃元，不能作为成员/属性名；直接检查点号后的名字，
                // 覆盖读取、调用（`.` 后接 `(`）与赋值等全部形态。
                if (CurrentToken.Type == LangTokenType.Identifier && CurrentToken.Value == "_")
                {
                    throw CreateSyntaxError("'_' 是弃元，不能作为属性名");
                }

                LangExpression right;
                if (CurrentToken.Type == LangTokenType.Identifier && Peek().Type == LangTokenType.LeftBracket)
                {
                    var idToken = CurrentToken;
                    var idPosition = new SourcePosition(idToken.Line, idToken.Column, tokenValue: idToken.Value);
                    Expect(LangTokenType.Identifier);
                    right = new LangId(idToken.Value, position: idPosition);
                }
                else
                {
                    right = primaryParser.ParsePrimary();
                }
                left = new Operation(left, dotKind, right, position);
            }
            else if (CurrentToken.Type == LangTokenType.With && Peek().Type == LangTokenType.LeftBrace)
            {
                var withToken = CurrentToken;
                var position = CreateSourcePosition(withToken);
                Expect(LangTokenType.With);
                Expect(LangTokenType.LeftBrace);
                var updates = new List<WithUpdate>();
                var names = new HashSet<string>(StringComparer.Ordinal);
                while (CurrentToken.Type != LangTokenType.RightBrace)
                {
                    if (CurrentToken.Type == LangTokenType.EndOfFile)
                        throw CreateSyntaxError("record with 更新块缺少右花括号 '}'");
                    if (CurrentToken.Type is LangTokenType.Comma or LangTokenType.Semicolon)
                    {
                        CurrentIndex++;
                        continue;
                    }
                    if (CurrentToken.Type != LangTokenType.Identifier)
                        throw CreateSyntaxError("record with 更新必须是 name <- value");
                    var nameToken = CurrentToken;
                    var updatePosition = CreateSourcePosition(nameToken);
                    CurrentIndex++;
                    if (!names.Add(nameToken.Value))
                        throw CreateSyntaxError(updatePosition, nameToken.Value,
                            $"record with 更新成员 '{nameToken.Value}' 重复");
                    Expect(LangTokenType.Assignment);
                    var value = ParseExpression();
                    updates.Add(new WithUpdate(nameToken.Value, value, updatePosition));
                }
                Expect(LangTokenType.RightBrace);
                left = new WithExpression(left, updates, position);
            }
            else if (CurrentToken.Type == LangTokenType.QuestionLeftBracket)
            {
                if (CurrentIndex > 0 && CurrentToken.Line > Tokens[CurrentIndex - 1].Line)
                    break;

                var role = ClassifyQuestionLeftBracket();
                if (role == QuestionLeftBracketRole.FullTernary)
                    break;

                var safeToken = CurrentToken;
                var position = new SourcePosition(safeToken.Line, safeToken.Column, tokenValue: safeToken.Value);
                if (role == QuestionLeftBracketRole.SafeSlice)
                {
                    throw CreateSyntaxError(position, safeToken.Value,
                        "语法错误：安全索引 '?[' 不支持切片语法；请先做空值判断或使用普通切片。");
                }

                Expect(LangTokenType.QuestionLeftBracket);
                var right = ParseExpression();
                Expect(LangTokenType.RightBracket);

                left = left is LangId leftId
                    ? new IndexExpression(leftId, right, position, isSafe: true)
                    : new NestedIndexExpression(left, right, position, isSafe: true);
            }
            else if (CurrentToken.Type == LangTokenType.LeftBracket)
            {
                // 换行开头的 '[' 属于新语句（数组字面量/数组解构），不是上一行的索引访问。
                if (CurrentIndex > 0 && CurrentToken.Line > Tokens[CurrentIndex - 1].Line)
                    break;

                var leftBracketToken = CurrentToken;
                var position = new SourcePosition(leftBracketToken.Line, leftBracketToken.Column,
                    tokenValue: leftBracketToken.Value);
                Expect(LangTokenType.LeftBracket);

                // 检查是否是切片语法（包含冒号）
                var isSlice = false;
                var lookAheadIndex = CurrentIndex;

                // 向前查找冒号，但不要越过右方括号
                while (lookAheadIndex < CurrentIndex + 10 && lookAheadIndex < Tokens.Count) // 限制查找深度避免无限循环
                {
                    var checkToken = Tokens[lookAheadIndex];
                    if (checkToken.Type == LangTokenType.Colon)
                    {
                        isSlice = true;
                        break;
                    }
                    if (checkToken.Type == LangTokenType.RightBracket)
                    {
                        break;
                    }
                    lookAheadIndex++;
                }

                if (isSlice)
                {
                    // 解析切片语法
                    var start = ParseExpression();
                    LangExpression? end = null;
                    LangExpression? step = null;

                    if (CurrentToken.Type == LangTokenType.Colon)
                    {
                        Expect(LangTokenType.Colon);

                        // 检查是否有 end 参数
                        if (CurrentToken.Type != LangTokenType.Colon && CurrentToken.Type != LangTokenType.RightBracket)
                        {
                            end = ParseExpression();
                        }

                        // 检查是否有第二个冒号（步长参数）
                        if (CurrentToken.Type == LangTokenType.Colon)
                        {
                            Expect(LangTokenType.Colon);
                            if (CurrentToken.Type != LangTokenType.RightBracket)
                            {
                                step = ParseExpression();
                            }
                        }
                    }

                    Expect(LangTokenType.RightBracket);

                    // 处理嵌套切片
                    if (left is LangId leftId)
                    {
                        left = new SliceExpression(leftId, start, end, step);
                    }
                    else if (left is IndexExpression or NestedIndexExpression or NestedSliceExpression)
                    {
                        // 任何可以返回集合的表达式都可以进行切片
                        left = new NestedSliceExpression(left, start, end, step, position);
                    }
                    else
                    {
                        // 其他类型的表达式也可能返回集合，统一使用 NestedSliceExpression
                        left = new NestedSliceExpression(left, start, end, step, position);
                    }
                }
                else
                {
                    // 解析普通索引访问
                    var right = ParseExpression(); // 允许索引是复杂表达式
                    Expect(LangTokenType.RightBracket);

                    // 创建 IndexExpression
                    // 如果left是LangId，直接创建 IndexExpression
                    if (left is LangId leftId)
                    {
                        left = new IndexExpression(leftId, right, position);
                    }
                    // 如果left是 IndexExpression，这是嵌套索引访问
                    else if (left is IndexExpression)
                    {
                        // 创建一个特殊的嵌套索引访问表达式
                        left = new NestedIndexExpression(left, right, position);
                    }
                    // 如果left是 NestedIndexExpression，继续嵌套
                    else if (left is NestedIndexExpression)
                    {
                        // 创建更深层的嵌套索引访问
                        left = new NestedIndexExpression(left, right, position);
                    }
                    // 如果left是Operation，这也是嵌套访问
                    else
                    {
                        left = new NestedIndexExpression(left, right, position);
                    }
                }
            }
            else if (CurrentToken.Type == LangTokenType.LeftParen)
            {
                // 下一行的元组赋值或括号 switch/match 表达式语句是新语句，不是前一个表达式的调用参数。
                if (CurrentIndex > 0 && CurrentToken.Line > Tokens[CurrentIndex - 1].Line &&
                    (IsFollowingTupleAssignment() || Peek().Type is LangTokenType.Switch or LangTokenType.Match))
                    break;

                // 处理函数调用: left(arguments)
                var leftParenToken = CurrentToken;
                var position = new SourcePosition(leftParenToken.Line, leftParenToken.Column,
                    tokenValue: leftParenToken.Value);
                Expect(LangTokenType.LeftParen);
                functionParser.ParseArgList(out var positionalArgs, out var namedArgs);
                Expect(LangTokenType.RightParen);

                // 创建函数调用表达式（支持命名参数）
                var callExpression = new FunctionCallExpression(left, positionalArgs, namedArgs, position);
                if (CurrentToken.Type == LangTokenType.LeftBrace && IsObjectInitializerStart())
                {
                    callExpression.Initializers = ParseObjectInitializerMembers();
                }
                left = callExpression;
            }
            else
            {
                break;
            }
        }

        return left;
    }

    public bool IsObjectInitializerStart()
    {
        if (Context.IsObjectInitializerSuppressed) return false;
        if (CurrentToken.Type != LangTokenType.LeftBrace) return false;
        if (CurrentIndex + 1 < Tokens.Count && Tokens[CurrentIndex + 1].Type == LangTokenType.RightBrace)
            return true;
        if (CurrentIndex + 2 >= Tokens.Count) return false;
        var name = Tokens[CurrentIndex + 1];
        var op = Tokens[CurrentIndex + 2];
        return name.Type == LangTokenType.Identifier && op.Type == LangTokenType.Assignment;
    }

    public List<ObjectInitializerMember> ParseObjectInitializerMembers()
    {
        var members = new List<ObjectInitializerMember>();
        Expect(LangTokenType.LeftBrace);
        var names = new HashSet<string>(StringComparer.Ordinal);
        while (CurrentToken.Type != LangTokenType.RightBrace)
        {
            if (CurrentToken.Type == LangTokenType.EndOfFile)
                throw CreateSyntaxError("对象初始化器缺少右花括号 '}'");
            if (CurrentToken.Type is LangTokenType.Comma or LangTokenType.Semicolon)
            {
                CurrentIndex++;
                continue;
            }
            if (CurrentToken.Type != LangTokenType.Identifier)
                throw CreateSyntaxError("对象初始化器成员必须是 name <- value");
            var nameToken = CurrentToken;
            var memberPosition = CreateSourcePosition(nameToken);
            var memberName = nameToken.Value;
            CurrentIndex++;
            if (!names.Add(memberName))
                throw CreateSyntaxError($"对象初始化器成员 '{memberName}' 重复赋值");
            Expect(LangTokenType.Assignment);
            var value = ParseExpression();
            members.Add(new ObjectInitializerMember(memberName, value, memberPosition));
        }
        Expect(LangTokenType.RightBrace);
        return members;
    }

    /// <summary>
    /// 判断换行后的 '(' 是否开启一条元组解构语句：括号内只允许标识符、逗号与嵌套括号，
    /// 且配对右括号之后紧跟 '&lt;-'。支持平坦 (a, b)、嵌套 (x, (y, z)) 与单元素 (x) 三种目标形态。
    /// </summary>
    private bool IsFollowingTupleAssignment()
    {
        // CurrentIndex 指向左括号，从它开始配对，避免把内部的 (y, z) 当成语句目标。
        var index = CurrentIndex;
        var depth = 0;
        var identifiers = 0;
        var onlyDestructuringTargets = true;

        while (index < Tokens.Count)
        {
            var token = Tokens[index];
            switch (token.Type)
            {
                case LangTokenType.LeftParen:
                    depth++;
                    break;
                case LangTokenType.RightParen:
                    depth--;
                    if (depth == 0)
                    {
                        // 单元素目标 (x) 也合法；出现非目标 token 则说明是普通表达式实参。
                        return onlyDestructuringTargets && identifiers >= 1 &&
                               index + 1 < Tokens.Count &&
                               Tokens[index + 1].Type == LangTokenType.Assignment;
                    }

                    break;
                case LangTokenType.Identifier:
                    identifiers++;
                    break;
                case LangTokenType.Comma:
                    break;
                default:
                    onlyDestructuringTargets = false;
                    break;
            }

            index++;
        }

        return false;
    }

    #endregion
}
