using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Syntax;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// 语句解析器 - 赋值语句
/// </summary>
public partial class StatementParser
{
    private static bool IsAssignmentOperator(LangTokenType type) =>
        type is LangTokenType.Assignment or LangTokenType.ResultPropagationAssignment;

    private LangExpression ParseAssignmentValue(LangToken operatorToken)
    {
        if (operatorToken.Type == LangTokenType.ResultPropagationAssignment)
        {
            var opPosition = CreateSourcePosition(operatorToken);
            Context.RecordResultPropagation(opPosition);
            var operand = _expressionParser.ParseExpression();
            return new ResultPropagationExpression(operand, opPosition);
        }

        return _expressionParser.ParseExpression();
    }

    private void RejectResultPropagationTarget(SourcePosition position, string targetText, string targetKind) =>
        throw CreateSyntaxError(position, targetText,
            $"Result 传播 `<-?` 只能写入单个局部变量，不能写入{targetKind}");

    public SetStatement ParseSet()
    {
        // 平凡赋值目标（x <- expr / x <-? expr）是声明/写入，不是读取被阻止的模式绑定名。
        if (CurrentToken.Type == LangTokenType.Identifier && IsAssignmentOperator(Peek().Type))
        {
            var targetToken = CurrentToken;
            var targetPosition = CreateSourcePosition(targetToken);
            CurrentIndex++;
            var operatorToken = CurrentToken;
            CurrentIndex++;
            if (operatorToken.Type == LangTokenType.ResultPropagationAssignment && targetToken.Value == "_")
                RejectResultPropagationTarget(targetPosition, "_", "弃元 '_'");
            var assigned = ParseAssignmentValue(operatorToken);
            return new SetStatement(new LangId(targetToken.Value, position: targetPosition), assigned, targetPosition);
        }

        // 特殊处理带有类型注解的赋值语句：a:int <- value / a:int <-? value 或 a:int (只有类型注解)
        if (CurrentToken.Type == LangTokenType.Identifier && Peek().Type == LangTokenType.Colon)
        {
            // 带有类型注解的赋值语句
            var id = _functionParser.ParseTypedIdentifier(false); // 使用 ParseTypedIdentifier 处理类型注解
            if (id.IdName == "_")
            {
                throw CreateSyntaxError("'_' 是弃元，不能带类型注解声明为变量");
            }

            // 检查是否有赋值符号
            if (IsAssignmentOperator(CurrentToken.Type))
            {
                var operatorToken = CurrentToken;
                CurrentIndex++;
                var expr = ParseAssignmentValue(operatorToken);
                return new SetStatement(id, expr, id.Position);
            }

            // 只有类型注解，没有赋值，创建赋值 Null 的语句
            var nullExpr = new ScalarLiteralExpression(LiteralSyntax.Null(id.Position));
            return new SetStatement(id, nullExpr, id.Position);
        }

        // 解析左值表达式 - 只能是标识符、this或复杂左值（如a.b或a[b]），不能是解构模式
        var leftExpr = _primaryParser.ParsePrimary();

        // 处理点访问和索引访问等复杂左值表达式
        leftExpr = _expressionParser.ParseDotExpr(leftExpr);

        // 安全成员访问 ?. 只用于读取，不能出现在赋值目标链中（含嵌套链）
        var safeAccessInTarget = FindQuestionDotInAssignmentTarget(leftExpr);
        if (safeAccessInTarget is not null)
        {
            throw CreateQuestionDotAssignmentTargetError(safeAccessInTarget);
        }

        var safeIndexInTarget = FindSafeIndexInAssignmentTarget(leftExpr);
        if (safeIndexInTarget is not null)
        {
            throw CreateSyntaxError(safeIndexInTarget.Position, "?[",
                "安全索引 '?[' 不能作为赋值目标；它只用于读取，写入请使用普通索引 '['");
        }

        // 检查是否有类型注解
        var assumptionType = "";
        if (CurrentToken.Type == LangTokenType.Colon)
        {
            Expect(LangTokenType.Colon);

            // 使用 FunctionParser 的 ParseComplexTypeAnnotation 处理复杂类型注解
            assumptionType = _functionParser.ParseComplexTypeAnnotation();
        }

        if (CurrentToken.Type == LangTokenType.ResultPropagationAssignment)
        {
            RejectResultPropagationTarget(CreateSourcePosition(CurrentToken), leftExpr.ToString() ?? "<target>",
                leftExpr is LangId { IdName: "_" } ? "弃元 '_'" : "字段、索引或解构目标");
        }

        // 检查是否有赋值符号
        // 如果没有赋值符号，说明这是一个只有类型注解的字段声明（会初始化为 Null）
        if (CurrentToken.Type != LangTokenType.Assignment)
        {
            // 只有类型注解，没有赋值，创建一个赋值 Null 的语句
            if (leftExpr is LangId leftLangId)
            {
                var nullExpr = new ScalarLiteralExpression(LiteralSyntax.Null(leftLangId.Position));
                return new SetStatement(
                    new LangId(leftLangId.IdName, assumptionType, position: leftLangId.Position), nullExpr,
                    leftLangId.Position);
            }

            throw CreateSyntaxError("只有类型注解没有赋值时，左值必须是标识符");
        }

        var plainOperator = CurrentToken;
        CurrentIndex++;
        var expression = ParseAssignmentValue(plainOperator);

        // 处理不同类型的左值表达式
        if (leftExpr is LangId langId)
        {
            // 普通标识符赋值：identifier <- value
            return new SetStatement(new LangId(langId.IdName, assumptionType, position: leftExpr.Position), expression,
                leftExpr.Position);
        }

        // 复杂左值表达式赋值：a[b] <- value 或 a.a <- value 或 this.a <- value
        return new SetStatement(leftExpr, expression, leftExpr.Position);
    }

