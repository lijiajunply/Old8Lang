using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.LangParser.Core;
using Old8Lang.Syntax;

namespace Old8Lang.LangParser.Parsers;

public partial class ExpressionParser
{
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

                if (HasTopLevelSliceColon())
                {
                    // 解析切片语法
                    var start = ParseExpression();
                    LangExpression? end = null;
                    LangExpression? step = null;

                    if (CurrentToken.Type == LangTokenType.Colon)
                    {
                        Expect(LangTokenType.Colon);

                        // 检查是否有 end 参数
                        if (CurrentToken.Type is not LangTokenType.Colon and not LangTokenType.RightBracket)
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
                    (IsTupleAssignmentTargetGroup(CurrentIndex) || Peek().Type is LangTokenType.Switch or LangTokenType.Match))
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

    private bool HasTopLevelSliceColon()
    {
        var depth = 0;
        var pendingTernaries = 0;
        for (var index = CurrentIndex; index < Tokens.Count; index++)
        {
            var type = Tokens[index].Type;
            if (type == LangTokenType.EndOfFile || (depth == 0 && type == LangTokenType.RightBracket))
                return false;
            if (type is LangTokenType.LeftParen or LangTokenType.LeftBracket or LangTokenType.LeftBrace)
            {
                depth++;
            }
            else if (type == LangTokenType.QuestionLeftBracket)
            {
                // `flag?[0]:[1]` 中的 `?[` 是三元问号紧跟真分支数组字面量，
                // 既开启一层括号也占一个待配对的三元问号。
                if (depth == 0) pendingTernaries++;
                depth++;
            }
            else if (type is LangTokenType.RightParen or LangTokenType.RightBracket or LangTokenType.RightBrace)
            {
                if (depth > 0) depth--;
            }
            else if (depth == 0 && type == LangTokenType.Question)
            {
                pendingTernaries++;
            }
            else if (depth == 0 && type == LangTokenType.Colon)
            {
                if (pendingTernaries == 0)
                    return true;
                pendingTernaries--;
            }
        }
        return false;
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
}
