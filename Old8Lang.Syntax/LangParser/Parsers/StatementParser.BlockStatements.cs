using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// 语句解析器 - 块语句
/// </summary>
public partial class StatementParser
{
    public BlockStatement ParseBlock(IEnumerable<string>? predeclaredNames = null)
    {
        // 块级跟踪：记录本块内解析到的 throw 表达式，构建完成后写入 BlockStatement 标志，
        // 供 ErrorSyntaxScanner 在编译期决定异常捕获信息开关（语句遍历无法到达表达式）。
        var tracking = Context.EnterThrowExpressionScope(functionScope: false);
        BlockStatement result;
        try
        {
            result = ParseBlockCore(predeclaredNames);
        }
        finally
        {
            Context.ExitThrowExpressionScope();
        }

        result.HasThrowExpression = tracking.HasThrowExpression;
        result.HasExplicitCauseThrowExpression = tracking.HasExplicitCauseThrowExpression;
        return result;
    }

    private BlockStatement ParseBlockCore(IEnumerable<string>? predeclaredNames = null)
    {
        // 处理大括号包围的块
        if (CurrentToken.Type == LangTokenType.LeftBrace)
        {
            var openBracePos = CreateSourcePosition(CurrentToken);
            Expect(LangTokenType.LeftBrace);
            var statements = new List<IOldLangTree>();
            Context.EnterDeclaredScope();
            if (predeclaredNames is not null)
            {
                foreach (var name in predeclaredNames)
                    Context.RecordDeclaredName(name);
            }

            try
            {
                while (CurrentToken.Type != LangTokenType.RightBrace)
                {
                    // 跳过开头的分号（空语句）
                    SkipOptionalSemicolons();

                    // 如果跳过分号后遇到右大括号，退出循环
                    if (CurrentToken.Type == LangTokenType.RightBrace)
                    {
                        break;
                    }

                    // 尝试解析语句
                    var statement = ParseStatement();

                    // 只有当语句不是空语句时才添加到列表中
                    if (statement is not SetStatement { Id.IdName: "", Value: LangId { IdName: "" } })
                    {
                        statements.Add(statement);
                        if (statement is SetStatement assigned && !string.IsNullOrEmpty(assigned.Id?.IdName))
                            Context.RecordDeclaredName(assigned.Id!.IdName);
                    }

                    SkipOptionalSemicolons(); // 跳过可选的分号分隔符
                }
            }
            catch (SyntaxError)
            {
                // 直接抛出语法错误，不再包装
                throw;
            }
            catch (Exception ex)
            {
                if (ex.Message != "EndOfBlock")
                {
                    throw;
                }
            }
            finally
            {
                Context.ExitDeclaredScope();
            }

            var closeBracePos = CreateSourcePosition(CurrentToken);
            Expect(LangTokenType.RightBrace);
            return new BlockStatement(statements, openBracePos, closeBracePos);
        }

        // 处理单个语句 - 没有大括号的情况
        // 保存当前索引，以便在解析失败时恢复
        var savedIndex = CurrentIndex;

        try
        {
            // 解析单个语句
            var statement = ParseStatement();
            // 返回包含这个语句的BlockStatement
            return new BlockStatement([statement], statement.Position, statement.Position);
        }
        catch (SyntaxError)
        {
            // 如果解析失败，恢复索引并重新抛出错误
            CurrentIndex = savedIndex;
            throw;
        }
    }

    /// <summary>
    /// 解析try语句
    /// </summary>
    /// <returns>TryStatement对象</returns>

