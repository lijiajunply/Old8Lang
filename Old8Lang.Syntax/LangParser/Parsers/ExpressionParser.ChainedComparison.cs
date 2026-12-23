using Old8Lang.AST.Expression;
using Old8Lang.LangParser;
using Old8Lang.LangParser.Core;

namespace Old8Lang.LangParser.Parsers;

public partial class ExpressionParser
{
    private static bool IsComparisonOperatorToken(LangTokenType type) => type is
        LangTokenType.In or LangTokenType.Is or LangTokenType.IsNot or LangTokenType.LessThanEquals or
        LangTokenType.GreaterThanEquals or LangTokenType.Equals or LangTokenType.NotEquals or
        LangTokenType.LessThan or LangTokenType.GreaterThan;

    private static bool IsOrderedComparisonOperator(LangTokenType type) => type is
        LangTokenType.LessThan or LangTokenType.LessThanEquals or
        LangTokenType.GreaterThan or LangTokenType.GreaterThanEquals;

    private static bool IsSameDirection(LangTokenType first, LangTokenType second) =>
        (first is LangTokenType.LessThan or LangTokenType.LessThanEquals) ==
        (second is LangTokenType.LessThan or LangTokenType.LessThanEquals);

    private static string OperatorText(LangTokenType type) => type switch
    {
        LangTokenType.LessThan => "<",
        LangTokenType.LessThanEquals => "<=",
        LangTokenType.GreaterThan => ">",
        LangTokenType.GreaterThanEquals => ">=",
        LangTokenType.Equals => "==",
        LangTokenType.NotEquals => "!=",
        LangTokenType.In => "in",
        LangTokenType.Is => "is",
        LangTokenType.IsNot => "is not",
        _ => type.ToString()
    };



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


}
