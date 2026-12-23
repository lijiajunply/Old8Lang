using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Syntax;

namespace Old8Lang.Semantic;

internal sealed partial class StaticSemanticAnalyzer
{
    private readonly record struct ContractReturnCandidate(
        ContractScalar? Value, SourcePosition Position, LangExpression? Expression = null,
        IReadOnlyDictionary<string, ContractScalar?>? Locals = null);

    private void CheckContractFunctionPostcondition(FunctionSyntax syntax)
    {
        if (IsDynamic || InTrial || syntax.ContractClauses.Count == 0)
        {
            return;
        }

        if (!ContractBinder.TryGetCachedFunction(syntax, out var contract) || contract is null ||
            !contract.HasEnsures || !contract.HasResultValue)
        {
            return;
        }

        var returns = CollectDefiniteReturnScalars(syntax);
        var hasExactReturns = returns is not null && returns.Count > 0 &&
            returns.All(item => item.Value is not null &&
                                item.Value.Value.Kind == contract.ReturnKind);
        if (!hasExactReturns)
        {
            CheckContractFunctionPostconditionWithRanges(syntax, contract, returns);
            return;
        }

        foreach (var clause in contract.EnsuresClauses)
        {
            ContractEvaluation? firstFailure = null;
            SourcePosition failurePosition = default;
            var allViolate = true;
            foreach (var candidate in returns!)
            {
                var resultScalar = candidate.Value;
                var position = candidate.Position;
                var evaluation = ContractEvaluator.Evaluate(
                    clause.Predicate,
                    parameters: null,
                    result: () => resultScalar,
                    fields: null);
                var violates = evaluation.Failed ||
                               (evaluation.Known && evaluation.Value.Kind == ContractScalarKind.Bool &&
                                !evaluation.Value.BoolValue);
                if (!violates)
                {
                    allViolate = false;
                    break;
                }

                if (firstFailure is null)
                {
                    firstFailure = evaluation;
                    failurePosition = position;
                }
            }

            if (!allViolate || firstFailure is null)
                continue;

            var reason = firstFailure.Value.FailureMessage is null
                ? ""
                : $"（{firstFailure.Value.FailureMessage}）";
            Report(StaticDiagnosticCodes.ContractPostconditionViolation,
                $"函数 '{contract.FunctionName}' 确定违反第 {clause.OverallIndex} 条 ensures 后置条件：{clause.Text}{reason}",
                failurePosition,
                "contract",
                related: [MakeContractRelated(clause.Position, $"ensures 子句位置（第 {clause.KindIndex} 条）")]);
        }
    }

    private List<ContractReturnCandidate>? CollectDefiniteReturnScalars(FunctionSyntax syntax)
    {
        // 嵌套闭包可在任意一次调用中写回外层绑定，这些名字的取值始终按未知处理。
        // 模块变量、类字段与表达式内的 ++/-- 同样不按赋值语句顺序变化。
        var captured = CollectClosureNames(syntax.Body, syntax.Parameters);
        captured.UnionWith(_sharedWrittenNames);
        CollectPostfixTargets(syntax.Body, captured);

        var returns = new List<ContractReturnCandidate>();
        var initial = captured.ToDictionary(static name => name, static _ => (ContractScalar?)null,
            StringComparer.Ordinal);
        var environments = new List<Dictionary<string, ContractScalar?>> { initial };
        if (!AnalyzeContractBlock(syntax.Body, environments, returns, captured))
            return null;
        return returns;
    }

    private static bool AnalyzeContractBlock(BlockStatement block,
        List<Dictionary<string, ContractScalar?>> environments,
        List<ContractReturnCandidate> returns, HashSet<string> captured)
    {
        if (block.ImportStatements.Count > 0)
            return false;
        foreach (var statement in block.OtherStatements)
        {
            if (!AnalyzeContractStatement(statement, environments, returns, captured))
                return false;
            if (environments.Count == 0)
                break;
        }
        return true;
    }