    public TryStatement ParseTryStatement()
    {
        var tryPosition = CreateSourcePosition(CurrentToken);
        Expect(LangTokenType.Try);

        // 解析try块
        var tryBlock = ParseBlock();

        // 解析catch子句列表
        var catchClauses = new List<CatchClause>();

        // 循环解析catch块
        while (CurrentToken.Type == LangTokenType.Catch)
        {
            var catchPosition = CreateSourcePosition(CurrentToken);
            Expect(LangTokenType.Catch);

            CatchClauseHeader header;
            try
            {
                header = ParseCatchClauseHeader();
            }
            catch (SyntaxError error)
            {
                // 非法 catch 头：记录首个错误并恢复到下一 catch / else / finally，
                // 避免错误在同一个 try 内级联。
                Context.RecordSyntaxError(error);
                RecoverToNextCatchClauseBoundary();
                continue;
            }

            // 解析可选的 where 子句 (Exception Filter)
            LangExpression? filter = null;
            if (CurrentToken.Type == LangTokenType.Where)
            {
                Expect(LangTokenType.Where);
                var previousFilterDepth = Context.EnterCatchFilter();
                try
                {
                    var previousSuppression = Context.EnterObjectInitializerSuppression();
                    try
                    {
                        filter = _expressionParser.ParseExpression();
                    }
                    finally
                    {
                        Context.ExitObjectInitializerSuppression(previousSuppression);
                    }
                }
                finally
                {
                    Context.ExitCatchFilter(previousFilterDepth);
                }
            }

            // 解析catch块：catch 体拥有当前层最内层处理器，可裸重抛
            Context.EnterCatch();
            BlockStatement catchBlock;
            try
            {
                catchBlock = ParseBlock();
            }
            finally
            {
                Context.ExitCatch();
            }

            catchClauses.Add(new CatchClause(
                header.Types,
                header.BindingKind,
                header.Variable,
                filter,
                catchBlock,
                catchPosition,
                catchBlock.EndPosition));
        }

        // 解析else块（可选）：只允许位于 catch 子句之后、finally 之前
        BlockStatement? elseBlock = null;
        if (CurrentToken.Type == LangTokenType.Else)
        {
            var elseToken = CurrentToken;
            if (catchClauses.Count == 0)
            {
                throw CreateSyntaxError(
                    CreateSourcePosition(elseToken),
                    elseToken.Value,
                    "语法错误：try 的 else 分支需要至少一个 catch 子句。");
            }

            Expect(LangTokenType.Else);
            elseBlock = ParseBlock();

            if (CurrentToken.Type == LangTokenType.Else)
            {
                throw CreateSyntaxError(
                    CreateSourcePosition(CurrentToken),
                    CurrentToken.Value,
                    "语法错误：try 语句只能有一个 else 分支。");
            }

            if (CurrentToken.Type == LangTokenType.Catch)
            {
                throw CreateSyntaxError(
                    CreateSourcePosition(CurrentToken),
                    CurrentToken.Value,
                    "语法错误：else 分支必须位于所有 catch 子句之后。");
            }
        }

        // 解析finally块（可选）
        BlockStatement? finallyBlock = null;
        if (CurrentToken.Type == LangTokenType.Finally)
        {
            Expect(LangTokenType.Finally);
            // 直接解析finally块，不使用ParseBlock，避免finally被视为单独的语句
            var statements = new List<IOldLangTree>();
            SourcePosition finallyStart;
            SourcePosition finallyEnd;
            if (CurrentToken.Type == LangTokenType.LeftBrace)
            {
                finallyStart = CreateSourcePosition(CurrentToken);
                CurrentIndex++;
                while (CurrentToken.Type != LangTokenType.RightBrace)
                {
                    statements.Add(ParseStatement());
                }

                finallyEnd = CreateSourcePosition(CurrentToken);
                CurrentIndex++;
            }
            else
            {
                var stmt = ParseStatement();
                finallyStart = stmt.Position;
                finallyEnd = stmt.Position;
                statements.Add(stmt);
            }

            finallyBlock = new BlockStatement(statements, finallyStart, finallyEnd);
        }

        if (CurrentToken.Type == LangTokenType.Else)
        {
            throw CreateSyntaxError(
                CreateSourcePosition(CurrentToken),
                CurrentToken.Value,
                "语法错误：else 分支必须位于 finally 之前。");
        }

        // 创建TryStatement对象
        return new TryStatement(tryBlock, catchClauses, elseBlock, finallyBlock, tryPosition);
    }

