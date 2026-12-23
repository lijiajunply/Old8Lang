using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Syntax;

namespace Old8Lang.Semantic;

internal sealed partial class StaticSemanticAnalyzer
{
    private readonly HashSet<string> _checkedContractCallSites = new(StringComparer.Ordinal);

    private void AnalyzeContracts()
    {
        if (!IsDynamic) PrepareContractFacts();
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var classes = new List<ClassSyntax>();

        try
        {
            LoopInvariantScopeValidator.Validate(_options.Ast);
        }
        catch (Old8Exception ex)
        {
            ReportContractBindingFailure(ex, _options.Ast.Position);
        }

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

            case WhileStatement whileStatement:
                try
                {
                    LoopInvariantValidator.Validate(whileStatement);
                }
                catch (Old8Exception ex)
                {
                    ReportContractBindingFailure(ex, whileStatement.Position);
                }

                break;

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
        BoundClassContract? classContract = null;
        try
        {
            classContract = ContractBinder.BindClass(syntax);
        }
        catch (Old8Exception ex)
        {
            ReportContractBindingFailure(ex, syntax.Position);
        }

        if (classContract is { HasInvariants: true })
            CheckContractClassInvariantsStatically(syntax, classContract);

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
        if (_diagnostics.Any(diagnostic =>
                diagnostic.Code == StaticDiagnosticCodes.ContractDeclarationInvalid &&
                diagnostic.Line == line && diagnostic.Column == column &&
                string.Equals(diagnostic.Message, message, StringComparison.Ordinal)))
            return;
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
        if (IsDynamic || InTrial || _flow.ContractUnreachable || fn.Uri != _uri || fn.ContractSyntax.ContractClauses.Count == 0)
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
            if (evaluation.Failed ||
                (evaluation.Known && evaluation.Value.Kind == ContractScalarKind.Bool &&
                 !evaluation.Value.BoolValue))
            {
                var reason = evaluation.FailureMessage is null ? "" : $"（{evaluation.FailureMessage}）";
                Report(StaticDiagnosticCodes.ContractPreconditionViolation,
                    $"调用 '{contract.FunctionName}' 确定违反第 {clause.OverallIndex} 条 requires 前置条件：{clause.Text}{reason}",
                    position,
                    "contract",
                    related: [MakeContractRelated(clause.Position, $"requires 子句位置（第 {clause.KindIndex} 条）")]);
                break;
            }
        }
    }

    private ContractScalar?[] BuildContractCallValues(
        FunctionDecl fn,
        BoundFunctionContract contract,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments)
    {
        var values = new ContractScalar?[contract.Parameters.Count];
        for (var i = 0; i < arguments.Count && i < values.Length; i++)
        {
            values[i] = TryEvaluateContractLiteral(arguments[i], _flow.KnownScalars);
        }

        foreach (var named in namedArguments)
        {
            for (var i = 0; i < fn.Parameters.Count && i < values.Length; i++)
            {
                if (string.Equals(fn.Parameters[i].IdName, named.Name, StringComparison.Ordinal))
                {
                    values[i] = TryEvaluateContractLiteral(named.Value, _flow.KnownScalars);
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

    private void CheckContractClassInvariantsStatically(ClassSyntax syntax, BoundClassContract contract)
    {
        // 仅对没有显式 init（默认构造直接采用字段初始化值）且字段初值为已知字面量的类做确定性检查。
        foreach (var statement in syntax.Body.ImportStatements.Concat(syntax.Body.OtherStatements))
        {
            if (statement is ClassFuncInitStatement { Function.Id.IdName: "init" } or
                FuncInit { Syntax.Id.IdName: "init" })
                return;
        }

        var fieldValues = new Dictionary<string, ContractScalar>(StringComparer.Ordinal);
        foreach (var statement in syntax.Body.ImportStatements.Concat(syntax.Body.OtherStatements))
        {
            if (statement is ClassFieldSetStatement fieldSet &&
                TryEvaluateContractLiteral(fieldSet.Value) is { } scalar)
            {
                fieldValues[fieldSet.Id.IdName] = scalar;
            }
            else if (statement is SetStatement { Id: { } id } set &&
                     TryEvaluateContractLiteral(set.Value) is { } setScalar)
            {
                fieldValues[id.IdName] = setScalar;
            }
        }

        foreach (var clause in contract.Invariants)
        {
            var evaluation = ContractEvaluator.Evaluate(clause.Predicate,
                parameters: null,
                result: null,
                fields: name => fieldValues.TryGetValue(name, out var value) ? value : null);
            if (evaluation.Failed ||
                (evaluation.Known && evaluation.Value.Kind == ContractScalarKind.Bool &&
                 !evaluation.Value.BoolValue))
            {
                var reason = evaluation.FailureMessage is null ? "" : $"（{evaluation.FailureMessage}）";
                Report(StaticDiagnosticCodes.ContractInvariantViolation,
                    $"类 '{syntax.ClassName}' 的默认字段初值确定违反第 {clause.OverallIndex} 条 invariant：{clause.Text}{reason}",
                    clause.Position,
                    "contract");
                break;
            }
        }
    }

    private StaticRelatedLocation MakeContractRelated(SourcePosition position, string message) =>
        new(_uri, Math.Max(1, position.Line), Math.Max(0, position.Column),
            Math.Max(1, position.Line), Math.Max(0, position.Column), message);
}