    /// <summary>
    /// 沿赋值目标的成员链回溯查找 ?.；索引键与调用实参不属于赋值目标链，不检查。
    /// </summary>
    private static Operation? FindQuestionDotInAssignmentTarget(LangExpression target) => target switch
    {
        Operation { Opera: LangTokenType.QuestionDot } op => op,
        Operation { Opera: LangTokenType.Dot, Left: { } chained } => FindQuestionDotInAssignmentTarget(chained),
        FunctionCallExpression call => FindQuestionDotInAssignmentTarget(call.FunctionExpression),
        NestedIndexExpression index => FindQuestionDotInAssignmentTarget(index.Target),
        NestedSliceExpression slice => FindQuestionDotInAssignmentTarget(slice.Target),
        GenericInstanceExpression generic => FindQuestionDotInAssignmentTarget(generic.BaseExpression),
        _ => null
    };

    private SyntaxError CreateQuestionDotAssignmentTargetError(Operation questionDot) =>
        CreateSyntaxError(questionDot.Position, "?.",
            "安全成员访问 '?.' 不能作为赋值目标；它只用于读取，赋值请使用普通成员访问 '.'");

    /// <summary>
    /// 沿赋值目标链查找安全索引；安全索引只用于读取，不能作为写入目标。
    /// </summary>
    private static LangExpression? FindSafeIndexInAssignmentTarget(LangExpression target) => target switch
    {
        IndexExpression { IsSafe: true } index => index,
        NestedIndexExpression { IsSafe: true } index => index,
        NestedIndexExpression index => FindSafeIndexInAssignmentTarget(index.Target),
        Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot, Left: { } chained } =>
            FindSafeIndexInAssignmentTarget(chained),
        FunctionCallExpression call => FindSafeIndexInAssignmentTarget(call.FunctionExpression),
        NestedSliceExpression slice => FindSafeIndexInAssignmentTarget(slice.Target),
        GenericInstanceExpression generic => FindSafeIndexInAssignmentTarget(generic.BaseExpression),
        _ => null
    };

    /// <summary>
    /// 解析数组解构赋值：[a, b] &lt;- [1, 2] 或 [head, ..tail] &lt;- values
    /// </summary>
    private SetStatement ParseArrayDestructuring()
    {
        Expect(LangTokenType.LeftBracket);
        var position = CreateSourcePosition(CurrentToken);

        // 解析解构的标识符列表；空槽用 "_" 表示弃元
        var identifiers = new List<(string Name, SourcePosition Position)>();
        string? restName = null;
        var restPosition = position;

        while (CurrentToken.Type != LangTokenType.RightBracket)
        {
            // 剩余捕获：..tail
            if (CurrentToken.Type == LangTokenType.DotDot)
            {
                if (restName is not null)
                    throw CreateSyntaxError("数组解构最多只能有一个剩余捕获 '..name'");

                Expect(LangTokenType.DotDot);
                if (CurrentToken.Type != LangTokenType.Identifier)
                    throw CreateSyntaxError("数组解构的剩余捕获 '..' 后必须是标识符或 '_'");

                restPosition = CreateSourcePosition(CurrentToken);
                restName = CurrentToken.Value;
                Expect(LangTokenType.Identifier);

                if (CurrentToken.Type == LangTokenType.Comma)
                    Expect(LangTokenType.Comma);
                if (CurrentToken.Type != LangTokenType.RightBracket)
                    throw CreateSyntaxError("数组解构的剩余捕获 '..name' 必须位于末尾");
                break;
            }

            // 允许跳过空元素，如 [a, , b]
            if (CurrentToken.Type == LangTokenType.Comma)
            {
                identifiers.Add(("_", CreateSourcePosition(CurrentToken)));
                Expect(LangTokenType.Comma);
                continue;
            }

            // 解析标识符，只能是简单标识符，不能是复杂表达式
            if (CurrentToken.Type != LangTokenType.Identifier)
            {
                throw CreateSyntaxError("数组解构赋值中的标识符必须是简单标识符");
            }

            var ident = CurrentToken.Value;
            identifiers.Add((ident, CreateSourcePosition(CurrentToken)));
            Expect(LangTokenType.Identifier);

            // 元素之间必须由 ',' 分隔；缺逗号（如 [a ..tail]）不能静默接受
            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
            }
            else if (CurrentToken.Type != LangTokenType.RightBracket)
            {
                throw CreateSyntaxError(
                    $"数组解构元素之间期望 ',' 或 ']'，但得到 {CurrentToken.Type}");
            }
        }

        Expect(LangTokenType.RightBracket);

        // 当前解构节点不保存类型注解；仍需消费完整语法。
        if (CurrentToken.Type == LangTokenType.Colon)
        {
            Expect(LangTokenType.Colon);
            Expect(LangTokenType.Identifier);

            // 检查是否为可空类型（例如 "int?"）
            if (CurrentToken.Type == LangTokenType.Question)
            {
                Expect(LangTokenType.Question);
            }
        }

        if (CurrentToken.Type == LangTokenType.ResultPropagationAssignment)
            RejectResultPropagationTarget(CreateSourcePosition(CurrentToken), CurrentToken.Value, "解构目标");
        Expect(LangTokenType.Assignment);
        var expression = _expressionParser.ParseExpression();

        if (restName is not null)
        {
            EnsureUniqueDestructuringNames(identifiers, restName, restPosition);
            var pattern = new ArrayDestructuringPattern(
                [.. identifiers.Select(item => new DestructuringTarget(item.Name, item.Position))],
                new DestructuringRestTarget(restName, restPosition),
                position);
            return new SetStatement(pattern, expression, position);
        }

        // 创建一个特殊的SetStatement，其中Id是一个Operation，表示数组解构
        var destructExpr = new Operation(
            new LangId("array_destruct"),
            LangTokenType.LeftBracket,
            new LangId(string.Join(",", identifiers.Select(item => item.Name == "_" ? "null" : item.Name))),
            position);

        return new SetStatement(destructExpr, expression, position);
    }

    /// <summary>
    /// 带剩余捕获的解构要求所有目标名互不重复（不含弃元）。
    /// </summary>
    private void EnsureUniqueDestructuringNames(
        List<(string Name, SourcePosition Position)> identifiers,
        string restName,
        SourcePosition restPosition)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, identPosition) in identifiers)
        {
            if (name == "_")
                continue;
            if (!seen.Add(name))
                throw CreateSyntaxError(identPosition, name, $"数组解构中重复绑定变量 '{name}'");
        }

        if (restName != "_" && !seen.Add(restName))
            throw CreateSyntaxError(restPosition, restName, $"数组解构中重复绑定变量 '{restName}'");
    }

    /// <summary>
    /// 解析对象解构赋值：{name, age} &lt;- person
    /// </summary>
    private SetStatement ParseObjectDestructuring()
    {
        Expect(LangTokenType.LeftBrace);
        var position = CreateSourcePosition(CurrentToken);

        // 解析解构的属性列表
        var properties = new List<string>();
        while (CurrentToken.Type != LangTokenType.RightBrace)
        {
            // 解析属性名
            if (CurrentToken.Type != LangTokenType.Identifier)
            {
                throw CreateSyntaxError("对象解构赋值中的属性名必须是简单标识符");
            }

            var propertyName = CurrentToken.Value;
            if (propertyName == "_")
            {
                throw CreateSyntaxError("'_' 是弃元，不能作为属性名");
            }

            Expect(LangTokenType.Identifier);

            // 检查是否有别名，如 {name: newName}
            if (CurrentToken.Type == LangTokenType.Colon)
            {
                Expect(LangTokenType.Colon);
                if (CurrentToken.Type != LangTokenType.Identifier)
                {
                    throw CreateSyntaxError("对象解构赋值中的别名必须是简单标识符");
                }

                var aliasName = CurrentToken.Value;
                Expect(LangTokenType.Identifier);

                // 格式：propertyName:aliasName
                properties.Add($"{propertyName}:{aliasName}");
            }
            else
            {
                // 只有属性名，没有别名
                properties.Add(propertyName);
            }

            // 检查是否还有更多属性
            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
            }
        }

        Expect(LangTokenType.RightBrace);

        // 检查是否有类型注解
        if (CurrentToken.Type == LangTokenType.Colon)
        {
            Expect(LangTokenType.Colon);
            Expect(LangTokenType.Identifier);
        }

        if (CurrentToken.Type == LangTokenType.ResultPropagationAssignment)
            RejectResultPropagationTarget(CreateSourcePosition(CurrentToken), CurrentToken.Value, "解构目标");
        Expect(LangTokenType.Assignment);
        var expression = _expressionParser.ParseExpression();

        // 创建一个特殊的SetStatement，其中Id是一个Operation，表示对象解构
        var destructExpr = new Operation(
            new LangId("object_destruct"),
            LangTokenType.LeftBrace,
            new LangId(string.Join(",", properties)),
            position);

        return new SetStatement(destructExpr, expression, position);
    }

    // ifStatement = "if" expression block ( "elif" expression block )* ( "else" block )? ;

    public SetStatement ParsePlusPlus()
    {
        var idPos = CreateSourcePosition(CurrentToken);
        var identifier = CurrentToken.Value;
        Expect(LangTokenType.Identifier);
        Expect(LangTokenType.PlusPlus);
        return new SetStatement(new LangId("_", position: idPos),
            new PostfixUpdateExpression(new LangId(identifier, position: idPos), isIncrement: true, idPos),
            idPos);
    }

    /// <summary>
    /// minusMinus = identifier "--"
    /// </summary>
    /// <returns>i--运算</returns>
    public SetStatement ParseMinusMinus()
    {
        var idPos = CreateSourcePosition(CurrentToken);
        var identifier = CurrentToken.Value;
        Expect(LangTokenType.Identifier);
        Expect(LangTokenType.MinusMinus);
        return new SetStatement(new LangId("_", position: idPos),
            new PostfixUpdateExpression(new LangId(identifier, position: idPos), isIncrement: false, idPos),
            idPos);
    }
}