    private readonly record struct CatchClauseHeader(
        IReadOnlyList<CatchType> Types,
        CatchBindingKind BindingKind,
        LangId? Variable);

    private CatchClauseHeader ParseCatchClauseHeader()
    {
        if (CurrentToken.Type == LangTokenType.LeftBrace)
        {
            return new CatchClauseHeader([], CatchBindingKind.Omitted, null);
        }

        if (CurrentToken.Type != LangTokenType.LeftParen)
        {
            throw CreateSyntaxError(
                CreateSourcePosition(CurrentToken),
                CurrentToken.Value,
                "语法错误：catch 头只能写成 catch、catch () 或 catch (类型 [变量])。");
        }

        Expect(LangTokenType.LeftParen);

        if (CurrentToken.Type == LangTokenType.RightParen)
        {
            Expect(LangTokenType.RightParen);
            return new CatchClauseHeader([], CatchBindingKind.Omitted, null);
        }

        if (CurrentToken.Type is LangTokenType.Pipe or LangTokenType.Or)
        {
            var badToken = CurrentToken;
            throw CreateSyntaxError(
                CreateSourcePosition(badToken),
                badToken.Value,
                badToken.Type == LangTokenType.Pipe
                    ? "语法错误：catch 联合类型在 | 前缺少异常类型。"
                    : "语法错误：catch 联合捕获使用单个 |，不能使用 ||。");
        }

        if (CurrentToken.Type != LangTokenType.Identifier)
        {
            throw CreateSyntaxError(
                CreateSourcePosition(CurrentToken),
                CurrentToken.Value,
                "语法错误：catch 头中需要异常类型或标识符。");
        }

        var firstToken = CurrentToken;
        var firstPosition = CreateSourcePosition(firstToken);
        CurrentIndex++;

        if (CurrentToken.Type == LangTokenType.Pipe)
        {
            if (firstToken.Value == "_")
            {
                throw CreateSyntaxError(
                    firstPosition,
                    firstToken.Value,
                    "语法错误：弃元 _ 不能作为联合捕获中的类型。");
            }

            var types = new List<CatchType> { new(firstToken.Value, firstPosition) };
            return ParseUnionCatchHeaderTail(types);
        }

        if (CurrentToken.Type == LangTokenType.Identifier)
        {
            if (firstToken.Value == "_")
            {
                throw CreateSyntaxError(
                    CreateSourcePosition(CurrentToken),
                    CurrentToken.Value,
                    "语法错误：弃元 _ 不能绑定变量。");
            }

            var variableToken = CurrentToken;
            var variablePosition = CreateSourcePosition(variableToken);
            CurrentIndex++;

            if (CurrentToken.Type == LangTokenType.Pipe)
            {
                throw CreateSyntaxError(
                    CreateSourcePosition(CurrentToken),
                    CurrentToken.Value,
                    "语法错误：联合捕获只能在整个类型列表末尾写一个变量，不能为每项分别写变量。");
            }

            if (CurrentToken.Type != LangTokenType.RightParen)
            {
                throw CreateSyntaxError(
                    CreateSourcePosition(CurrentToken),
                    CurrentToken.Value,
                    "语法错误：catch 头中变量后只能跟 )。");
            }

            Expect(LangTokenType.RightParen);

            var (kind, variable) = variableToken.Value == "_"
                ? (CatchBindingKind.Discard, (LangId?)null)
                : (CatchBindingKind.Named, new LangId(variableToken.Value, position: variablePosition));
            return new CatchClauseHeader([new CatchType(firstToken.Value, firstPosition)], kind, variable);
        }

        if (CurrentToken.Type == LangTokenType.RightParen)
        {
            Expect(LangTokenType.RightParen);
            if (firstToken.Value == "_")
            {
                return new CatchClauseHeader([], CatchBindingKind.Discard, null);
            }

            if (firstToken.Value.Contains("Exception", StringComparison.Ordinal) ||
                (firstToken.Value.Length > 0 && char.IsUpper(firstToken.Value[0])))
            {
                return new CatchClauseHeader(
                    [new CatchType(firstToken.Value, firstPosition)],
                    CatchBindingKind.Omitted,
                    null);
            }

            return new CatchClauseHeader(
                [],
                CatchBindingKind.Named,
                new LangId(firstToken.Value, position: firstPosition));
        }

        if (CurrentToken.Type == LangTokenType.Or)
        {
            var badToken = CurrentToken;
            throw CreateSyntaxError(
                CreateSourcePosition(badToken),
                badToken.Value,
                "语法错误：catch 联合捕获使用单个 |，不能使用 ||。");
        }

        throw CreateSyntaxError(
            CreateSourcePosition(CurrentToken),
            CurrentToken.Value,
            "语法错误：catch 头中出现意外的标记。");
    }

