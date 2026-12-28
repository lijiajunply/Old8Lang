using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Error;

namespace Old8Lang.LangParser.Parsers;

public partial class FunctionParser
{
    /// <summary>
    /// 解析参数列表（函数调用），支持命名参数
    /// </summary>
    /// <param name="positionalArgs">输出的位置参数列表</param>
    /// <param name="namedArgs">输出的命名参数列表</param>
    public void ParseArgList(out List<LangExpression> positionalArgs, out List<NamedArgument> namedArgs) =>
        ParseArgList(out positionalArgs, out namedArgs, allowShorthand: true);

    private void ParseArgList(out List<LangExpression> positionalArgs, out List<NamedArgument> namedArgs,
        bool allowShorthand)
    {
        positionalArgs = [];
        namedArgs = [];

        if (CurrentToken.Type == LangTokenType.RightParen)
        {
            return;
        }

        var exprParser = expressionParserFactory();
        bool hasSeenNamedArg = false;
        bool hasSeenSpread = false;

        while (true)
        {
            var startPosition = new SourcePosition(CurrentToken.Line, CurrentToken.Column);

            if (CurrentToken.Type == LangTokenType.Ellipsis)
            {
                if (hasSeenSpread)
                    throw new SyntaxError(startPosition, "调用实参展开只允许一个末尾展开");
                if (hasSeenNamedArg)
                    throw new SyntaxError(startPosition, "命名参数之后不能再使用实参展开");
                Expect(LangTokenType.Ellipsis);
                var spreadExpr = exprParser.ParseExpression();
                positionalArgs.Add(new SpreadElementExpression(spreadExpr, startPosition));
                hasSeenSpread = true;
            }
            // 检查是否是命名参数：identifier: expression
            // 我们需要预读来判断是否是命名参数
            else if (CurrentToken.Type == LangTokenType.Identifier)
            {
                var savedIndex = CurrentIndex;
                var identifierName = CurrentToken.Value;
                CurrentIndex++; // 移到下一个 token

                // 检查下一个 token 是否是冒号
                if (CurrentToken.Type == LangTokenType.Colon)
                {
                    // 这是一个命名参数
                    hasSeenNamedArg = true;
                    Expect(LangTokenType.Colon);
                    var shorthand = allowShorthand &&
                        CurrentToken.Type is LangTokenType.Comma or LangTokenType.RightParen;
                    if (shorthand && identifierName == "_")
                        throw new SyntaxError(startPosition, "语法错误：弃元不能作为同名命名实参的值");
                    var valueExpr = shorthand
                        ? new LangId(identifierName, position: startPosition)
                        : exprParser.ParseExpression();
                    namedArgs.Add(new NamedArgument(identifierName, valueExpr, startPosition)
                    {
                        IsShorthand = shorthand
                    });
                }
                else
                {
                    // 不是命名参数，恢复位置并按普通表达式解析
                    CurrentIndex = savedIndex;

                    // 如果之前已经出现过命名参数，现在又出现位置参数，报错
                    if (hasSeenNamedArg)
                    {
                        throw new SyntaxError(startPosition,
                            "位置参数必须出现在所有命名参数之前");
                    }
                    if (hasSeenSpread)
                    {
                        throw new SyntaxError(startPosition,
                            "调用实参展开后不能再跟位置参数");
                    }

                    var expr = exprParser.ParseExpression();
                    positionalArgs.Add(expr);
                }
            }
            else
            {
                // 不是标识符开头，按普通表达式解析
                if (hasSeenNamedArg)
                {
                    throw new SyntaxError(startPosition,
                        "位置参数必须出现在所有命名参数之前");
                }
                if (hasSeenSpread)
                {
                    throw new SyntaxError(startPosition,
                        "调用实参展开后不能再跟位置参数");
                }

                var expr = exprParser.ParseExpression();
                positionalArgs.Add(expr);
            }

            // 检查是否还有更多参数
            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
            }
            else
            {
                break;
            }
        }
    }

}
