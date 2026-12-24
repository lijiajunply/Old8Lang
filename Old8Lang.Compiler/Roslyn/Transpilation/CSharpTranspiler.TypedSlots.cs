using System.Globalization;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private sealed record DirectLambdaInfo(
        string Name,
        string CSharpName,
        IReadOnlyList<(LangId Parameter, string ClrType, string CSharpName)> Parameters,
        string ReturnClrType,
        LangExpression ReturnExpression,
        SetStatement Declaration,
        SourcePosition Position);

    private readonly Stack<Dictionary<string, DirectLambdaInfo>> _directLambdaScopes = new();
    private readonly Stack<List<DirectLambdaInfo>> _pendingDirectLambdas = new();

    private static string? TryScalarClrType(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return null;
        var trimmed = annotation.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["const ".Length..].Trim();
        return trimmed.ToLowerInvariant() switch
        {
            "int" or "int32" or "integer" => "int",
            "double" or "float" or "number" or "decimal" => "double",
            "bool" or "boolean" => "bool",
            "string" or "str" => "string",
            "char" => "char",
            _ => null
        };
    }

    private static string ClrTypeKeyword(string clrType) => clrType == "string" ? "string?" : clrType;

    private static string DefaultLiteral(string clrType) => clrType switch
    {
        "int" => "0",
        "double" => "0.0",
        "bool" => "false",
        "char" => "'\\0'",
        "string" => "null",
        _ => "null"
    };

    private static string ConvertObjectToScalar(string expression, string clrType) => clrType switch
    {
        "int" => $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToInt({expression})",
        "double" => $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToDouble({expression})",
        "bool" => $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToBool({expression})",
        "char" => $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToChar({expression})",
        "string" => $"((string?)({expression}))!",
        _ => expression
    };

    private DirectLambdaInfo? FindDirectLambda(string name)
    {
        foreach (var scope in _directLambdaScopes)
        {
            if (scope.TryGetValue(name, out var info)) return info;
        }

        return null;
    }

    private void RegisterDirectLambdas(BlockStatement body)
    {
        if (_directLambdaScopes.Count == 0 || _pendingDirectLambdas.Count == 0) return;
        var candidates = new Dictionary<string, (SetStatement Declaration, LambdaExpression Lambda)>(StringComparer.Ordinal);
        foreach (var statement in body.ImportStatements.Concat(body.OtherStatements))
        {
            if (statement is not SetStatement { Id: not null, Value: LambdaExpression lambda } set) continue;
            var name = set.Id.IdName;
            if (name == "_" || FindLocal(name) is not { } slot || slot.ClrType is not null) continue;
            if (!TryGetSimpleDirectLambda(lambda, out var parameters)) continue;
            if (candidates.ContainsKey(name)) continue;
            candidates[name] = (set, lambda);
        }

        if (candidates.Count == 0) return;
        var active = new HashSet<string>(candidates.Keys, StringComparer.Ordinal);
        var scanner = new DirectLambdaUsageScanner(candidates, active);
        if (!scanner.ScanStatement(body)) return;
        if (active.Count == 0) return;

        var resolved = new Dictionary<string, DirectLambdaInfo>(StringComparer.Ordinal);
        var progress = true;
        while (progress && resolved.Count < active.Count)
        {
            progress = false;
            foreach (var (name, candidate) in candidates)
            {
                if (!active.Contains(name) || resolved.ContainsKey(name)) continue;
                if (!TryGetSimpleDirectLambda(candidate.Lambda, out var parameters)) continue;
                if (!TryInferDirectLambdaReturn(name, candidate.Lambda, parameters, out var returnType)) continue;
                var csharpName = CSharpIdentifierEscaper.Escape($"__dl_{_localCounter++}_{name}");
                var info = new DirectLambdaInfo(name, csharpName,
                    [.. parameters.Select(parameter => (parameter, TryScalarClrType(parameter.AssumptionType)!, CSharpIdentifierEscaper.Escape("__dlp_" + parameter.IdName)))],
                    returnType, ((ReturnStatement)candidate.Lambda.Body.OtherStatements[0]).Expression!,
                    candidate.Declaration, candidate.Lambda.Position);
                resolved[name] = info;
                _directLambdaScopes.Peek()[name] = info;
                _pendingDirectLambdas.Peek().Add(info);
                progress = true;
            }
        }
    }

    private static bool TryGetSimpleDirectLambda(LambdaExpression lambda, out List<LangId> parameters)
    {
        parameters = [];
        if (lambda.IsAsync) return false;
        if (lambda.Body.ImportStatements.Count != 0 || lambda.Body.OtherStatements.Count != 1) return false;
        if (lambda.Body.OtherStatements[0] is not ReturnStatement { Expression: not null }) return false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in lambda.Parameters)
        {
            if (parameter.IdName == "_" || parameter.DefaultValue is not null || parameter.IsParams) return false;
            if (TryScalarClrType(parameter.AssumptionType) is null) return false;
            if (!names.Add(parameter.IdName)) return false;
            parameters.Add(parameter);
        }

        return true;
    }

    private bool TryInferDirectLambdaReturn(string name, LambdaExpression lambda,
        IReadOnlyList<LangId> parameters, out string returnType)
    {
        returnType = string.Empty;
        PushScope();
        try
        {
            foreach (var parameter in parameters)
            {
                var clrType = TryScalarClrType(parameter.AssumptionType)!;
                _scopes.Peek()[parameter.IdName] = new LocalSlot(
                    CSharpIdentifierEscaper.Escape("__dlp_" + parameter.IdName), false, "__unused_alive",
                    null, false, parameter.AssumptionType, clrType);
            }

            var expression = ((ReturnStatement)lambda.Body.OtherStatements[0]).Expression!;
            if (!TryEmitTypedExpressionAny(expression, out var type, out _) &&
                !TryInferLoweredScalar(expression, out type)) return false;
            if (type is "void" or "object" or "null") return false;
            returnType = type;
            return true;
        }
        finally
        {
            PopScope();
        }
    }

    private void EmitPendingDirectLambdas(CSharpSourceWriter writer)
    {
        if (_pendingDirectLambdas.Count == 0) return;
        var pending = _pendingDirectLambdas.Peek();
        if (pending.Count == 0) return;
        var declarations = pending.ToArray();
        pending.Clear();
        foreach (var info in declarations)
        {
            EmitDirectLambdaFunction(writer, info);
        }
    }

    private void EmitDirectLambdaFunction(CSharpSourceWriter writer, DirectLambdaInfo info)
    {
        var parameterSignature = string.Join(", ", info.Parameters.Select(parameter =>
            $"{ClrTypeKeyword(parameter.ClrType)} {parameter.CSharpName}"));
        writer.WriteLine();
        writer.WriteLine($"{ClrTypeKeyword(info.ReturnClrType)} {info.CSharpName}({parameterSignature})");
        writer.WriteLine("{");
        writer.Indent();
        var needsMark = _needsMark;
        var outerPosition = _statementPosition;
        _needsMark = false;
        _statementPosition = info.Position.Line > 0 ? info.Position : info.Declaration.Position;
        var scopePoint = writer.Checkpoint();
        PushScope();
        try
        {
            foreach (var parameter in info.Parameters)
            {
                _scopes.Peek()[parameter.Parameter.IdName] = new LocalSlot(
                    parameter.CSharpName, false, "__unused_alive", null, false,
                    parameter.Parameter.AssumptionType, parameter.ClrType);
            }

            var expression = EmitTypedValueForType(info.ReturnExpression, info.ReturnClrType, info.Position);
            writer.WriteLine($"return {expression};");
            if (!_typedLowering || _needsMark)
                writer.InsertLine(scopePoint,
                    "using var __frame = global::Old8Lang.Error.Enhanced.LangErrorRuntime.BeginFunctionScope();");
        }
        finally
        {
            _needsMark = needsMark;
            _statementPosition = outerPosition;
            PopScope();
            writer.Dedent();
            writer.WriteLine("}");
        }
    }

    private string EmitDirectLambdaCall(DirectLambdaInfo info, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments, SourcePosition position)
    {
        if (namedArguments.Count != 0 || arguments.Count != info.Parameters.Count ||
            arguments.Any(static argument => argument is SpreadElementExpression))
        {
            throw new ArgumentError(position,
                $"{info.Name} 函数参数数量不匹配：期望 {info.Parameters.Count} 个，实际 {arguments.Count} 个");
        }

        var parts = new List<string>(arguments.Count);
        for (var index = 0; index < arguments.Count; index++)
        {
            var parameter = info.Parameters[index];
            if (TryEmitTypedExpression(arguments[index], parameter.ClrType, out var typed))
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

        return $"{info.CSharpName}({string.Join(", ", parts)})";
    }

    private string EmitTypedValueForType(LangExpression expression, string expectedType, SourcePosition position)
    {
        if (_typedLowering)
        {
            var target = StaticType.FromClr(expectedType);
            var value = LowerForSlot(expression, target);
            if (TryCoerce(value, target, out var code)) return code;
            return ConvertObjectToScalar($"{DynamicOps}.ValidateType({value.Code}, " +
                                         $"{CSharpLiteralEncoder.String(expectedType)}, \"value\", " +
                                         $"{PositionExpression(position)})", expectedType);
        }

        if (TryEmitTypedExpression(expression, expectedType, out var typed)) return typed;
        var raw = EmitExpression(expression);
        var validated = "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(" +
                        $"{raw}, {CSharpLiteralEncoder.String(expectedType)}, \"value\", {PositionExpression(position)})";
        return ConvertObjectToScalar(validated, expectedType);
    }

    private sealed class DirectLambdaUsageScanner(
        Dictionary<string, (SetStatement Declaration, LambdaExpression Lambda)> candidates,
        HashSet<string> active)
    {
        public bool ScanStatement(OldStatement statement)
        {
            switch (statement)
            {
                case SetStatement set:
                    if (set.Id is { } id && candidates.TryGetValue(id.IdName, out var candidate))
                    {
                        if (!ReferenceEquals(set, candidate.Declaration))
                        {
                            active.Remove(id.IdName);
                        }
                    }

                    if (set.LeftExpression is not null && !ScanExpression(set.LeftExpression)) return false;
                    if (set.Value is not null && !ScanExpression(set.Value)) return false;
                    return true;
                case BlockStatement block:
                    foreach (var child in block.ImportStatements.Concat(block.OtherStatements))
                        if (!ScanStatement(child)) return false;
                    return true;
                case IfStatement ifStatement:
                    foreach (var child in ifStatement.Children)
                    {
                        if (!ScanExpression(child.Condition) || !ScanStatement(child.Block)) return false;
                    }

                    return ifStatement.ElseBlock is null || ScanStatement(ifStatement.ElseBlock);
                case WhileStatement whileStatement:
                    return ScanExpression(whileStatement.Condition) && ScanStatement(whileStatement.Block);
                case ForStatement forStatement:
                    return ScanStatement(forStatement.Init) && ScanExpression(forStatement.Condition) &&
                           ScanStatement(forStatement.Operation) && ScanStatement(forStatement.Block);
                case ForInStatement forIn:
                    return ScanExpression(forIn.Expression) && ScanStatement(forIn.Body);
                case AsyncForInStatement asyncFor:
                    return ScanExpression(asyncFor.Expression) && ScanStatement(asyncFor.Body);
                case ReturnStatement returnStatement:
                    return returnStatement.Expression is null || ScanExpression(returnStatement.Expression);
                case FuncRunStatement { Expression: not null } run:
                    return ScanExpression(run.Expression);
                case ThrowStatement throwStatement:
                    return throwStatement.Expression is null || ScanExpression(throwStatement.Expression);
                case DelStatement:
                    return true;
                case UsingStatement usingStatement:
                    return ScanExpression(usingStatement.ResourceExpression) &&
                           ScanStatement(usingStatement.BlockStatement);
                case DeferStatement deferStatement:
                    return ScanStatement(deferStatement.Statement);
                case TryStatement tryStatement:
                    if (!ScanStatement(tryStatement.TryBlock)) return false;
                    foreach (var clause in tryStatement.CatchClauses)
                        if (!ScanStatement(clause.Body)) return false;
                    if (tryStatement.ElseBlock is not null && !ScanStatement(tryStatement.ElseBlock)) return false;
                    return tryStatement.FinallyBlock is null || ScanStatement(tryStatement.FinallyBlock);
                case SwitchStatement switchStatement:
                    if (!ScanExpression(switchStatement.SwitchExpression)) return false;
                    foreach (var switchCase in switchStatement.SwitchCaseList)
                    {
                        if (!ScanExpression(switchCase.Expression) || !ScanStatement(switchCase.BlockStatement))
                            return false;
                    }

                    return switchStatement.DefaultBlockStatement is null ||
                           ScanStatement(switchStatement.DefaultBlockStatement);
                case FuncInit func:
                    return ScanStatement(func.Body);
                case AsyncFuncInit asyncFunc:
                    return ScanStatement(asyncFunc.Body);
                case ClassInit:
                    return true;
                case BreakStatement or ContinueStatement or ImportStatement or ExternStatement or NativeStatement:
                    return true;
                default:
                    return false;
            }
        }

        private bool ScanExpression(LangExpression expression)
        {
            switch (expression)
            {
                case ScalarLiteralExpression or BoolLangValue or StringLangValue or IntLangValue or
                    DoubleLangValue or CharLangValue or NullLangValue or ThisExpression or NameOfExpression:
                    return true;
                case LangId id:
                    if (candidates.ContainsKey(id.IdName))
                    {
                        active.Remove(id.IdName);
                        return false;
                    }

                    return true;
                case CallExpression call:
                    if (candidates.TryGetValue(call.Id.IdName, out var candidate))
                    {
                        if (!ValidCallShape(call.Arguments, call.NamedArguments, candidate.Lambda))
                        {
                            active.Remove(call.Id.IdName);
                            return false;
                        }
                    }

                    foreach (var argument in call.Arguments)
                        if (!ScanExpression(argument)) return false;
                    foreach (var named in call.NamedArguments)
                        if (!ScanExpression(named.Value)) return false;
                    return true;
                case FunctionCallExpression call:
                    if (call.FunctionExpression is LangId functionId &&
                        candidates.TryGetValue(functionId.IdName, out var functionCandidate))
                    {
                        if (!ValidCallShape(call.Arguments, call.NamedArguments, functionCandidate.Lambda))
                        {
                            active.Remove(functionId.IdName);
                            return false;
                        }
                    }
                    else if (!ScanExpression(call.FunctionExpression))
                    {
                        return false;
                    }

                    foreach (var argument in call.Arguments)
                        if (!ScanExpression(argument)) return false;
                    foreach (var named in call.NamedArguments)
                        if (!ScanExpression(named.Value)) return false;
                    return true;
                case Instance instance:
                    if (candidates.TryGetValue(instance.Id.IdName, out var instanceCandidate))
                    {
                        if (!ValidCallShape(instance.Ids, instance.NamedArgs, instanceCandidate.Lambda))
                        {
                            active.Remove(instance.Id.IdName);
                            return false;
                        }
                    }

                    foreach (var argument in instance.Ids)
                        if (!ScanExpression(argument)) return false;
                    foreach (var named in instance.NamedArgs)
                        if (!ScanExpression(named.Value)) return false;
                    return true;
                case Operation operation:
                    if (operation.Opera is LangTokenType.Dot or LangTokenType.QuestionDot)
                    {
                        if (operation.Left is not null && !ScanExpression(operation.Left)) return false;
                        return operation.Right switch
                        {
                            null => true,
                            LangId => true,
                            CallExpression call => call.Arguments.All(ScanExpression) &&
                                                   call.NamedArguments.All(named => ScanExpression(named.Value)),
                            _ => ScanExpression(operation.Right)
                        };
                    }

                    return (operation.Left is null || ScanExpression(operation.Left)) &&
                           (operation.Right is null || ScanExpression(operation.Right));
                case ListLiteralExpression list:
                    return list.Elements.All(ScanExpression);
                case ArrayLiteralExpression array:
                    return array.Elements.All(ScanExpression);
                case DictionaryLiteralExpression dictionary:
                    return dictionary.Entries.All(entry =>
                        ScanExpression(entry.Key) && ScanExpression(entry.Value));
                case TupleLiteralExpression tuple:
                    return tuple.Elements.All(ScanExpression);
                case SpreadElementExpression spread:
                    return ScanExpression(spread.Expression);
                case TernaryExpression ternary:
                    return ScanExpression(ternary.Condition) && ScanExpression(ternary.TrueExpression) &&
                           ScanExpression(ternary.FalseExpression);
                case AwaitExpression awaitExpression:
                    return ScanExpression(awaitExpression.Expression);
                case ThrowExpression throwExpression:
                    return ScanExpression(throwExpression.Expression) &&
                           (throwExpression.CauseExpression is null || ScanExpression(throwExpression.CauseExpression));
                case IndexExpression index:
                    return ScanExpression(index.Target) && ScanExpression(index.Key);
                case NestedIndexExpression nested:
                    return ScanExpression(nested.Target) && ScanExpression(nested.Index);
                case SliceExpression slice:
                    return ScanExpression(slice.Id) &&
                           (slice.Start is null || ScanExpression(slice.Start)) &&
                           (slice.End is null || ScanExpression(slice.End)) &&
                           (slice.Step is null || ScanExpression(slice.Step));
                case LambdaExpression lambda:
                    return ScanStatement(lambda.Body);
                case GenericInstanceExpression generic:
                    return ScanExpression(generic.BaseExpression) &&
                           (generic.CallArguments?.All(ScanExpression) ?? true) &&
                           (generic.NamedArgs?.All(named => ScanExpression(named.Value)) ?? true);
                case MatchExpression match:
                    if (!ScanExpression(match.MatchValue)) return false;
                    foreach (var matchCase in match.Cases)
                    {
                        if (matchCase.Pattern is not null && !ScanExpression(matchCase.Pattern)) return false;
                        if (matchCase.GuardCondition is not null && !ScanExpression(matchCase.GuardCondition)) return false;
                        if (!ScanExpression(matchCase.ResultExpression)) return false;
                    }

                    return true;
                default:
                    return false;
            }
        }

        private static bool ValidCallShape(IReadOnlyList<LangExpression> arguments,
            IReadOnlyList<NamedArgument> namedArguments, LambdaExpression lambda)
        {
            if (namedArguments.Count != 0 || arguments.Count != lambda.Parameters.Count) return false;
            return arguments.All(static argument => argument is not SpreadElementExpression);
        }

    }
}
