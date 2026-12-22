using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Syntax;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// 语句解析器 - 简单语句
/// </summary>
public partial class StatementParser
{
    public ReturnStatement ParseReturnStatement()
    {
        var returnToken = CurrentToken;
        var position = new SourcePosition(returnToken.Line, returnToken.Column, tokenValue: returnToken.Value);
        Expect(LangTokenType.Return);

        // 检查是否有返回值表达式
        // 如果下一个 token 是语句结束符（右大括号、换行符等），则没有返回值
        if (CurrentToken.Type == LangTokenType.RightBrace ||
            CurrentToken.Type == LangTokenType.EndOfFile ||
            CurrentIndex >= Tokens.Count)
        {
            // void 返回，使用 VoidLangValue
            return new ReturnStatement(new ScalarLiteralExpression(LiteralSyntax.Void(position)), position);
        }

        var expression = _expressionParser.ParseExpression();
        return new ReturnStatement(ScalarLiteralExpression.RewriteBareVoidBody(expression, position), position);
    }


    public BreakStatement ParseBreakStatement()
    {
        var breakToken = CurrentToken;
        var position = new SourcePosition(breakToken.Line, breakToken.Column, tokenValue: breakToken.Value);
        Expect(LangTokenType.Break);

        // break 必须在词法上位于循环体内（函数 / Lambda 体是边界），三模式统一在解析期拒绝
        if (Context.LoopDepth == 0)
        {
            throw new SyntaxError(position, "break 语句只能在循环内部使用");
        }

        return new BreakStatement(position);
    }


    public ContinueStatement ParseContinueStatement()
    {
        var continueToken = CurrentToken;
        var position = new SourcePosition(continueToken.Line, continueToken.Column, tokenValue: continueToken.Value);
        Expect(LangTokenType.Continue);

        // continue 与 break 同规则：必须位于循环体内
        if (Context.LoopDepth == 0)
        {
            throw new SyntaxError(position, "continue 语句只能在循环内部使用");
        }

        return new ContinueStatement(position);
    }

    /// <summary>
    /// 解析yield语句：yield expression
    /// </summary>

    public YieldStatement ParseYieldStatement()
    {
        var yieldToken = CurrentToken;
        var position = new SourcePosition(yieldToken.Line, yieldToken.Column, tokenValue: yieldToken.Value);
        if (Context.IsInsideCatchFilter)
        {
            throw CreateSyntaxError(
                position,
                yieldToken.Value,
                "语法错误：catch 过滤条件内不支持直接 yield。");
        }

        Expect(LangTokenType.Yield);

        // 解析yield表达式
        var expression = _expressionParser.ParseExpression();
        return new YieldStatement(expression, position);
    }


    public ThrowStatement ParseThrowStatement()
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

        if (!CanStartThrowOperand(CurrentToken))
        {
            if (Context.CatchDepth == 0)
            {
                throw CreateSyntaxError(
                    position,
                    throwToken.Value,
                    "语法错误：裸 throw 只能在 catch 处理体内使用，当前没有可重抛的异常。");
            }

            return new ThrowStatement(null, position);
        }

        var expression = _expressionParser.ParseExpression();
        LangExpression? causeExpression = null;
        var fromPosition = default(SourcePosition);

        if (CurrentToken.Type == LangTokenType.From)
        {
            var fromToken = CurrentToken;
            fromPosition = CreateSourcePosition(fromToken);
            Expect(LangTokenType.From);

            if (!CanStartThrowOperand(CurrentToken) || CurrentToken.Type == LangTokenType.From)
            {
                throw CreateSyntaxError(
                    fromPosition,
                    fromToken.Value,
                    "语法错误：throw 的 from 后缺少原因表达式。");
            }

            causeExpression = _expressionParser.ParseExpression();

            if (CurrentToken.Type == LangTokenType.From)
            {
                var duplicateToken = CurrentToken;
                throw CreateSyntaxError(
                    CreateSourcePosition(duplicateToken),
                    duplicateToken.Value,
                    "语法错误：throw 只能指定一次 from 原因。");
            }
        }