    private static bool AnalyzeContractStatement(OldStatement statement,
        List<Dictionary<string, ContractScalar?>> environments,
        List<ContractReturnCandidate> returns, HashSet<string> captured)
    {
        switch (statement)
        {
            case ReturnStatement returnStatement:
                foreach (var environment in environments)
                {
                    var value = TryEvaluateContractLiteral(returnStatement.Expression, environment);
                    returns.Add(new ContractReturnCandidate(
                        value, returnStatement.Position, returnStatement.Expression, environment));
                }
                environments.Clear();
                return true;

            case SetStatement { Id: { } id } set when set.DestructuringPattern is null &&
                                                         set.LeftExpression is null:
                foreach (var environment in environments)
                {
                    environment[id.IdName] = captured.Contains(id.IdName)
                        ? null
                        : TryEvaluateContractLiteral(set.Value, environment);
                }
                return true;

            case IfStatement ifStatement:
            {
                if (environments.Count > 64)
                    return false;
                var fallthroughEnvironments = environments
                    .Select(environment => new Dictionary<string, ContractScalar?>(environment, StringComparer.Ordinal))
                    .ToList();
                var postIfEnvironments = new List<Dictionary<string, ContractScalar?>>();
                foreach (var child in ifStatement.Children)
                {
                    var nextFallthrough = new List<Dictionary<string, ContractScalar?>>();
                    foreach (var environment in fallthroughEnvironments)
                    {
                        var condition = TryEvaluateContractLiteral(child.Condition, environment);
                        if (condition is { Kind: ContractScalarKind.Bool } knownBool)
                        {
                            if (!knownBool.BoolValue)
                            {
                                nextFallthrough.Add(environment);
                                continue;
                            }

                            var branchEnvironments = new List<Dictionary<string, ContractScalar?>>
                            {
                                new(environment, StringComparer.Ordinal)
                            };
                            var branchReturns = new List<ContractReturnCandidate>();
                            if (!AnalyzeContractBlock(child.Block, branchEnvironments, branchReturns, captured))
                                return false;
                            returns.AddRange(branchReturns);
                            postIfEnvironments.AddRange(branchEnvironments);
                            continue;
                        }

                        // 条件未知：分支可能执行也可能跳过，两条路径都要保守跟踪。
                        var possibleBranchEnvironments = new List<Dictionary<string, ContractScalar?>>
                        {
                            new(environment, StringComparer.Ordinal)
                        };
                        var possibleBranchReturns = new List<ContractReturnCandidate>();
                        if (!AnalyzeContractBlock(child.Block, possibleBranchEnvironments, possibleBranchReturns, captured))
                            return false;
                        returns.AddRange(possibleBranchReturns);
                        postIfEnvironments.AddRange(possibleBranchEnvironments);
                        nextFallthrough.Add(new Dictionary<string, ContractScalar?>(environment, StringComparer.Ordinal));
                    }

                    fallthroughEnvironments = nextFallthrough;
                    if (fallthroughEnvironments.Count == 0)
                        break;
                }

                if (fallthroughEnvironments.Count > 0)
                {
                    if (ifStatement.ElseBlock is not null)
                    {
                        foreach (var environment in fallthroughEnvironments)
                        {
                            var elseEnvironments = new List<Dictionary<string, ContractScalar?>>
                            {
                                new(environment, StringComparer.Ordinal)
                            };
                            var elseReturns = new List<ContractReturnCandidate>();
                            if (!AnalyzeContractBlock(ifStatement.ElseBlock, elseEnvironments, elseReturns, captured))
                                return false;
                            returns.AddRange(elseReturns);
                            postIfEnvironments.AddRange(elseEnvironments);
                        }
                    }
                    else
                    {
                        postIfEnvironments.AddRange(fallthroughEnvironments);
                    }
                }

                environments.Clear();
                environments.AddRange(postIfEnvironments);
                return true;
            }

            case BlockStatement nested:
            {
                var nextEnvironments = new List<Dictionary<string, ContractScalar?>>();
                foreach (var environment in environments)
                {
                    var branchEnvs = new List<Dictionary<string, ContractScalar?>>
                    {
                        new(environment, StringComparer.Ordinal)
                    };
                    var branchReturns = new List<ContractReturnCandidate>();
                    if (!AnalyzeContractBlock(nested, branchEnvs, branchReturns, captured))
                        return false;
                    returns.AddRange(branchReturns);
                    nextEnvironments.AddRange(branchEnvs);
                }
                environments.Clear();
                environments.AddRange(nextEnvironments);
                return true;
            }

            case ThrowStatement:
            case BreakStatement:
            case ContinueStatement:
                environments.Clear();
                return true;

            case FuncRunStatement:
                // 纯表达式语句不改变本地已知值；保守地把所有已记录变量标为未知。
                foreach (var environment in environments)
                {
                    foreach (var key in environment.Keys.ToList())
                        environment[key] = null;
                }
                return true;

            default:
                return false;
        }
    }

