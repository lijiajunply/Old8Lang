using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Semantic;

internal sealed partial class StaticSemanticAnalyzer
{
    private enum ContractAbstractKind
    {
        Unknown,
        IntRange,
        BoolValue
    }

    private readonly record struct ContractAbstractValue(
        ContractAbstractKind Kind,
        long Low = 0,
        long High = 0,
        bool BoolValue = false,
        string? Failure = null)
    {
        public static readonly ContractAbstractValue Unknown = new(ContractAbstractKind.Unknown);
        public static ContractAbstractValue FromInt(long value) => new(ContractAbstractKind.IntRange, value, value);
        public static ContractAbstractValue FromBool(bool value) => new(ContractAbstractKind.BoolValue, BoolValue: value);
        public static ContractAbstractValue Fail(string message) => new(ContractAbstractKind.Unknown, Failure: message);
    }

    private sealed class ContractRangeEnvironment
    {
        public Dictionary<int, long> Low { get; } = new();
        public Dictionary<int, long> High { get; } = new();
        public Dictionary<int, bool> BoolValues { get; } = new();
        public Dictionary<string, int> ParameterIndices { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, ContractScalarKind> ParameterKinds { get; } = new(StringComparer.Ordinal);
        public ContractAbstractValue ResultValue { get; set; } = ContractAbstractValue.Unknown;
        public bool Unsatisfiable { get; set; }

        public ContractRangeEnvironment(BoundFunctionContract contract)
        {
            foreach (var parameter in contract.Parameters)
            {
                ParameterIndices[parameter.Name] = parameter.Index;
                ParameterKinds[parameter.Name] = parameter.Kind;
                if (parameter.Kind == ContractScalarKind.Int)
                {
                    Low[parameter.Index] = int.MinValue;
                    High[parameter.Index] = int.MaxValue;
                }
            }
        }

        public ContractAbstractValue Lookup(int index)
        {
            if (BoolValues.TryGetValue(index, out var boolValue))
                return ContractAbstractValue.FromBool(boolValue);
            if (Low.TryGetValue(index, out var low) && High.TryGetValue(index, out var high))
                return new ContractAbstractValue(ContractAbstractKind.IntRange, low, high);
            return ContractAbstractValue.Unknown;
        }
    }

    private void CheckContractFunctionPostconditionWithRanges(FunctionSyntax syntax,
        BoundFunctionContract contract,
        IReadOnlyList<ContractReturnCandidate>? returns)
    {
        var environment = BuildContractRangeEnvironment(contract);
        if (environment.Unsatisfiable)
            return;

        var abstractReturns = new List<(ContractAbstractValue Value, SourcePosition Position)>();
        if (returns is { Count: > 0 })
        {
            foreach (var candidate in returns)
            {
                var value = candidate.Value is { } scalar
                    ? FromContractScalar(scalar)
                    : EvaluateContractReturnExpression(candidate.Expression, environment, candidate.Locals);
                abstractReturns.Add((value, candidate.Position));
            }
        }

        var allReturnsKnown = abstractReturns.Count > 0 &&
                              abstractReturns.All(item => item.Value.Failure is null &&
                                                          item.Value.Kind != ContractAbstractKind.Unknown);
        foreach (var clause in contract.EnsuresClauses)
        {
            ContractAbstractValue evaluation;
            SourcePosition failurePosition = clause.Position;
            if (allReturnsKnown)
            {
                var allViolate = true;
                evaluation = ContractAbstractValue.Unknown;
                foreach (var (returnValue, returnPosition) in abstractReturns)
                {
                    environment.ResultValue = returnValue;
                    var current = EvaluateContractAbstract(clause.Predicate, environment);
                    var violates = current.Failure is not null ||
                                   (current.Kind == ContractAbstractKind.BoolValue && !current.BoolValue);
                    if (!violates)
                    {
                        allViolate = false;
                        break;
                    }

                    evaluation = current;
                    failurePosition = returnPosition;
                }

                if (!allViolate)
                    continue;
            }
            else
            {
                environment.ResultValue = ContractAbstractValue.Unknown;
                evaluation = EvaluateContractAbstract(clause.Predicate, environment);
                if (returns is { Count: > 0 })
                    failurePosition = returns[0].Position;
                else if (syntax.Body.Position.Line > 0)
                    failurePosition = syntax.Body.Position;
            }

            var definitelyFalse = evaluation.Failure is not null ||
                                  (evaluation.Kind == ContractAbstractKind.BoolValue &&
                                   !evaluation.BoolValue);
            if (!definitelyFalse)
                continue;

            var reason = evaluation.Failure is null ? "" : $"（{evaluation.Failure}）";
            Report(StaticDiagnosticCodes.ContractPostconditionViolation,
                $"函数 '{contract.FunctionName}' 确定违反第 {clause.OverallIndex} 条 ensures 后置条件：{clause.Text}{reason}",
                failurePosition,
                "contract",
                related: [MakeContractRelated(clause.Position, $"ensures 子句位置（第 {clause.KindIndex} 条）")]);
        }
    }

