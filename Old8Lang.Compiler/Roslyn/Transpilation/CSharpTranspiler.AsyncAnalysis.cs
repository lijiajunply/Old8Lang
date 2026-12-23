using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private static bool ContainsAwait(LangExpression? expression)
    {
        return expression switch
        {
            null => false,
            AwaitExpression => true,
            SpreadElementExpression spread => ContainsAwait(spread.Expression),
            ListLiteralExpression list => list.Elements.Any(ContainsAwait),
            ArrayLiteralExpression array => array.Elements.Any(ContainsAwait),
            TupleLiteralExpression tuple => tuple.Elements.Any(ContainsAwait),
            DictionaryLiteralExpression dictionary => dictionary.Items.Any(item => item switch
            {
                DictionaryKeyValueItem pair => ContainsAwait(pair.Key) || ContainsAwait(pair.Value),
                DictionarySpreadItem spread => ContainsAwait(spread.Source),
                _ => false
            }),
            DictionaryComprehensionExpression comprehension =>
                ContainsAwait(comprehension.Key) || ContainsAwait(comprehension.Value) ||
                comprehension.Clauses.Any(clause => ContainsAwait(clause.Iterable) || ContainsAwait(clause.Condition)),
            ChainedComparisonExpression chain => chain.Operands.Any(ContainsAwait),
            Operation operation => ContainsAwait(operation.Left) || ContainsAwait(operation.Right),
            CallExpression call => call.Arguments.Any(ContainsAwait) ||
                                   call.NamedArguments.Any(named => ContainsAwait(named.Value)),
            FunctionCallExpression call => ContainsAwait(call.FunctionExpression) ||
                                           call.Arguments.Any(ContainsAwait) ||
                                           call.NamedArguments.Any(named => ContainsAwait(named.Value)),
            Instance instance => instance.Ids.Any(ContainsAwait) ||
                                 instance.NamedArgs.Any(named => ContainsAwait(named.Value)),
            TernaryExpression ternary => ContainsAwait(ternary.Condition) ||
                                         ContainsAwait(ternary.TrueExpression) ||
                                         ContainsAwait(ternary.FalseExpression),
            MatchExpression match => ContainsAwait(match.MatchValue) ||
                                     match.Cases.Any(matchCase =>
                                         ContainsAwait(matchCase.Pattern) ||
                                         ContainsAwait(matchCase.GuardCondition) ||
                                         ContainsAwait(matchCase.ResultExpression) ||
                                         (matchCase.TuplePattern?.Elements.Any(element =>
                                             ContainsAwait(element.Value)) ?? false) ||
                                         ContainsAwait(matchCase.RangePattern?.Start) ||
                                         ContainsAwait(matchCase.RangePattern?.End)),
            ThrowExpression throwExpression => ContainsAwait(throwExpression.Expression) ||
                                               ContainsAwait(throwExpression.CauseExpression),
            GenericInstanceExpression generic => generic.CallArguments?.Any(ContainsAwait) ?? false,
            WithExpression with => ContainsAwait(with.Target) ||
                                   with.Updates.Any(update => ContainsAwait(update.Value)),
            PostfixUpdateExpression => false,
            _ => false
        };
    }

}