    private static ContractScalar? EvaluateContractComparison(LangParser.LangTokenType op,
        ContractScalar left, ContractScalar right)
    {
        if (left.Kind == ContractScalarKind.Bool)
        {
            if (op is not (LangParser.LangTokenType.Equals or LangParser.LangTokenType.NotEquals))
                return null;
            var equal = left.BoolValue == right.BoolValue;
            return ContractScalar.FromBool(op == LangParser.LangTokenType.Equals ? equal : !equal);
        }

        return op switch
        {
            LangParser.LangTokenType.LessThan => ContractScalar.FromBool(left.IntValue < right.IntValue),
            LangParser.LangTokenType.LessThanEquals => ContractScalar.FromBool(left.IntValue <= right.IntValue),
            LangParser.LangTokenType.GreaterThan => ContractScalar.FromBool(left.IntValue > right.IntValue),
            LangParser.LangTokenType.GreaterThanEquals => ContractScalar.FromBool(left.IntValue >= right.IntValue),
            LangParser.LangTokenType.Equals => ContractScalar.FromBool(left.IntValue == right.IntValue),
            LangParser.LangTokenType.NotEquals => ContractScalar.FromBool(left.IntValue != right.IntValue),
            _ => null
        };
    }

    private static ContractScalar? TryEvaluateContractLiteral(LangExpression? expression,
        IReadOnlyDictionary<string, ContractScalar?>? environment = null)
    {
        switch (expression)
        {
            case ScalarLiteralExpression { Kind: LiteralKind.Int, LiteralValue: int intValue }:
                return ContractScalar.FromInt(intValue);
            case ScalarLiteralExpression { Kind: LiteralKind.Bool, LiteralValue: bool boolValue }:
                return ContractScalar.FromBool(boolValue);
            case LangId id:
                return environment is not null && environment.TryGetValue(id.IdName, out var bound) ? bound : null;
            case ChainedComparisonExpression chain:
            {
                var previous = TryEvaluateContractLiteral(chain.Operands[0], environment);
                if (previous is null) return null;
                for (var index = 0; index < chain.Operators.Count; index++)
                {
                    var right = TryEvaluateContractLiteral(chain.Operands[index + 1], environment);
                    if (right is null || previous.Value.Kind != right.Value.Kind) return null;
                    var comparison = EvaluateContractComparison(chain.Operators[index], previous.Value, right.Value);
                    if (comparison is not { Kind: ContractScalarKind.Bool } boolComparison) return null;
                    if (!boolComparison.BoolValue) return ContractScalar.FromBool(false);
                    previous = right;
                }

                return ContractScalar.FromBool(true);
            }
            case Operation { Left: null, Opera: LangParser.LangTokenType.Minus } unary:
            {
                var operand = TryEvaluateContractLiteral(unary.Right, environment);
                if (operand is not { Kind: ContractScalarKind.Int } value || value.IntValue == int.MinValue)
                    return null;
                return ContractScalar.FromInt(-value.IntValue);
            }
            case Operation { Left: null, Opera: LangParser.LangTokenType.Not or LangParser.LangTokenType.Exclamation } unary:
            {
                var operand = TryEvaluateContractLiteral(unary.Right, environment);
                return operand is { Kind: ContractScalarKind.Bool } boolOperand
                    ? ContractScalar.FromBool(!boolOperand.BoolValue)
                    : null;
            }
            case Operation
            {
                Left: not null,
                Right: not null,
                Opera: LangParser.LangTokenType.And or LangParser.LangTokenType.Or
            } logical:
            {
                var left = TryEvaluateContractLiteral(logical.Left, environment);
                if (left is not { Kind: ContractScalarKind.Bool } leftBool)
                    return null;
                if (logical.Opera == LangParser.LangTokenType.And && !leftBool.BoolValue)
                    return ContractScalar.FromBool(false);
                if (logical.Opera == LangParser.LangTokenType.Or && leftBool.BoolValue)
                    return ContractScalar.FromBool(true);
                var right = TryEvaluateContractLiteral(logical.Right, environment);
                if (right is not { Kind: ContractScalarKind.Bool } rightBool)
                    return null;
                return ContractScalar.FromBool(rightBool.BoolValue);
            }
            case Operation
            {
                Left: not null,
                Right: not null,
                Opera: LangParser.LangTokenType.LessThan or LangParser.LangTokenType.LessThanEquals
                    or LangParser.LangTokenType.GreaterThan or LangParser.LangTokenType.GreaterThanEquals
                    or LangParser.LangTokenType.Equals or LangParser.LangTokenType.NotEquals
            } comparison:
            {
                var left = TryEvaluateContractLiteral(comparison.Left, environment);
                var right = TryEvaluateContractLiteral(comparison.Right, environment);
                if (left is null || right is null || left.Value.Kind != right.Value.Kind)
                    return null;
                if (left.Value.Kind == ContractScalarKind.Bool)
                {
                    if (comparison.Opera is not (LangParser.LangTokenType.Equals or LangParser.LangTokenType.NotEquals))
                        return null;
                    var equal = left.Value.BoolValue == right.Value.BoolValue;
                    return ContractScalar.FromBool(
                        comparison.Opera == LangParser.LangTokenType.Equals ? equal : !equal);
                }

                var leftInt = left.Value.IntValue;
                var rightInt = right.Value.IntValue;
                return comparison.Opera switch
                {
                    LangParser.LangTokenType.LessThan => ContractScalar.FromBool(leftInt < rightInt),
                    LangParser.LangTokenType.LessThanEquals => ContractScalar.FromBool(leftInt <= rightInt),
                    LangParser.LangTokenType.GreaterThan => ContractScalar.FromBool(leftInt > rightInt),
                    LangParser.LangTokenType.GreaterThanEquals => ContractScalar.FromBool(leftInt >= rightInt),
                    LangParser.LangTokenType.Equals => ContractScalar.FromBool(leftInt == rightInt),
                    _ => ContractScalar.FromBool(leftInt != rightInt)
                };
            }
            case Operation
            {
                Left: not null,
                Right: not null,
                Opera: LangParser.LangTokenType.Plus or LangParser.LangTokenType.Minus
                    or LangParser.LangTokenType.Star
            } binary:
            {
                var left = TryEvaluateContractLiteral(binary.Left, environment);
                var right = TryEvaluateContractLiteral(binary.Right, environment);
                if (left is not { Kind: ContractScalarKind.Int } l || right is not { Kind: ContractScalarKind.Int } r)
                    return null;
                try
                {
                    checked
                    {
                        return ContractScalar.FromInt(binary.Opera switch
                        {
                            LangParser.LangTokenType.Plus => l.IntValue + r.IntValue,
                            LangParser.LangTokenType.Minus => l.IntValue - r.IntValue,
                            _ => l.IntValue * r.IntValue
                        });
                    }
                }
                catch (OverflowException)
                {
                    return null;
                }
            }
            default:
                return null;
        }
    }
}
