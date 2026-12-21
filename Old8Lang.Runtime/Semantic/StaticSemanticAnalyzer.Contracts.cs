using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler;
using Old8Lang.Error;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Syntax;
using Old8Lang.Semantic;

namespace Old8Lang.Semantic;

internal sealed partial class StaticSemanticAnalyzer
{
    private readonly HashSet<string> _checkedContractCallSites = new(StringComparer.Ordinal);

    private void AnalyzeContracts()
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var classes = new List<ClassSyntax>();

        VisitContractNode(_options.Ast, visited, classes);
        CheckDerivedInvariantClasses(classes);
    }

    private void VisitContractNode(object? node, HashSet<object> visited, List<ClassSyntax> classes)
    {
        if (node is null || node is string || !visited.Add(node))
        {
            return;
        }

        switch (node)
        {
            case ClassInit classInit:
                ProcessContractClass(classInit.Syntax, visited, classes);
                return;

            case ClassSyntax classSyntax:
                ProcessContractClass(classSyntax, visited, classes);
                return;

            case FunctionSyntax functionSyntax:
                if (functionSyntax.ContractClauses.Count > 0)
                {
                    try
                    {
                        var contract = ContractBinder.GetOrBindFunction(functionSyntax);
                        if (contract is null)
                        {
                            return;
                        }
                    }
                    catch (Old8Exception ex)
                    {
                        ReportContractBindingFailure(ex, functionSyntax.Position);
                    }
                }

                break;
        }

        foreach (var child in AstTreeChildEnumerator.GetChildren(node))
        {
            if (child is IOldLangTree)
            {
                VisitContractNode(child, visited, classes);
            }
        }
    }

    private void ProcessContractClass(ClassSyntax syntax, HashSet<object> visited, List<ClassSyntax> classes)
    {
        if (!visited.Add(syntax))
        {
            return;
        }

        classes.Add(syntax);
        try
        {
            ContractBinder.BindClass(syntax);
        }
        catch (Old8Exception ex)
        {
            ReportContractBindingFailure(ex, syntax.Position);
        }

        foreach (var statement in syntax.Body.ImportStatements.Concat(syntax.Body.OtherStatements))
        {
            switch (statement)
            {
                case ClassFuncInitStatement method:
                    VisitContractNode(method.Function.Body, visited, classes);
                    break;
                case FuncInit method:
                    VisitContractNode(method.Syntax.Body, visited, classes);
                    break;
                case ClassInit nested:
                    ProcessContractClass(nested.Syntax, visited, classes);
                    break;
            }
        }
    }

    private void CheckDerivedInvariantClasses(IReadOnlyList<ClassSyntax> classes)
    {
        var invariantClasses = new HashSet<string>(StringComparer.Ordinal);
        foreach (var syntax in classes)
        {
            if (ContractBinder.TryGetCachedClass(syntax, out var contract) &&
                contract is { HasInvariants: true })
            {
                invariantClasses.Add(syntax.ClassName);
            }
        }

        if (invariantClasses.Count == 0)
        {
            return;
        }

        foreach (var syntax in classes)
        {
            if (syntax.ParentClassName is { } parent && invariantClasses.Contains(parent))
            {
                AddContractDeclarationDiagnostic(syntax.Position,
                    $"类型不变量暂不支持派生：类 '{syntax.ClassName}' 继承自带不变量的类 '{parent}'");
            }

            foreach (var reference in syntax.BaseTypeReferences)
            {
                if (invariantClasses.Contains(reference.Name))
                {
                    AddContractDeclarationDiagnostic(reference.Position,
                        $"类型不变量暂不支持派生：类 '{syntax.ClassName}' 继承自带不变量的类 '{reference.Name}'");
                }
            }
        }
    }

    private void ReportContractBindingFailure(Old8Exception exception, SourcePosition fallback)
    {
        var position = exception.Position.Line > 0 ? exception.Position : fallback;
        var message = string.IsNullOrWhiteSpace(exception.OriginalMessage)
            ? exception.Message
            : exception.OriginalMessage;
        AddContractDeclarationDiagnostic(position, message);
    }

    private void AddContractDeclarationDiagnostic(SourcePosition position, string message)
    {
        var line = Math.Max(1, position.Line);
        var column = Math.Max(0, position.Column);
        _diagnostics.Add(new StaticSemanticDiagnostic(
            StaticDiagnosticCodes.ContractDeclarationInvalid,
            StaticSemanticDiagnosticSeverity.Error,
            message,
            _uri,
            line,
            column,
            line,
            Math.Max(column + 1, ComputeDiagnosticEndColumn(line, column)),
            StaticDiagnosticSource.Name,
            "contract"));
    }

    private void CheckContractCall(
        FunctionDecl fn,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position)
    {
        if (IsDynamic || InTrial || fn.Uri != _uri || fn.ContractSyntax.ContractClauses.Count == 0)
        {
            return;
        }

        if (!ContractBinder.TryGetCachedFunction(fn.ContractSyntax, out var contract) || contract is null ||
            !contract.HasRequires)
        {
            return;
        }

        if (position.Line <= 0 && _currentStatementPosition.Line > 0)
        {
            position = _currentStatementPosition;
        }

        var key = $"{RuntimeHelpers.GetHashCode(fn.Syntax)}|{position.Line}|{position.Column}";
        if (!_checkedContractCallSites.Add(key))
        {
            return;
        }

        var values = BuildContractCallValues(fn, contract, arguments, namedArguments);
        foreach (var clause in contract.RequiresClauses)
        {
            var evaluation = ContractEvaluator.Evaluate(
                clause.Predicate,
                index => index >= 0 && index < values.Length ? values[index] : null);
            if (evaluation.Known && evaluation.Value.Kind == ContractScalarKind.Bool &&
                !evaluation.Value.BoolValue)
            {
                Report(StaticDiagnosticCodes.ContractPreconditionViolation,
                    $"调用 '{contract.FunctionName}' 确定违反第 {clause.OverallIndex} 条 requires 前置条件：{clause.Text}",
                    position,
                    "contract",
                    related: [MakeContractRelated(clause.Position, $"requires 子句位置（第 {clause.KindIndex} 条）")]);
                break;
            }
        }
    }

    private static ContractScalar?[] BuildContractCallValues(
        FunctionDecl fn,
        BoundFunctionContract contract,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments)
    {
        var values = new ContractScalar?[contract.Parameters.Count];
        for (var i = 0; i < arguments.Count && i < values.Length; i++)
        {
            values[i] = TryEvaluateContractLiteral(arguments[i]);
        }

        foreach (var named in namedArguments)
        {
            for (var i = 0; i < fn.Parameters.Count && i < values.Length; i++)
            {
                if (string.Equals(fn.Parameters[i].IdName, named.Name, StringComparison.Ordinal))
                {
                    values[i] = TryEvaluateContractLiteral(named.Value);
                    break;
                }
            }
        }

        for (var i = 0; i < fn.Parameters.Count && i < values.Length; i++)
        {
            if (values[i] is not null)
            {
                continue;
            }

            if (fn.Parameters[i].DefaultValue is { } defaultValue)
            {
                values[i] = TryEvaluateContractLiteral(defaultValue);
            }
        }

        return values;
    }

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

        // 仅对无分支、无 finally、唯一语句为 return <标量字面量> 的函数做确定性后置检查。
        if (syntax.Body.ImportStatements.Count != 0 ||
            syntax.Body.OtherStatements.Count != 1 ||
            syntax.Body.OtherStatements[0] is not ReturnStatement returnStatement)
        {
            return;
        }

        var resultScalar = TryEvaluateContractLiteral(returnStatement.Expression);
        if (resultScalar is null || resultScalar.Value.Kind != contract.ReturnKind)
        {
            return;
        }

        foreach (var clause in contract.EnsuresClauses)
        {
            var evaluation = ContractEvaluator.Evaluate(
                clause.Predicate,
                parameters: null,
                result: () => resultScalar,
                fields: null);
            if (evaluation.Known && evaluation.Value.Kind == ContractScalarKind.Bool &&
                !evaluation.Value.BoolValue)
            {
                Report(StaticDiagnosticCodes.ContractPostconditionViolation,
                    $"函数 '{contract.FunctionName}' 确定违反第 {clause.OverallIndex} 条 ensures 后置条件：{clause.Text}",
                    returnStatement.Position,
                    "contract",
                    related: [MakeContractRelated(clause.Position, $"ensures 子句位置（第 {clause.KindIndex} 条）")]);
                break;
            }
        }
    }

    private static ContractScalar? TryEvaluateContractLiteral(LangExpression? expression)
    {
        switch (expression)
        {
            case ScalarLiteralExpression { Kind: LiteralKind.Int, LiteralValue: int intValue }:
                return ContractScalar.FromInt(intValue);
            case ScalarLiteralExpression { Kind: LiteralKind.Bool, LiteralValue: bool boolValue }:
                return ContractScalar.FromBool(boolValue);
            case Operation
            {
                Left: null,
                Opera: Old8Lang.LangParser.LangTokenType.Minus,
                Right: ScalarLiteralExpression { Kind: LiteralKind.Int, LiteralValue: int negated }
            } when negated != int.MinValue:
                return ContractScalar.FromInt(-negated);
            default:
                return null;
        }
    }

    private StaticRelatedLocation MakeContractRelated(SourcePosition position, string message) =>
        new(_uri, Math.Max(1, position.Line), Math.Max(0, position.Column),
            Math.Max(1, position.Line), Math.Max(0, position.Column), message);
}