    private CatchClauseHeader ParseUnionCatchHeaderTail(List<CatchType> types)
    {
        CatchBindingKind kind = CatchBindingKind.Omitted;
        LangId? variable = null;

        while (true)
        {
            if (CurrentToken.Type == LangTokenType.Or)
            {
                var badToken = CurrentToken;
                throw CreateSyntaxError(
                    CreateSourcePosition(badToken),
                    badToken.Value,
                    "语法错误：catch 联合捕获使用单个 |，不能使用 ||。");
            }

            if (CurrentToken.Type == LangTokenType.Where)
            {
                var whereToken = CurrentToken;
                throw CreateSyntaxError(
                    CreateSourcePosition(whereToken),
                    whereToken.Value,
                    "语法错误：catch 头缺少右括号 )。");
            }

            if (CurrentToken.Type == LangTokenType.RightParen)
            {
                Expect(LangTokenType.RightParen);
                return new CatchClauseHeader(types, kind, variable);
            }

            if (CurrentToken.Type != LangTokenType.Pipe)
            {
                var unexpected = CurrentToken;
                throw CreateSyntaxError(
                    CreateSourcePosition(unexpected),
                    unexpected.Value,
                    unexpected.Type == LangTokenType.EndOfFile
                        ? "语法错误：catch 头缺少右括号 )。"
                        : "语法错误：catch 联合类型列表中出现意外的标记。");
            }

            var pipeToken = CurrentToken;
            Expect(LangTokenType.Pipe);

            if (CurrentToken.Type == LangTokenType.RightParen)
            {
                throw CreateSyntaxError(
                    CreateSourcePosition(pipeToken),
                    pipeToken.Value,
                    "语法错误：catch 联合类型在 | 后缺少类型。");
            }

            if (CurrentToken.Type is LangTokenType.Pipe or LangTokenType.Or)
            {
                var badToken = CurrentToken;
                throw CreateSyntaxError(
                    CreateSourcePosition(badToken),
                    badToken.Value,
                    badToken.Type == LangTokenType.Or
                        ? "语法错误：catch 联合捕获使用单个 |，不能使用 ||。"
                        : "语法错误：catch 联合类型中出现重复的 |。");
            }

            if (CurrentToken.Type != LangTokenType.Identifier)
            {
                var badToken = CurrentToken;
                throw CreateSyntaxError(
                    CreateSourcePosition(badToken),
                    badToken.Value,
                    "语法错误：catch 联合类型在 | 后需要类型标识符。");
            }

            var typeToken = CurrentToken;
            var typePosition = CreateSourcePosition(typeToken);
            CurrentIndex++;

            if (typeToken.Value == "_")
            {
                if (CurrentToken.Type == LangTokenType.RightParen)
                {
                    Expect(LangTokenType.RightParen);
                    kind = CatchBindingKind.Discard;
                    variable = null;
                    return new CatchClauseHeader(types, kind, variable);
                }

                throw CreateSyntaxError(
                    typePosition,
                    typeToken.Value,
                    "语法错误：弃元 _ 不能作为联合捕获中的类型。");
            }

            if (CurrentToken.Type == LangTokenType.Identifier)
            {
                var variableToken = CurrentToken;
                var variablePosition = CreateSourcePosition(variableToken);
                CurrentIndex++;

                if (CurrentToken.Type == LangTokenType.Pipe)
                {
                    throw CreateSyntaxError(
                        CreateSourcePosition(CurrentToken),
                        CurrentToken.Value,
                        "语法错误：联合捕获只能在整个类型列表末尾写一个变量，不能为每项分别写变量。");
                }

                if (CurrentToken.Type != LangTokenType.RightParen)
                {
                    throw CreateSyntaxError(
                        CreateSourcePosition(CurrentToken),
                        CurrentToken.Value,
                        "语法错误：catch 头中变量后只能跟 )。");
                }

                Expect(LangTokenType.RightParen);

                types.Add(new CatchType(typeToken.Value, typePosition));
                if (variableToken.Value == "_")
                {
                    kind = CatchBindingKind.Discard;
                    variable = null;
                }
                else
                {
                    kind = CatchBindingKind.Named;
                    variable = new LangId(variableToken.Value, position: variablePosition);
                }

                return new CatchClauseHeader(types, kind, variable);
            }

            types.Add(new CatchType(typeToken.Value, typePosition));
        }
    }

