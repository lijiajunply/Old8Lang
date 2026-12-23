using Old8Lang.Error;

namespace Old8Lang.Runtime.Contracts;

/// <summary>三值求值结果：已知布尔/整数值或未知。</summary>
public readonly record struct ContractEvaluation(bool Known, ContractScalar Value, string? FailureMessage = null)
{
    /// <summary>未知结果。</summary>
    public static ContractEvaluation Unknown => default;

    /// <summary>创建已知结果。</summary>
    public static ContractEvaluation From(ContractScalar value) => new(true, value);

    /// <summary>已知布尔结果。</summary>
    public static ContractEvaluation FromBool(bool value) => new(true, ContractScalar.FromBool(value));

    /// <summary>已知整数结果。</summary>
    public static ContractEvaluation FromInt(int value) => new(true, ContractScalar.FromInt(value));

    /// <summary>该条规约因受限算术溢出等原因失败。</summary>
    public static ContractEvaluation Fail(string message) => new(true, default, message);

    /// <summary>该条规约是否以明确失败原因结束。</summary>
    public bool Failed => FailureMessage is not null;
}

/// <summary>
/// 规约谓词三值求值器；运行期所有值已知，静态检查允许部分形参/result 未知。
/// </summary>
public static class ContractEvaluator
{
    /// <summary>求值谓词。</summary>
    public static ContractEvaluation Evaluate(
        ContractPredicate predicate,
        Func<int, ContractScalar?>? parameters = null,
        Func<ContractScalar?>? result = null,
        Func<string, ContractScalar?>? fields = null,
        Func<string, ContractScalar?>? oldFields = null)
    {
        switch (predicate)
        {
            case ContractLiteralPredicate literal:
                return ContractEvaluation.From(literal.Value);

            case ContractParameterPredicate parameter:
                return parameters is null
                    ? ContractEvaluation.Unknown
                    : TryKnown(parameters(parameter.ParameterIndex));

            case ContractResultPredicate:
                return result is null ? ContractEvaluation.Unknown : TryKnown(result());

            case ContractFieldPredicate field:
                return fields is null ? ContractEvaluation.Unknown : TryKnown(fields(field.FieldName));

            case ContractOldFieldPredicate old:
                return oldFields is null ? ContractEvaluation.Unknown : TryKnown(oldFields(old.FieldName));

            case ContractArithmeticPredicate arithmetic:
                return EvaluateArithmetic(arithmetic, parameters, result, fields, oldFields);

            case ContractNotPredicate not:
            {
                var operand = Evaluate(not.Operand, parameters, result, fields, oldFields);
                if (operand.Failed) return operand;
                if (!operand.Known)
                {
                    return ContractEvaluation.Unknown;
                }

                if (operand.Value.Kind != ContractScalarKind.Bool)
                    return ContractEvaluation.Fail("布尔取反的操作数必须是 bool");
                return ContractEvaluation.FromBool(!operand.Value.BoolValue);
            }

            case ContractAndPredicate and:
            {
                var left = Evaluate(and.Left, parameters, result, fields, oldFields);
                if (left.Failed) return left;
                if (left.Known && left.Value.Kind == ContractScalarKind.Bool && !left.Value.BoolValue)
                {
                    return ContractEvaluation.FromBool(false);
                }

                var right = Evaluate(and.Right, parameters, result, fields, oldFields);
                if (right.Failed) return right;
                if (right.Known && right.Value.Kind == ContractScalarKind.Bool && !right.Value.BoolValue)
                {
                    return ContractEvaluation.FromBool(false);
                }

                if (left.Known && left.Value.BoolValue && right.Known && right.Value.BoolValue)
                {
                    return ContractEvaluation.FromBool(true);
                }

                return ContractEvaluation.Unknown;
            }

            case ContractOrPredicate or:
            {
                var left = Evaluate(or.Left, parameters, result, fields, oldFields);
                if (left.Failed) return left;
                if (left.Known && left.Value.Kind == ContractScalarKind.Bool && left.Value.BoolValue)
                {
                    return ContractEvaluation.FromBool(true);
                }

                var right = Evaluate(or.Right, parameters, result, fields, oldFields);
                if (right.Failed) return right;
                if (right.Known && right.Value.Kind == ContractScalarKind.Bool && right.Value.BoolValue)
                {
                    return ContractEvaluation.FromBool(true);
                }

                if (left.Known && !left.Value.BoolValue && right.Known && !right.Value.BoolValue)
                {
                    return ContractEvaluation.FromBool(false);
                }

                return ContractEvaluation.Unknown;
            }

            case ContractComparisonPredicate comparison:
            {
                var left = Evaluate(comparison.Left, parameters, result, fields, oldFields);
                if (left.Failed) return left;
                if (!left.Known)
                {
                    return ContractEvaluation.Unknown;
                }

                var right = Evaluate(comparison.Right, parameters, result, fields, oldFields);
                if (right.Failed) return right;
                if (!right.Known)
                {
                    return ContractEvaluation.Unknown;
                }

                if (left.Value.Kind != right.Value.Kind)
                {
                    return ContractEvaluation.Unknown;
                }

                if (left.Value.Kind == ContractScalarKind.Bool)
                {
                    var equal = left.Value.BoolValue == right.Value.BoolValue;
                    return comparison.Operator switch
                    {
                        ContractComparisonOperator.Equal => ContractEvaluation.FromBool(equal),
                        ContractComparisonOperator.NotEqual => ContractEvaluation.FromBool(!equal),
                        _ => ContractEvaluation.Unknown
                    };
                }

                var leftInt = left.Value.IntValue;
                var rightInt = right.Value.IntValue;
                return comparison.Operator switch
                {
                    ContractComparisonOperator.Equal => ContractEvaluation.FromBool(leftInt == rightInt),
                    ContractComparisonOperator.NotEqual => ContractEvaluation.FromBool(leftInt != rightInt),
                    ContractComparisonOperator.Greater => ContractEvaluation.FromBool(leftInt > rightInt),
                    ContractComparisonOperator.Less => ContractEvaluation.FromBool(leftInt < rightInt),
                    ContractComparisonOperator.GreaterEqual => ContractEvaluation.FromBool(leftInt >= rightInt),
                    ContractComparisonOperator.LessEqual => ContractEvaluation.FromBool(leftInt <= rightInt),
                    _ => ContractEvaluation.Unknown
                };
            }

            default:
                return ContractEvaluation.Unknown;
        }
    }

