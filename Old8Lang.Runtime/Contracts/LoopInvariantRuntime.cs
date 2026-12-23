using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Runtime.Contracts;

/// <summary>循环不变量受限标量求值：严格 int/bool、32 位检查算术，不触发用户重载。</summary>
public static class LoopInvariantRuntime
{
    public static object? Evaluate(LangExpression expression, Func<string, object?> resolve)
    {
        switch (expression)
        {
            case ScalarLiteralExpression { Kind: LiteralKind.Int or LiteralKind.Bool } literal:
                return literal.LiteralValue;
            case LangId id:
                return resolve(id.IdName);
            case ChainedComparisonExpression chain:
            {
                var previous = Evaluate(chain.Operands[0], resolve);
                for (var index = 0; index < chain.Operators.Count; index++)
                {
                    var right = Evaluate(chain.Operands[index + 1], resolve);
                    if (!ToBool(Compare(chain.Operators[index], previous, right, chain.OperatorPositions[index])))
                        return false;
                    previous = right;
                }

                return true;
            }
            case Operation operation:
                return EvaluateOperation(operation, resolve);
            default:
                throw new ContractDeclarationError(
                    expression.Position.Line > 0 ? expression.Position : default,
                    $"循环不变量不支持表达式类型 '{expression.GetType().Name}'");
        }
    }

    private static object? EvaluateOperation(Operation operation, Func<string, object?> resolve)
    {
        if (operation.Left is null)
        {
            var operand = Evaluate(operation.Right!, resolve);
            return operation.Opera switch
            {
                LangTokenType.Minus => Negate(operand),
                LangTokenType.Exclamation or LangTokenType.Not => !ToBool(operand),
                _ => throw new TypeError(operation.Position, "循环不变量",
                    operation.Opera.ToString(), "循环不变量不支持该一元操作")
            };
        }

        if (operation.Opera == LangTokenType.And)
        {
            if (!ToBool(Evaluate(operation.Left, resolve))) return false;
            return ToBool(Evaluate(operation.Right!, resolve));
        }

        if (operation.Opera == LangTokenType.Or)
        {
            if (ToBool(Evaluate(operation.Left, resolve))) return true;
            return ToBool(Evaluate(operation.Right!, resolve));
        }

        var left = Evaluate(operation.Left, resolve);
        var right = Evaluate(operation.Right!, resolve);
        return operation.Opera switch
        {
            LangTokenType.Plus => Add(left, right),
            LangTokenType.Minus => Subtract(left, right),
            LangTokenType.Star => Multiply(left, right),
            LangTokenType.Equals => Equal(left, right),
            LangTokenType.NotEquals => !Equal(left, right),
            LangTokenType.LessThan or LangTokenType.LessThanEquals or
                LangTokenType.GreaterThan or LangTokenType.GreaterThanEquals =>
                Compare(operation.Opera, left, right, operation.Position),
            _ => throw new TypeError(operation.Position, "循环不变量",
                operation.Opera.ToString(), "循环不变量不支持该二元操作")
        };
    }

    public static int ToInt(object? value) => value switch
    {
        int integer => integer,
        IntLangValue intValue => intValue.Value,
        _ => throw new TypeError(new SourcePosition(), "int", Describe(value), "循环不变量算术只支持 int")
    };

    public static bool ToBool(object? value) => value switch
    {
        bool boolean => boolean,
        BoolLangValue boolValue => boolValue.Value,
        _ => throw new TypeError(new SourcePosition(), "bool", Describe(value), "循环不变量条件必须为 bool")
    };

    public static object Add(object? left, object? right) => checked(ToInt(left) + ToInt(right));
    public static object Subtract(object? left, object? right) => checked(ToInt(left) - ToInt(right));
    public static object Multiply(object? left, object? right) => checked(ToInt(left) * ToInt(right));
    public static object Negate(object? value)
    {
        var operand = ToInt(value);
        if (operand == int.MinValue)
            throw new OverflowException("循环不变量整数算术运算溢出");
        return -operand;
    }

    public static bool Equal(object? left, object? right)
    {
        var leftValue = Unwrap(left);
        var rightValue = Unwrap(right);
        if (leftValue is int li && rightValue is int ri) return li == ri;
        if (leftValue is bool lb && rightValue is bool rb) return lb == rb;
        throw new TypeError(new SourcePosition(), "int/bool", $"{Describe(left)} 与 {Describe(right)}",
            "循环不变量比较两侧必须是兼容的 int 或 bool");
    }

    public static bool Compare(LangTokenType op, object? left, object? right, SourcePosition position) =>
        op switch
        {
            LangTokenType.Equals => Equal(left, right),
            LangTokenType.NotEquals => !Equal(left, right),
            LangTokenType.LessThan => ToInt(left) < ToInt(right),
            LangTokenType.LessThanEquals => ToInt(left) <= ToInt(right),
            LangTokenType.GreaterThan => ToInt(left) > ToInt(right),
            LangTokenType.GreaterThanEquals => ToInt(left) >= ToInt(right),
            _ => throw new TypeError(position, "比较运算符", op.ToString(),
                "循环不变量只支持 == != < <= > >=")
        };

    public static object? Binary(LangTokenType op, object? left, object? right) => op switch
    {
        LangTokenType.Plus => Add(left, right),
        LangTokenType.Minus => Subtract(left, right),
        LangTokenType.Star => Multiply(left, right),
        LangTokenType.And => ToBool(left) && ToBool(right),
        LangTokenType.Or => ToBool(left) || ToBool(right),
        _ => Compare(op, left, right, new SourcePosition())
    };

    public static object? Unary(LangTokenType op, object? value) => op switch
    {
        LangTokenType.Minus => Negate(value),
        LangTokenType.Exclamation or LangTokenType.Not => !ToBool(value),
        _ => throw new TypeError(new SourcePosition(), "循环不变量", op.ToString(),
            "循环不变量不支持该一元操作")
    };

    public static bool CheckChained(IReadOnlyList<LangTokenType> operators,
        IReadOnlyList<Func<object?>> operands)
    {
        if (operands.Count == 0 || operators.Count + 1 != operands.Count) return false;
        var previous = operands[0]();
        for (var index = 0; index < operators.Count; index++)
        {
            var right = operands[index + 1]();
            if (!ToBool(Compare(operators[index], previous, right, new SourcePosition())))
                return false;
            previous = right;
        }

        return true;
    }

    public static bool Check(Func<object?> evaluate, string owner, int index, string text, SourcePosition position)
    {
        try
        {
            if (ToBool(evaluate())) return true;
        }
        catch (OverflowException)
        {
            throw new InvariantError(position, owner, index, text);
        }

        throw new InvariantError(position, owner, index, text);
    }

    public static void CheckValue(object? value, string owner, int index, string text, SourcePosition position)
    {
        if (ToBool(value)) return;
        throw new InvariantError(position, owner, index, text);
    }

    private static object? Unwrap(object? value) => value is LangValueType langValue
        ? langValue.GetValue()
        : value;

    private static string Describe(object? value) => value switch
    {
        null => "null",
        LangValueType langValue => langValue.TypeToString(),
        _ => value.GetType().Name
    };
}