    private static ContractAbstractValue FromContractScalar(ContractScalar scalar) =>
        scalar.Kind == ContractScalarKind.Bool
            ? ContractAbstractValue.FromBool(scalar.BoolValue)
            : ContractAbstractValue.FromInt(scalar.IntValue);

    private static ContractRangeEnvironment BuildContractRangeEnvironment(BoundFunctionContract contract)
    {
        var environment = new ContractRangeEnvironment(contract);
        foreach (var clause in contract.RequiresClauses)
        {
            ApplyRequiresConstraint(clause.Predicate, environment);
            if (environment.Unsatisfiable)
                break;
        }

        return environment;
    }

    private static void ApplyRequiresConstraint(ContractPredicate predicate, ContractRangeEnvironment environment)
    {
        switch (predicate)
        {
            case ContractAndPredicate and:
                ApplyRequiresConstraint(and.Left, environment);
                ApplyRequiresConstraint(and.Right, environment);
                break;

            case ContractNotPredicate not:
                ApplyNegatedRequiresConstraint(not.Operand, environment);
                break;

            case ContractComparisonPredicate comparison:
                ApplyComparisonConstraint(comparison, environment);
                break;
        }
    }

    private static void ApplyNegatedRequiresConstraint(ContractPredicate predicate, ContractRangeEnvironment environment)
    {
        switch (predicate)
        {
            case ContractComparisonPredicate comparison:
            {
                var inverted = comparison.Operator switch
                {
                    ContractComparisonOperator.Equal => ContractComparisonOperator.NotEqual,
                    ContractComparisonOperator.NotEqual => ContractComparisonOperator.Equal,
                    ContractComparisonOperator.Less => ContractComparisonOperator.GreaterEqual,
                    ContractComparisonOperator.LessEqual => ContractComparisonOperator.Greater,
                    ContractComparisonOperator.Greater => ContractComparisonOperator.LessEqual,
                    ContractComparisonOperator.GreaterEqual => ContractComparisonOperator.Less,
                    _ => comparison.Operator
                };
                ApplyComparisonConstraint(comparison with { Operator = inverted }, environment);
                break;
            }
            case ContractNotPredicate nested:
                ApplyRequiresConstraint(nested.Operand, environment);
                break;
        }
    }

    private static void ApplyComparisonConstraint(ContractComparisonPredicate comparison,
        ContractRangeEnvironment environment)
    {
        if (comparison.Left is not ContractParameterPredicate parameter)
        {
            if (comparison.Right is ContractParameterPredicate reversedParameter)
            {
                var reversedOperator = ReverseComparison(comparison.Operator);
                ApplyComparisonConstraint(comparison with
                {
                    Left = reversedParameter,
                    Right = comparison.Left,
                    Operator = reversedOperator
                }, environment);
            }

            return;
        }

        var rightValue = EvaluateContractAbstract(comparison.Right, environment);
        if (rightValue.Failure is not null || rightValue.Kind == ContractAbstractKind.Unknown)
            return;

        if (parameter.ScalarKind == ContractScalarKind.Bool)
        {
            if (rightValue.Kind != ContractAbstractKind.BoolValue)
                return;
            if (comparison.Operator is ContractComparisonOperator.Equal or ContractComparisonOperator.NotEqual)
            {
                var value = comparison.Operator == ContractComparisonOperator.Equal
                    ? rightValue.BoolValue
                    : !rightValue.BoolValue;
                environment.BoolValues[parameter.ParameterIndex] = value;
            }

            return;
        }

        if (rightValue.Kind != ContractAbstractKind.IntRange)
            return;
        if (!environment.Low.TryGetValue(parameter.ParameterIndex, out var low) ||
            !environment.High.TryGetValue(parameter.ParameterIndex, out var high))
        {
            low = int.MinValue;
            high = int.MaxValue;
        }

        long newLow = low;
        long newHigh = high;
        switch (comparison.Operator)
        {
            case ContractComparisonOperator.Greater:
                if (rightValue.Low == long.MaxValue) { environment.Unsatisfiable = true; return; }
                newLow = Math.Max(newLow, rightValue.Low + 1);
                break;
            case ContractComparisonOperator.GreaterEqual:
                newLow = Math.Max(newLow, rightValue.Low);
                break;
            case ContractComparisonOperator.Less:
                if (rightValue.High == long.MinValue) { environment.Unsatisfiable = true; return; }
                newHigh = Math.Min(newHigh, rightValue.High - 1);
                break;
            case ContractComparisonOperator.LessEqual:
                newHigh = Math.Min(newHigh, rightValue.High);
                break;
            case ContractComparisonOperator.Equal:
                newLow = Math.Max(newLow, rightValue.Low);
                newHigh = Math.Min(newHigh, rightValue.High);
                break;
            case ContractComparisonOperator.NotEqual:
                if (rightValue.Low == rightValue.High)
                {
                    if (newLow == rightValue.Low) newLow++;
                    if (newHigh == rightValue.High) newHigh--;
                }
                break;
        }

        newLow = Math.Max(newLow, int.MinValue);
        newHigh = Math.Min(newHigh, int.MaxValue);
        if (newLow > newHigh)
        {
            environment.Unsatisfiable = true;
            return;
        }

        environment.Low[parameter.ParameterIndex] = newLow;
        environment.High[parameter.ParameterIndex] = newHigh;
    }

