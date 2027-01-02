using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.LangParser.Core;
using Old8Lang.Syntax;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// 表达式解析器
/// 负责解析各种表达式，包括算术、逻辑、比较、三元表达式等
/// </summary>
public partial class ExpressionParser(ParserContext context, PrimaryParser primaryParser, FunctionParser functionParser)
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
        // 编译期计算前缀：`comptime <表达式>`，绑定到完整右侧表达式；`comptime(...)` 等仍按普通标识符/调用解析。
        if (IsComptimePrefixAtCurrent())
        {
            var comptimeToken = CurrentToken;
            var comptimePosition = new SourcePosition(comptimeToken.Line, comptimeToken.Column,
                tokenValue: comptimeToken.Value);
            CurrentIndex++;
            var operand = ParseTernaryOperand();
            return new ComptimeExpression(operand, comptimePosition);
        }

        // 1. 解析逻辑表达式
        var expr = ParseBoolOpera();
        // 2. 解析空值合并表达式
        expr = ParseNullishCoalescing(expr);
        // 3. 解析三元表达式
        expr = ParseTernaryExpression(expr);
        return expr;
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

    /// <summary>判断当前 comptime 是否为与操作数分隔的前缀形式，而非同名变量或成员访问。</summary>
    private bool IsComptimePrefixAtCurrent()
    {
        if (!ContextualKeywordRegistry.HasIdentity(CurrentToken, ContextualKeywordType.Comptime))
            return false;
        var nextIndex = CurrentIndex + 1;
        if (nextIndex >= Tokens.Count)
            return false;
        var next = Tokens[nextIndex];
        var tokenEnd = CurrentToken.Column + CurrentToken.Value.Length;
        // 前缀必须与操作数同行且以空白分隔；紧贴括号/运算符/后缀均保持普通标识符语义。
        if (next.Line != CurrentToken.Line || next.Column <= tokenEnd)
            return false;
        // comptime -1 是前缀；comptime - 1 保留同名变量的减法语义。
        if (next.Type == LangTokenType.Minus)
            return nextIndex + 1 < Tokens.Count && Tokens[nextIndex + 1].Line == next.Line &&
                   Tokens[nextIndex + 1].Column == next.Column + 1;
        return next.Type is LangTokenType.Identifier or LangTokenType.Number or
            LangTokenType.String or LangTokenType.RawString or LangTokenType.Char or
            LangTokenType.RawDslBlock or LangTokenType.True or LangTokenType.False or
            LangTokenType.Null or LangTokenType.This or LangTokenType.Super or
            LangTokenType.New or LangTokenType.Not or LangTokenType.LeftParen or
            LangTokenType.LeftBracket or
            LangTokenType.Exclamation or LangTokenType.Func or
            LangTokenType.Async or LangTokenType.If;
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

    // 比较表达式（支持同方向有序比较链）
    public LangExpression ParseBinaryExpression()
    {
        var left = ParseNumberOpera1();
        if (!IsComparisonOperatorToken(CurrentToken.Type))
            return left;

        List<LangExpression>? operands = null;
        List<LangTokenType>? operators = null;
        List<SourcePosition>? operatorPositions = null;
        LangExpression current = left;

        while (IsComparisonOperatorToken(CurrentToken.Type))
        {
            var operatorToken = CurrentToken;
            var position = CreateSourcePosition(operatorToken);
            var operatorType = operatorToken.Type;

            Expect(operatorToken.Type);
            if (operatorType == LangTokenType.Is && Context.IsInsideIfCondition &&
                primaryParser.TryParseIfPatternRhs(current, position, out var patternCondition))
            {
                current = patternCondition!;
                if (IsComparisonOperatorToken(CurrentToken.Type))
                    throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                        "链式比较不能混入 is 模式匹配；请使用 and 显式连接");
                if (operands is not null)
                    throw CreateSyntaxError(position, operatorToken.Value,
                        "链式比较不能混入 is 模式匹配；请使用 and 显式连接");
                continue;
            }

            var right = ParseNumberOpera1();

            if (IsOrderedComparisonOperator(operatorType))
            {
                if (operands is null)
                {
                    operands = [current];
                    operators = [];
                    operatorPositions = [];
                }

                if (operators!.Count > 0 && !IsSameDirection(operators[0], operatorType))
                {
                    throw CreateSyntaxError(position, operatorToken.Value,
                        $"链式比较只接受同一方向的有序比较，不能混用 '{OperatorText(operators[0])}' 与 '{OperatorText(operatorType)}'；请改用显式 and");
                }

                operands.Add(right);
                operators.Add(operatorType);
                operatorPositions!.Add(position);
                current = right;
                continue;
            }

            // 单一 == / != / in / is 保持原有二元语义
            var operation = new Operation(current, operatorType, right, position);
            if (operands is not null)
            {
                throw CreateSyntaxError(position, operatorToken.Value,
                    $"链式比较不能混入 '{OperatorText(operatorType)}'；请改用显式 and");
            }
            current = operation;

            if (IsComparisonOperatorToken(CurrentToken.Type))
            {
                var next = CurrentToken;
                throw CreateSyntaxError(CreateSourcePosition(next), next.Value,
                    $"链式比较不能使用 '{OperatorText(operatorType)}' 后继续比较；请改用显式 and");
            }
        }

        if (operands is not null && operators is not null && operatorPositions is not null)
        {
            return operators.Count == 1
                ? new Operation(operands[0], operators[0], operands[1], operatorPositions[0])
                : new ChainedComparisonExpression(operands, operators, operatorPositions, left.Position);
        }

        return current;
    }

    // 加减表达式
    public LangExpression ParseNumberOpera1()
    {
        var left = ParseNumberOpera2();

        while (CurrentToken.Type is LangTokenType.Plus or LangTokenType.Minus)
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
        // 子表达式位置也允许 `comptime` 前缀（如 `1 + comptime 2`）；绑定到右侧完整表达式。
        if (IsComptimePrefixAtCurrent())
        {
            var comptimeToken = CurrentToken;
            var comptimePosition = new SourcePosition(comptimeToken.Line, comptimeToken.Column,
                tokenValue: comptimeToken.Value);
            CurrentIndex++;
            return new ComptimeExpression(ParsePower(), comptimePosition);
        }

        // 递归深度检查
        Context.EnterRecursion();
        try
        {
            // 处理一元运算符（! 和 -）
            if (CurrentToken.Type is LangTokenType.Exclamation or LangTokenType.Minus)
            {
                var operatorToken = CurrentToken;
                var position = CreateSourcePosition(operatorToken);
                RejectRemovedNot(operatorToken, position);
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

    #endregion
}
