using Old8Lang.AST.Expression.Intermediates;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private static bool MatchNeedsAwait(MatchExpression match)
    {
        if (ContainsAwait(match.MatchValue)) return true;
        foreach (var matchCase in match.Cases)
        {
            if (ContainsAwait(matchCase.Pattern) ||
                ContainsAwait(matchCase.GuardCondition) ||
                ContainsAwait(matchCase.ResultExpression))
            {
                return true;
            }

            if (matchCase.TuplePattern is not null &&
                matchCase.TuplePattern.Elements.Any(element => ContainsAwait(element.Value)))
            {
                return true;
            }

            if (matchCase.RangePattern is not null &&
                (ContainsAwait(matchCase.RangePattern.Start) || ContainsAwait(matchCase.RangePattern.End)))
            {
                return true;
            }
        }

        return false;
    }
}