    private static ContractComparisonOperator ReverseComparison(ContractComparisonOperator op) => op switch
    {
        ContractComparisonOperator.Less => ContractComparisonOperator.Greater,
        ContractComparisonOperator.LessEqual => ContractComparisonOperator.GreaterEqual,
        ContractComparisonOperator.Greater => ContractComparisonOperator.Less,
        ContractComparisonOperator.GreaterEqual => ContractComparisonOperator.LessEqual,
        _ => op
    };

    private static ContractAbstractValue EvaluateContractAbstract(ContractPredicate predicate,
        ContractRangeEnvironment environment)
    {
        switch (predicate)
        {
            case ContractLiteralPredicate literal:
                return literal.Value.Kind == ContractScalarKind.Bool
                    ? ContractAbstractValue.FromBool(literal.Value.BoolValue)
                    : ContractAbstractValue.FromInt(literal.Value.IntValue);

            case ContractParameterPredicate parameter:
                return environment.Lookup(parameter.ParameterIndex);

            case ContractResultPredicate:
                return environment.ResultValue;

            case ContractArithmeticPredicate arithmetic:
                return EvaluateArithmeticAbstract(arithmetic, environment);

            case ContractNotPredicate not:
            {
                var operand = EvaluateContractAbstract(not.Operand, environment);
                if (operand.Failure is not null) return operand;
                if (operand.Kind != ContractAbstractKind.BoolValue) return ContractAbstractValue.Unknown;
                return ContractAbstractValue.FromBool(!operand.BoolValue);
            }

            case ContractAndPredicate and:
            {
                var left = EvaluateContractAbstract(and.Left, environment);
                if (left.Failure is not null) return left;
                if (left.Kind == ContractAbstractKind.BoolValue && !left.BoolValue)
                    return ContractAbstractValue.FromBool(false);
                var right = EvaluateContractAbstract(and.Right, environment);
                if (right.Failure is not null) return right;
                if (right.Kind == ContractAbstractKind.BoolValue && !right.BoolValue)
                    return ContractAbstractValue.FromBool(false);
                if (left.Kind == ContractAbstractKind.BoolValue && right.Kind == ContractAbstractKind.BoolValue)
                    return ContractAbstractValue.FromBool(true);
                return ContractAbstractValue.Unknown;
            }

            case ContractOrPredicate or:
            {
                var left = EvaluateContractAbstract(or.Left, environment);
                if (left.Failure is not null) return left;
                if (left.Kind == ContractAbstractKind.BoolValue && left.BoolValue)
                    return ContractAbstractValue.FromBool(true);
                var right = EvaluateContractAbstract(or.Right, environment);
                if (right.Failure is not null) return right;
                if (right.Kind == ContractAbstractKind.BoolValue && right.BoolValue)
                    return ContractAbstractValue.FromBool(true);
                if (left.Kind == ContractAbstractKind.BoolValue && right.Kind == ContractAbstractKind.BoolValue)
                    return ContractAbstractValue.FromBool(false);
                return ContractAbstractValue.Unknown;
            }

            case ContractComparisonPredicate comparison:
            {
                var left = EvaluateContractAbstract(comparison.Left, environment);
                if (left.Failure is not null) return left;
                var right = EvaluateContractAbstract(comparison.Right, environment);
                if (right.Failure is not null) return right;
                if (left.Kind == ContractAbstractKind.Unknown || right.Kind == ContractAbstractKind.Unknown)
                    return ContractAbstractValue.Unknown;
                if (left.Kind != right.Kind)
                    return ContractAbstractValue.Unknown;
                if (left.Kind == ContractAbstractKind.BoolValue)
                {
                    if (comparison.Operator is not (ContractComparisonOperator.Equal or ContractComparisonOperator.NotEqual))
                        return ContractAbstractValue.Unknown;
                    var equal = left.BoolValue == right.BoolValue;
                    return ContractAbstractValue.FromBool(
                        comparison.Operator == ContractComparisonOperator.Equal ? equal : !equal);
                }

                return EvaluateIntComparison(comparison.Operator, left.Low, left.High, right.Low, right.High);
            }

            default:
                return ContractAbstractValue.Unknown;
        }
    }

