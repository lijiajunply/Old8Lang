using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Syntax;

namespace Old8Lang.Semantic;

internal sealed partial class StaticSemanticAnalyzer
{
    /// <summary>在后置条件区间环境中对返回表达式做区间抽象（参数范围、字面量与算术/比较/逻辑）。</summary>
    private static ContractAbstractValue EvaluateContractReturnExpression(LangExpression? expression,
        ContractRangeEnvironment environment, IReadOnlyDictionary<string, ContractScalar?>? locals = null)
    {
        switch (expression)
        {
            case null:
                return ContractAbstractValue.Unknown;
            case ScalarLiteralExpression { Kind: LiteralKind.Int, LiteralValue: int intValue }:
                return ContractAbstractValue.FromInt(intValue);
            case ScalarLiteralExpression { Kind: LiteralKind.Bool, LiteralValue: bool boolValue }:
                return ContractAbstractValue.FromBool(boolValue);
            // 已重新赋值或可能被闭包写回的名字不再沿用形参入口区间。
            case LangId id when locals is not null && locals.TryGetValue(id.IdName, out var local):
                return local is { } known ? FromContractScalar(known) : ContractAbstractValue.Unknown;
            case LangId id when environment.ParameterIndices.TryGetValue(id.IdName, out var index):
                return environment.Lookup(index);
            case Operation { Left: null, Opera: LangTokenType.Minus } unary:
            {
                var value = EvaluateContractReturnExpression(unary.Right, environment, locals);
                if (value.Kind != ContractAbstractKind.IntRange || value.Low == long.MinValue ||
                    value.High == long.MaxValue)
                    return ContractAbstractValue.Unknown;
                return new ContractAbstractValue(ContractAbstractKind.IntRange, -value.High, -value.Low);
            }
            case Operation { Left: null, Opera: LangTokenType.Not or LangTokenType.Exclamation } unary:
            {
                var value = EvaluateContractReturnExpression(unary.Right, environment, locals);
                return value.Kind == ContractAbstractKind.BoolValue
                    ? ContractAbstractValue.FromBool(!value.BoolValue)
                    : ContractAbstractValue.Unknown;
            }
            case Operation { Left: not null, Right: not null, Opera: LangTokenType.And or LangTokenType.Or } logical:
            {
                var left = EvaluateContractReturnExpression(logical.Left, environment, locals);
                if (left.Kind != ContractAbstractKind.BoolValue)
                    return ContractAbstractValue.Unknown;
                if (logical.Opera == LangTokenType.And && !left.BoolValue)
                    return ContractAbstractValue.FromBool(false);
                if (logical.Opera == LangTokenType.Or && left.BoolValue)
                    return ContractAbstractValue.FromBool(true);
                var right = EvaluateContractReturnExpression(logical.Right, environment, locals);
                return right.Kind == ContractAbstractKind.BoolValue
                    ? ContractAbstractValue.FromBool(right.BoolValue)
                    : ContractAbstractValue.Unknown;
            }
            case Operation { Left: not null, Right: not null } comparison when IsComparisonOperator(comparison.Opera):
            {
                var left = EvaluateContractReturnExpression(comparison.Left, environment, locals);
                var right = EvaluateContractReturnExpression(comparison.Right, environment, locals);
                if (left.Failure is not null || right.Failure is not null ||
                    left.Kind == ContractAbstractKind.Unknown || right.Kind == ContractAbstractKind.Unknown ||
                    left.Kind != right.Kind)
                    return ContractAbstractValue.Unknown;
                if (left.Kind == ContractAbstractKind.BoolValue)
                {
                    if (comparison.Opera is not (LangTokenType.Equals or LangTokenType.NotEquals))
                        return ContractAbstractValue.Unknown;
                    var equal = left.BoolValue == right.BoolValue;
                    return ContractAbstractValue.FromBool(
                        comparison.Opera == LangTokenType.Equals ? equal : !equal);
                }

                return EvaluateIntComparison(ToContractComparisonOperator(comparison.Opera),
                    left.Low, left.High, right.Low, right.High);
            }
            case Operation
            {
                Left: not null,
                Right: not null,
                Opera: LangTokenType.Plus or LangTokenType.Minus or LangTokenType.Star
            } arithmetic:
            {
                var left = EvaluateContractReturnExpression(arithmetic.Left, environment, locals);
                var right = EvaluateContractReturnExpression(arithmetic.Right, environment, locals);
                if (left.Kind != ContractAbstractKind.IntRange || right.Kind != ContractAbstractKind.IntRange)
                    return ContractAbstractValue.Unknown;
                try
                {
                    checked
                    {
                        long low;
                        long high;
                        if (arithmetic.Opera == LangTokenType.Plus)
                        {
                            low = left.Low + right.Low;
                            high = left.High + right.High;
                        }
                        else if (arithmetic.Opera == LangTokenType.Minus)
                        {
                            low = left.Low - right.High;
                            high = left.High - right.Low;
                        }
                        else
                        {
                            var products = new[]
                            {
                                left.Low * right.Low, left.Low * right.High,
                                left.High * right.Low, left.High * right.High
                            };
                            low = products.Min();
                            high = products.Max();
                        }

                        if (low < int.MinValue || high > int.MaxValue)
                            return ContractAbstractValue.Unknown;
                        return new ContractAbstractValue(ContractAbstractKind.IntRange, low, high);
                    }
                }
                catch (OverflowException)
                {
                    return ContractAbstractValue.Unknown;
                }
            }
            default:
                return ContractAbstractValue.Unknown;
        }
    }

    private static bool IsComparisonOperator(LangTokenType op) =>
        op is LangTokenType.Equals or LangTokenType.NotEquals or LangTokenType.LessThan
            or LangTokenType.LessThanEquals or LangTokenType.GreaterThan or LangTokenType.GreaterThanEquals;

    private static ContractComparisonOperator ToContractComparisonOperator(LangTokenType op) => op switch
    {
        LangTokenType.Equals => ContractComparisonOperator.Equal,
        LangTokenType.NotEquals => ContractComparisonOperator.NotEqual,
        LangTokenType.LessThan => ContractComparisonOperator.Less,
        LangTokenType.LessThanEquals => ContractComparisonOperator.LessEqual,
        LangTokenType.GreaterThan => ContractComparisonOperator.Greater,
        _ => ContractComparisonOperator.GreaterEqual
    };
}