    private void RecoverToNextCatchClauseBoundary()
    {
        var braceDepth = 0;
        var parenDepth = 0;
        var bracketDepth = 0;

        while (CurrentToken.Type != LangTokenType.EndOfFile)
        {
            var type = CurrentToken.Type;
            if (braceDepth == 0 && parenDepth == 0 && bracketDepth == 0 &&
                type is LangTokenType.Catch or LangTokenType.Else or LangTokenType.Finally)
            {
                break;
            }

            switch (type)
            {
                case LangTokenType.LeftBrace:
                    braceDepth++;
                    break;
                case LangTokenType.RightBrace:
                    if (braceDepth == 0)
                    {
                        return;
                    }

                    braceDepth--;
                    break;
                case LangTokenType.LeftParen:
                    parenDepth++;
                    break;
                case LangTokenType.RightParen:
                    if (parenDepth > 0)
                        parenDepth--;
                    break;
                case LangTokenType.LeftBracket:
                    bracketDepth++;
                    break;
                case LangTokenType.RightBracket:
                    if (bracketDepth > 0)
                        bracketDepth--;
                    break;
            }

            CurrentIndex++;
        }
    }

    /// <summary>
    /// 跳过泛型类型注解，返回泛型结束后的token索引偏移量
    /// 例如：对于 "List&lt;T>"，从 &lt; 开始跳过，返回 > 后的token位置
    /// 支持嵌套泛型：List&lt;List&lt;int>>
    /// </summary>
    /// <param name="startOffset">起始偏移量（相对于当前位置）</param>
    /// <returns>泛型结束后的token索引偏移量</returns>

    private int SkipGenericTypeAnnotation(int startOffset)
    {
        var offset = startOffset;
        var depth = 0;
        var started = false;

        while (offset < 100) // 防止无限循环
        {
            var token = Peek(offset);

            if (token.Type == LangTokenType.EndOfFile)
            {
                break;
            }

            if (token.Type == LangTokenType.LessThan)
            {
                depth++;
                started = true;
            }
            else if (token.Type == LangTokenType.GreaterThan)
            {
                depth--;
                if (depth == 0 && started)
                {
                    // 找到匹配的右尖括号，返回下一个位置
                    return offset + 1;
                }
            }

            offset++;
        }

        // 如果没找到匹配的右尖括号，返回当前偏移量
        return offset;
    }

}