    private static ContractAbstractValue EvaluateArithmeticAbstract(ContractArithmeticPredicate arithmetic,
        ContractRangeEnvironment environment)
    {
        var left = EvaluateContractAbstract(arithmetic.Left, environment);
        if (left.Failure is not null || left.Kind != ContractAbstractKind.IntRange)
            return ContractAbstractValue.Unknown;

        long low;
        long high;
        try
        {
            if (arithmetic.Operator == ContractArithmeticOperator.Negate || arithmetic.Right is null)
            {
                checked
                {
                    low = -left.High;
                    high = -left.Low;
                }
            }
            else
            {
                var right = EvaluateContractAbstract(arithmetic.Right, environment);
                if (right.Failure is not null || right.Kind != ContractAbstractKind.IntRange)
                    return ContractAbstractValue.Unknown;
                switch (arithmetic.Operator)
                {
                    case ContractArithmeticOperator.Add:
                        checked
                        {
                            low = left.Low + right.Low;
                            high = left.High + right.High;
                        }
                        break;
                    case ContractArithmeticOperator.Subtract:
                        checked
                        {
                            low = left.Low - right.High;
                            high = left.High - right.Low;
                        }
                        break;
                    case ContractArithmeticOperator.Multiply:
                    {
                        var products = new[]
                        {
                            left.Low * right.Low, left.Low * right.High,
                            left.High * right.Low, left.High * right.High
                        };
                        low = products.Min();
                        high = products.Max();
                        break;
                    }
                    default:
                        return ContractAbstractValue.Unknown;
                }
            }
        }
        catch (OverflowException)
        {
            return ContractAbstractValue.Unknown;
        }

        if (low < int.MinValue || high > int.MaxValue)
            return ContractAbstractValue.Unknown;
        return new ContractAbstractValue(ContractAbstractKind.IntRange, low, high);
    }

    private static ContractAbstractValue EvaluateIntComparison(ContractComparisonOperator op,
        long leftLow, long leftHigh, long rightLow, long rightHigh)
    {
        switch (op)
        {
            case ContractComparisonOperator.Less:
                if (leftHigh < rightLow) return ContractAbstractValue.FromBool(true);
                if (leftLow >= rightHigh) return ContractAbstractValue.FromBool(false);
                return ContractAbstractValue.Unknown;
            case ContractComparisonOperator.LessEqual:
                if (leftHigh <= rightLow) return ContractAbstractValue.FromBool(true);
                if (leftLow > rightHigh) return ContractAbstractValue.FromBool(false);
                return ContractAbstractValue.Unknown;
            case ContractComparisonOperator.Greater:
                if (leftLow > rightHigh) return ContractAbstractValue.FromBool(true);
                if (leftHigh <= rightLow) return ContractAbstractValue.FromBool(false);
                return ContractAbstractValue.Unknown;
            case ContractComparisonOperator.GreaterEqual:
                if (leftLow >= rightHigh) return ContractAbstractValue.FromBool(true);
                if (leftHigh < rightLow) return ContractAbstractValue.FromBool(false);
                return ContractAbstractValue.Unknown;
            case ContractComparisonOperator.Equal:
                if (leftLow == leftHigh && rightLow == rightHigh)
                    return ContractAbstractValue.FromBool(leftLow == rightLow);
                if (leftHigh < rightLow || rightHigh < leftLow) return ContractAbstractValue.FromBool(false);
                return ContractAbstractValue.Unknown;
            case ContractComparisonOperator.NotEqual:
                if (leftLow == leftHigh && rightLow == rightHigh)
                    return ContractAbstractValue.FromBool(leftLow != rightLow);
                if (leftHigh < rightLow || rightHigh < leftLow) return ContractAbstractValue.FromBool(true);
                return ContractAbstractValue.Unknown;
            default:
                return ContractAbstractValue.Unknown;
        }
    }
}