    private static ContractEvaluation EvaluateArithmetic(
        ContractArithmeticPredicate arithmetic,
        Func<int, ContractScalar?>? parameters,
        Func<ContractScalar?>? result,
        Func<string, ContractScalar?>? fields,
        Func<string, ContractScalar?>? oldFields)
    {
        var left = Evaluate(arithmetic.Left, parameters, result, fields, oldFields);
        if (left.Failed) return left;
        if (!left.Known) return ContractEvaluation.Unknown;
        if (left.Value.Kind != ContractScalarKind.Int)
            return ContractEvaluation.Fail("规约算术操作数必须是 int");

        if (arithmetic.Operator == ContractArithmeticOperator.Negate)
        {
            if (left.Value.IntValue == int.MinValue)
                return ContractEvaluation.Fail("整数一元负号运算溢出");
            return ContractEvaluation.FromInt(-left.Value.IntValue);
        }

        if (arithmetic.Right is null)
            return ContractEvaluation.Fail("规约算术缺少右操作数");
        var right = Evaluate(arithmetic.Right, parameters, result, fields, oldFields);
        if (right.Failed) return right;
        if (!right.Known) return ContractEvaluation.Unknown;
        if (right.Value.Kind != ContractScalarKind.Int)
            return ContractEvaluation.Fail("规约算术操作数必须是 int");

        try
        {
            checked
            {
                var value = arithmetic.Operator switch
                {
                    ContractArithmeticOperator.Add => left.Value.IntValue + right.Value.IntValue,
                    ContractArithmeticOperator.Subtract => left.Value.IntValue - right.Value.IntValue,
                    ContractArithmeticOperator.Multiply => left.Value.IntValue * right.Value.IntValue,
                    _ => throw new InvalidOperationError(new SourcePosition(), "不支持的规约算术操作符")
                };
                return ContractEvaluation.FromInt(value);
            }
        }
        catch (OverflowException)
        {
            return ContractEvaluation.Fail("整数算术运算溢出");
        }
    }

    private static ContractEvaluation TryKnown(ContractScalar? value) =>
        value is { } scalar ? ContractEvaluation.From(scalar) : ContractEvaluation.Unknown;
}