        return new ThrowStatement(expression, causeExpression, fromPosition, position);
    }

    internal static bool CanStartThrowOperand(LangToken token) => token.Type switch
    {
        LangTokenType.Identifier or LangTokenType.Number or LangTokenType.String or LangTokenType.Char
            or LangTokenType.Dollar or LangTokenType.True or LangTokenType.False or LangTokenType.Null
            or LangTokenType.This or LangTokenType.Super or LangTokenType.LeftParen
            or LangTokenType.LeftBracket or LangTokenType.LeftBrace or LangTokenType.Minus
            or LangTokenType.Exclamation or LangTokenType.Not or LangTokenType.PlusPlus
            or LangTokenType.MinusMinus or LangTokenType.Match or LangTokenType.Switch
            or LangTokenType.If or LangTokenType.Async or LangTokenType.Await
            or LangTokenType.Func or LangTokenType.Class => true,
        _ => false
    };

    // lrBlock = "(" statement ")" ;

    public OldStatement ParseLrBlock()
    {
        Expect(LangTokenType.LeftParen);
        var statement = ParseStatement();
        Expect(LangTokenType.RightParen);
        return statement;
    }

    // declaration = identifier ":" type "<-" expression | identifier "<-" expression | memberAccess ":" type "<-" expression | memberAccess "<-" expression ;

    public OldStatement ParseIdentifierLeftParen()
    {
        // 先保存当前位置
        var savedIndex = CurrentIndex;

        // 检查是否是函数定义：
        // 1. 只有当标识符前面没有赋值符号时，才可能是函数定义
        // 2. 如果前面有赋值符号（<-），则是函数调用
        // 3. 只有当标识符后面跟着左括号，并且接下来有箭头或左大括号时，才是函数定义
        // 已确定是调用时在试探范围之外直接解析，参数错误不会被吞掉后重复解析。
        var isAfterAssignment = savedIndex > 0 && Tokens[savedIndex - 1].Type == LangTokenType.Assignment;
        if (isAfterAssignment)
        {
            return ParseFuncRunStatement();
        }

        // 右括号后不是箭头或左大括号时不可能构成声明，直接按调用解析，
        // 避免用异常回退探查合法调用。
        if (!CouldBeFunctionDeclaration(savedIndex))
        {
            return ParseFuncRunStatement();
        }

        // 声明期的形参错误（重复形参名、params 位置）不能被下面的回退吞掉，
        // 因此真正的函数声明解析放在推测范围之外执行。
        var isFuncDeclaration = false;

        try
        {
            // 解析标识符和左括号
            _functionParser.ParseIdentifier();
            Expect(LangTokenType.LeftParen);
            _functionParser.ParseIdList();
            Expect(LangTokenType.RightParen);

            // 检查是否是函数定义：
            // - 箭头函数：标识符( params ) -> block
            // - 常规函数：标识符( params ) block（block必须是左大括号开始）
            isFuncDeclaration = CurrentToken.Type is LangTokenType.Arrow or LangTokenType.LeftBrace
                || (CurrentToken.Type == LangTokenType.Colon && IsColonFunctionDeclaration(savedIndex));

            CurrentIndex = savedIndex;
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 解析失败，回滚，尝试解析为函数调用
            CurrentIndex = savedIndex;
        }

        if (isFuncDeclaration)
        {
            // 回滚到函数开始位置，完整解析函数定义
            return _functionParser.ParseFuncDeclaration();
        }

        // 函数调用
        return ParseFuncRunStatement();
    }


    public FuncRunStatement ParseFuncRunStatement()
    {
        var funcName = CurrentToken.Value;
        var position = new SourcePosition(CurrentToken.Line, CurrentToken.Column, tokenValue: CurrentToken.Value);
        Expect(LangTokenType.Identifier);
        Expect(LangTokenType.LeftParen);
        _functionParser.ParseArgList(out var positionalArgs, out var namedArgs);
        Expect(LangTokenType.RightParen);

        // 创建初始的函数调用表达式
        LangExpression expr = new CallExpression(new LangId(funcName), positionalArgs, namedArgs);
        if (_expressionParser.IsObjectInitializerStart())
            ((CallExpression)expr).Initializers = _expressionParser.ParseObjectInitializerMembers();

        // 处理链式调用：spawn(worker).Start() 或 func().method().property
        expr = _expressionParser.ParseDotExpr(expr);

        return new FuncRunStatement(expr, position);
    }

    /// <summary>
    /// 判断标识符后的括号参数列表结束时是否紧跟箭头或左大括号。
    /// 括号不配对时返回 true，交回原有推断路径处理错误。
    /// </summary>
    private bool CouldBeFunctionDeclaration(int identifierIndex) =>
        !TryGetTokenAfterCall(identifierIndex, out var nextType) ||
        nextType is LangTokenType.Arrow or LangTokenType.LeftBrace ||
        (nextType == LangTokenType.Colon && IsColonFunctionDeclaration(identifierIndex));

    private bool IsColonFunctionDeclaration(int identifierIndex)
    {
        if (!TryGetTokenAfterCall(identifierIndex, out var nextType) || nextType != LangTokenType.Colon)
            return false;
        var depth = 0;
        for (var i = identifierIndex + 1; i < Tokens.Count; i++)
        {
            var type = Tokens[i].Type;
            if (type == LangTokenType.LeftParen)
            {
                depth++;
            }
            else if (type == LangTokenType.RightParen)
            {
                depth--;
                if (depth == 0)
                {
                    i++;
                    continue;
                }
            }
            if (depth != 0) continue;
            var tokenType = Tokens[i].Type;
            if (tokenType == LangTokenType.Assignment) return false;
            if (tokenType is LangTokenType.LeftBrace or LangTokenType.Arrow or LangTokenType.Where
                or LangTokenType.RightBrace or LangTokenType.Semicolon) return true;
            if (tokenType == LangTokenType.EndOfFile) return false;
        }
        return false;
    }

    /// <summary>
    /// 找到标识符后第一个参数列表的配对右括号，并返回其后的第一个 Token 类型；
    /// 括号不配对时返回 false。
    /// </summary>
    private bool TryGetTokenAfterCall(int identifierIndex, out LangTokenType nextType)
    {
        var depth = 0;
        for (var i = identifierIndex + 1; i < Tokens.Count; i++)
        {
            var type = Tokens[i].Type;
            if (type == LangTokenType.LeftParen)
            {
                depth++;
            }
            else if (type == LangTokenType.RightParen)
            {
                depth--;
                if (depth == 0)
                {
                    nextType = i + 1 < Tokens.Count ? Tokens[i + 1].Type : LangTokenType.EndOfFile;
                    return true;
                }
            }
        }

        nextType = LangTokenType.EndOfFile;
        return false;
    }
}
