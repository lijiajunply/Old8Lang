using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Runtime.Contracts;

/// <summary>循环不变量谓词的受限语法校验；求值仍由各后端使用原表达式完成。</summary>
public static class LoopInvariantValidator
{
    public static void Validate(WhileStatement node)
    {
        if (node.Invariants.Count == 0)
            return;
        foreach (var clause in node.Invariants)
            ValidatePredicate(clause.Predicate, clause.Position);
    }

    public static void ValidatePredicate(LangExpression expression, SourcePosition fallback)
    {
        switch (expression)
        {
            case ScalarLiteralExpression { Kind: LiteralKind.Int or LiteralKind.Bool }:
                return;
            case LangId id:
                if (id.IdName == "_")
                    Throw(id.Position, "循环不变量不能引用弃元 '_'");
                return;
            case ChainedComparisonExpression chain:
                foreach (var operand in chain.Operands)
                    ValidatePredicate(operand, fallback);
                return;
            case Operation operation:
                ValidateOperation(operation, fallback);
                return;
            default:
                Throw(expression.Position.Line > 0 ? expression.Position : fallback,
                    $"循环不变量不支持表达式类型 '{expression.GetType().Name}'；仅允许 int/bool 字面量、外层局部/形参、括号、算术、比较、and/or/not");
                return;
        }
    }

    private static void ValidateOperation(Operation operation, SourcePosition fallback)
    {
        if (operation.Left is null)
        {
            if (operation.Opera is not (LangTokenType.Minus or LangTokenType.Exclamation or LangTokenType.Not))
                Throw(operation.Position, $"循环不变量不支持一元操作符 '{operation.Opera}'");
            if (operation.Right is null)
                Throw(operation.Position, "一元操作缺少操作数");
            ValidatePredicate(operation.Right!, fallback);
            return;
        }

        if (operation.Right is null)
            Throw(operation.Position, "二元操作缺少操作数");
        var right = operation.Right!;

        if (operation.Opera is not (LangTokenType.Plus or LangTokenType.Minus or LangTokenType.Star
            or LangTokenType.Equals or LangTokenType.NotEquals or LangTokenType.LessThan
            or LangTokenType.LessThanEquals or LangTokenType.GreaterThan or LangTokenType.GreaterThanEquals
            or LangTokenType.And or LangTokenType.Or))
        {
            Throw(operation.Position,
                $"循环不变量不支持操作符 '{operation.Opera}'；仅允许 + - *、比较、and/or/not");
        }

        ValidatePredicate(operation.Left, fallback);
        ValidatePredicate(right, fallback);
    }

    private static void Throw(SourcePosition position, string message) =>
        throw new ContractDeclarationError(position, message);
}
