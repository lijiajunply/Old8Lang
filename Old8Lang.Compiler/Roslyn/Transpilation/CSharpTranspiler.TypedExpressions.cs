using System.Globalization;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private const string FastOps = "global::Old8Lang.Runtime.IlSupport.IlFast";

    private static string StringComparisonMethod(LangTokenType opera) => opera switch
    {
        LangTokenType.LessThan => "StringLess",
        LangTokenType.GreaterThan => "StringGreater",
        LangTokenType.LessThanEquals => "StringLessEqual",
        _ => "StringGreaterEqual"
    };

    private string EmitConditionExpression(LangExpression condition)
    {
        if (TryEmitTypedExpression(condition, "bool", out var typed)) return typed;
        return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({EmitExpression(condition)})";
    }

    private bool TryEmitTypedExpression(LangExpression expression, string expectedType, out string result,
        bool checkedIntAddition = false)
    {
        result = string.Empty;
        if (!TryEmitTypedExpressionAny(expression, checkedIntAddition, out var type, out var text)) return false;
        return TryCoerceTyped(type, text, expectedType, out result);
    }

    private static bool TryCoerceTyped(string actualType, string text, string expectedType, out string result)
    {
        result = string.Empty;
        if (actualType == expectedType)
        {
            result = text;
            return true;
        }

        if (actualType == "int" && expectedType == "double")
        {
            result = $"((double)({text}))";
            return true;
        }

        return false;
    }

    private bool TryEmitTypedExpressionAny(LangExpression expression, bool checkedIntAddition,
        out string type, out string text)
    {
        type = string.Empty;
        text = string.Empty;
        switch (expression)
        {
            case ScalarLiteralExpression literal:
                return TryEmitTypedLiteral(literal, out type, out text);
            case LangId id:
                if (FindLocal(id.IdName) is { ClrType: not null } local)
                {
                    type = local.ClrType;
                    text = local.CSharpName;
                    return true;
                }

                return false;
            case CallExpression call:
                return TryEmitTypedDirectCall(call.Id.IdName, call.Arguments, call.NamedArguments, call.Position,
                    checkedIntAddition, out type, out text);
            case FunctionCallExpression { FunctionExpression: LangId callId } call:
                return TryEmitTypedDirectCall(callId.IdName, call.Arguments, call.NamedArguments, call.Position,
                    checkedIntAddition, out type, out text);
            case Instance instance:
                return TryEmitTypedDirectCall(instance.Id.IdName, instance.Ids, instance.NamedArgs,
                    instance.Position, checkedIntAddition, out type, out text);
            case Operation operation:
                return TryEmitTypedOperation(operation, checkedIntAddition, out type, out text);
            default:
                return false;
        }
    }

    private bool TryEmitTypedDirectCall(string name, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments, SourcePosition position, bool checkedIntAddition,
        out string type, out string text)
    {
        type = string.Empty;
        text = string.Empty;
        var info = FindDirectLambda(name);
        if (info is null || namedArguments.Count != 0 || arguments.Count != info.Parameters.Count ||
            arguments.Any(static argument => argument is SpreadElementExpression))
        {
            return false;
        }

        var parts = new List<string>(arguments.Count);
        for (var index = 0; index < arguments.Count; index++)
        {
            var parameter = info.Parameters[index];
            if (TryEmitTypedExpression(arguments[index], parameter.ClrType, out var typed,
                    checkedIntAddition: checkedIntAddition))
            {
                parts.Add(typed);
            }
            else
            {
                var annotation = NormalizeAnnotation(parameter.Parameter.AssumptionType) ?? parameter.ClrType;
                var raw = EmitExpression(arguments[index]);
                var validated = "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateParameterType(" +
                                $"{raw}, {CSharpLiteralEncoder.String(annotation)}, " +
                                $"{CSharpLiteralEncoder.String(parameter.Parameter.IdName)}, " +
                                $"{CSharpLiteralEncoder.String(info.Name)}, {PositionExpression(position)})";
                parts.Add(ConvertObjectToScalar(validated, parameter.ClrType));
            }
        }

        type = info.ReturnClrType;
        text = $"{info.CSharpName}({string.Join(", ", parts)})";
        return true;
    }

    private static bool TryEmitTypedLiteral(ScalarLiteralExpression literal, out string type, out string text)
    {
        type = string.Empty;
        text = string.Empty;
        switch (literal.Kind)
        {
            case LiteralKind.Int:
                type = "int";
                text = Convert.ToInt32(literal.LiteralValue, CultureInfo.InvariantCulture)
                    .ToString(CultureInfo.InvariantCulture);
                return true;
            case LiteralKind.Double:
                type = "double";
                text = CSharpLiteralEncoder.Double(Convert.ToDouble(literal.LiteralValue, CultureInfo.InvariantCulture));
                return true;
            case LiteralKind.Bool:
                type = "bool";
                text = (bool)literal.LiteralValue! ? "true" : "false";
                return true;
            case LiteralKind.String or LiteralKind.RawString:
                type = "string";
                text = CSharpLiteralEncoder.String((string)literal.LiteralValue!);
                return true;
            case LiteralKind.Char:
                type = "char";
                text = CSharpLiteralEncoder.Char((char)literal.LiteralValue!);
                return true;
            default:
                return false;
        }
    }

    private bool TryEmitTypedOperation(Operation operation, bool checkedIntAddition,
        out string type, out string text)
    {
        type = string.Empty;
        text = string.Empty;
        if (operation.Left is null)
        {
            if (!TryEmitTypedExpressionAny(operation.Right ?? throw Unsupported("一元运算缺少操作数", operation.Position),
                    checkedIntAddition, out var rightType, out var rightText))
            {
                return false;
            }

            switch (operation.Opera)
            {
                case LangTokenType.Minus when rightType is "int" or "double":
                    type = rightType;
                    text = $"(-({rightText}))";
                    return true;
                case LangTokenType.Plus:
                    type = rightType;
                    text = rightText;
                    return true;
                case LangTokenType.Exclamation when rightType == "bool":
                    type = "bool";
                    text = $"(!({rightText}))";
                    return true;
                default:
                    return false;
            }
        }

        if (operation.Right is null) return false;
        if (!TryEmitTypedExpressionAny(operation.Left, checkedIntAddition, out var leftType, out var leftText) ||
            !TryEmitTypedExpressionAny(operation.Right, checkedIntAddition, out var rhsType, out var rhsText))
        {
            return false;
        }

        if (operation.Opera is LangTokenType.Equals or LangTokenType.NotEquals &&
            leftType != rhsType && leftType is "int" or "double" && rhsType is "int" or "double")
        {
            if (leftType == "int") leftText = $"((double)({leftText}))";
            if (rhsType == "int") rhsText = $"((double)({rhsText}))";
            leftType = rhsType = "double";
        }

        if (leftType is "int" or "double" && rhsType is "int" or "double" && leftType != rhsType)
        {
            if (leftType == "int") leftText = $"((double)({leftText}))";
            if (rhsType == "int") rhsText = $"((double)({rhsText}))";
            leftType = rhsType = "double";
        }

        switch (operation.Opera)
        {
            case LangTokenType.Plus when leftType == "int" && rhsType == "int":
                type = "int";
                text = checkedIntAddition
                    ? $"checked({leftText} + {rhsText})"
                    : $"unchecked({leftText} + {rhsText})";
                return true;
            case LangTokenType.Plus when leftType == "double" && rhsType == "double":
                type = "double";
                text = $"({leftText} + {rhsText})";
                return true;
            case LangTokenType.Plus when leftType == "string" && rhsType == "string":
                type = "string";
                text = $"{FastOps}.Concat({leftText}, {rhsText})";
                return true;
            case LangTokenType.LessThan or LangTokenType.GreaterThan
                or LangTokenType.LessThanEquals or LangTokenType.GreaterThanEquals
                when leftType == "string" && rhsType == "string":
                type = "bool";
                text = $"{FastOps}.{StringComparisonMethod(operation.Opera)}({leftText}, {rhsText})";
                return true;
            case LangTokenType.LessThan or LangTokenType.GreaterThan
                or LangTokenType.LessThanEquals or LangTokenType.GreaterThanEquals
                when leftType == rhsType && leftType is "int" or "double" or "char":
            {
                type = "bool";
                var symbol = operation.Opera switch
                {
                    LangTokenType.LessThan => "<",
                    LangTokenType.GreaterThan => ">",
                    LangTokenType.LessThanEquals => "<=",
                    _ => ">="
                };
                text = $"({leftText} {symbol} {rhsText})";
                return true;
            }
            case LangTokenType.Equals or LangTokenType.NotEquals
                when leftType == rhsType && leftType is "int" or "double" or "char" or "string" or "bool":
            {
                type = "bool";
                var symbol = operation.Opera == LangTokenType.Equals ? "==" : "!=";
                text = $"({leftText} {symbol} {rhsText})";
                return true;
            }
            case LangTokenType.And when leftType == "bool" && rhsType == "bool":
                type = "bool";
                text = $"({leftText} && {rhsText})";
                return true;
            case LangTokenType.Or when leftType == "bool" && rhsType == "bool":
                type = "bool";
                text = $"({leftText} || {rhsText})";
                return true;
            default:
                return false;
        }
    }

}
