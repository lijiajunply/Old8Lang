using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Syntax;

namespace Old8Lang.Semantic;

/// <summary>requires 静态检查使用的局部已知标量：只在取值必然成立时保留，其余情况交给运行期检查。</summary>
internal sealed partial class StaticSemanticAnalyzer
{
    /// <summary>既在模块/类级别赋值、又在某个函数内赋值的名字：任意调用都可能改写。</summary>
    private readonly HashSet<string> _sharedWrittenNames = new(StringComparer.Ordinal);
    private bool _tracksContractFacts;

    private void PrepareContractFacts()
    {
        var functionWrites = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        CollectWrittenNames(_options.Ast, _sharedWrittenNames, functionWrites, visited);
        _sharedWrittenNames.IntersectWith(functionWrites);
        _tracksContractFacts = visited.OfType<FunctionSyntax>().Any(static syntax => syntax.ContractClauses.Count > 0);
    }

    /// <summary>函数体内会被嵌套闭包读写的名字；没有规约时不做分析。</summary>
    private IReadOnlySet<string> CollectUnstableNames(BlockStatement body, IEnumerable<LangId> parameters)
    {
        if (!_tracksContractFacts) return new HashSet<string>();
        return CollectClosureNames(body, parameters);
    }

    private static HashSet<string> CollectClosureNames(BlockStatement body, IEnumerable<LangId> parameters)
    {
        var captures = new ClosureCaptureAnalyzer();
        captures.AnalyzeCaptures(body, [.. parameters.Select(static parameter => parameter.IdName)]);
        return new HashSet<string>(captures.NamesNeededByNestedClosures, StringComparer.Ordinal);
    }

    private void RecordKnownScalar(string name, LangExpression value)
    {
        var known = _tracksContractFacts && !_sharedWrittenNames.Contains(name) &&
                    !_functionStack.Any(context => context.UnstableNames.Contains(name))
            ? TryEvaluateContractLiteral(value, _flow.KnownScalars)
            : null;
        if (known is null)
            _flow.KnownScalars.Remove(name);
        else
            _flow.KnownScalars[name] = known;
    }

    private bool? EvaluateKnownCondition(LangExpression? condition) =>
        TryEvaluateContractLiteral(condition, _flow.KnownScalars) is
            { Kind: Runtime.Contracts.ContractScalarKind.Bool } known
            ? known.BoolValue
            : null;

    /// <summary>撤销语句内部可能写入的名字；循环回边、异常路径与 finally 都不能沿用旧值。</summary>
    private void ForgetWrittenScalars(object node)
    {
        if (_flow.KnownScalars.Count == 0) return;
        var written = new HashSet<string>(StringComparer.Ordinal);
        CollectWrittenNames(node, written, written, new HashSet<object>(ReferenceEqualityComparer.Instance));
        foreach (var name in written)
        {
            _flow.KnownScalars.Remove(name);
            _flow.KnownScalars.Remove(ResolveCanonical(name));
        }
    }

    /// <summary>分析控制流不按源码顺序执行一次的语句，并在前后撤销不再可靠的已知标量。</summary>
    private void AnalyzeStatement(OldStatement statement)
    {
        switch (statement)
        {
            case WhileStatement or ForStatement or ForInStatement or AsyncForInStatement or TryStatement or UsingStatement:
                ForgetWrittenScalars(statement);
                AnalyzeStatementCore(statement);
                ForgetWrittenScalars(statement);
                break;
            case DeferStatement:
                // 延迟体在退出时执行，不能使用登记时的取值。
                var registered = new Dictionary<string, Runtime.Contracts.ContractScalar?>(_flow.KnownScalars,
                    StringComparer.Ordinal);
                _flow.KnownScalars.Clear();
                AnalyzeStatementCore(statement);
                _flow.KnownScalars.Clear();
                foreach (var (name, value) in registered) _flow.KnownScalars[name] = value;
                ForgetWrittenScalars(statement);
                break;
            case SwitchStatement or SelectStatement or AsyncScopeStatement:
                _flow.KnownScalars.Clear();
                AnalyzeStatementCore(statement);
                _flow.KnownScalars.Clear();
                break;
            case SetStatement { LeftExpression: not null } or SetStatement { DestructuringPattern: not null }:
                AnalyzeStatementCore(statement);
                ForgetWrittenScalars(statement);
                break;
            default:
                AnalyzeStatementCore(statement);
                break;
        }
    }

    private static void CollectWrittenNames(object node, HashSet<string> outside, HashSet<string> insideFunction,
        HashSet<object> visited)
    {
        if (!visited.Add(node)) return;
        switch (node)
        {
            case SetStatement set:
                if (set.Id is { } id) outside.Add(id.IdName);
                if (set.DestructuringPattern is { } pattern)
                {
                    foreach (var target in pattern.Targets) outside.Add(target.Name);
                    outside.Add(pattern.Rest.Name);
                }

                if (set.LeftExpression is not (null or Operation or IndexExpression or NestedIndexExpression))
                    CollectIdentifiers(set.LeftExpression, outside);
                break;
            case ClassFieldSetStatement field:
                outside.Add(field.Id.IdName);
                break;
            case PostfixUpdateExpression postfix:
                outside.Add(postfix.Target.IdName);
                break;
            case DelStatement { Id: { } deleted }:
                outside.Add(deleted.IdName);
                break;
            case ForInStatement forIn:
                foreach (var binding in forIn.Ids) outside.Add(binding.IdName);
                break;
            case FuncInit or AsyncFuncInit or ClassFuncInitStatement or ExtensionDeclaration or LambdaExpression
                or FunctionSyntax:
                outside = insideFunction;
                break;
        }

        foreach (var child in AstTreeChildEnumerator.GetChildren(node, ExpandSyntaxModel))
            CollectWrittenNames(child, outside, insideFunction, visited);
    }

    private static void CollectPostfixTargets(object node, HashSet<string> names, HashSet<object>? visited = null)
    {
        visited ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (!visited.Add(node)) return;
        if (node is PostfixUpdateExpression postfix) names.Add(postfix.Target.IdName);
        foreach (var child in AstTreeChildEnumerator.GetChildren(node, ExpandSyntaxModel))
            CollectPostfixTargets(child, names, visited);
    }

    private static void CollectIdentifiers(LangExpression expression, HashSet<string> names)
    {
        if (expression is LangId id) names.Add(id.IdName);
        foreach (var child in AstTreeChildEnumerator.GetChildren(expression))
        {
            if (child is LangExpression nested) CollectIdentifiers(nested, names);
        }
    }

    /// <summary>展开不属于语法树接口的语法模型（函数模型、catch 子句、匹配分支等）。</summary>
    private static IEnumerable<object>? ExpandSyntaxModel(object value) =>
        value is FunctionSyntax or ClassSyntax or CatchClause or MatchCase or SelectCase or IfChild or NamedArgument
            ? [value]
            : null;
}
