using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Semantic;

namespace Old8Lang.Runtime.Contracts;

/// <summary>循环不变量的词法作用域及同步函数上下文校验。</summary>
internal static class LoopInvariantScopeValidator
{
    public static void Validate(BlockStatement program)
    {
        var scopes = new List<HashSet<string>> { new(StringComparer.Ordinal) };
        ValidateBlock(program, scopes, insideAsyncOrGenerator: false, pushScope: false);
    }

    private static void ValidateBlock(BlockStatement block, List<HashSet<string>> scopes,
        bool insideAsyncOrGenerator, bool pushScope)
    {
        if (pushScope) scopes.Add(new HashSet<string>(StringComparer.Ordinal));
        try
        {
            foreach (var statement in block.ImportStatements)
                ValidateStatement(statement, scopes, insideAsyncOrGenerator);
            foreach (var statement in block.OtherStatements)
                ValidateStatement(statement, scopes, insideAsyncOrGenerator);
        }
        finally
        {
            if (pushScope) scopes.RemoveAt(scopes.Count - 1);
        }
    }

    private static void ValidateFunction(FunctionSyntax syntax, bool inheritedForbidden = false)
    {
        var parameters = new HashSet<string>(syntax.Parameters.Select(static p => p.IdName),
            StringComparer.Ordinal);
        var localScopes = new List<HashSet<string>> { parameters };
        var forbidden = syntax.IsAsync || ContainsYield(syntax.Body) || inheritedForbidden;
        ValidateBlock(syntax.Body, localScopes, forbidden, pushScope: false);
    }

    private static bool ContainsYield(BlockStatement block)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        return ContainsYieldNode(block, visited);
    }

    private static bool ContainsYieldNode(object? node, HashSet<object> visited)
    {
        if (node is null || node is string || !visited.Add(node)) return false;
        if (node is YieldStatement) return true;
        if (node is LambdaExpression or FunctionSyntax) return false;
        foreach (var child in AstTreeChildEnumerator.GetChildren(node))
        {
            if (ContainsYieldNode(child, visited)) return true;
        }

        return false;
    }

    private static void ValidateStatement(OldStatement statement, List<HashSet<string>> scopes,
        bool insideAsyncOrGenerator)
    {
        switch (statement)
        {
            case BlockStatement block:
                ValidateBlock(block, scopes, insideAsyncOrGenerator, pushScope: true);
                return;

            case SetStatement set:
                ValidateExpression(set.Value, scopes, insideAsyncOrGenerator);
                if (set.Id is { } id && !string.IsNullOrEmpty(id.IdName) &&
                    !id.IdName.StartsWith("<>__o8_compound_", StringComparison.Ordinal) &&
                    id.IdName != "_")
                {
                    scopes[^1].Add(id.IdName);
                }
                return;

            case FuncInit function:
                ValidateFunction(function.Syntax, insideAsyncOrGenerator);
                return;

            case AsyncFuncInit asyncFunction:
                ValidateFunction(asyncFunction.Syntax, inheritedForbidden: true);
                return;

            case ClassInit classInit:
                foreach (var member in classInit.Syntax.Body.ImportStatements.Concat(
                             classInit.Syntax.Body.OtherStatements))
                {
                    if (member is ClassFuncInitStatement method)
                        ValidateFunction(method.Function);
                    else if (member is FuncInit nestedFunction)
                        ValidateFunction(nestedFunction.Syntax);
                    else if (member is AsyncFuncInit asyncFunction)
                        ValidateFunction(asyncFunction.Syntax, inheritedForbidden: true);
                }
                return;

            case WhileStatement loop:
                if (loop.Invariants.Count > 0 && insideAsyncOrGenerator)
                {
                    throw new ContractDeclarationError(loop.Invariants[0].Position,
                        "异步函数与生成器内不支持 while 循环不变量");
                }

                ValidateExpression(loop.Condition, scopes, insideAsyncOrGenerator);
                foreach (var clause in loop.Invariants)
                {
                    LoopInvariantValidator.ValidatePredicate(clause.Predicate, clause.Position);
                    ValidateInvariantIdentifiers(clause.Predicate, scopes);
                }

                if (loop.Block is BlockStatement loopBlock)
                    ValidateBlock(loopBlock, scopes, insideAsyncOrGenerator, pushScope: true);
                else
                    ValidateStatement(loop.Block, scopes, insideAsyncOrGenerator);
                return;

            case IfStatement ifStatement:
                foreach (var child in ifStatement.Children)
                {
                    ValidateExpression(child.Condition, scopes, insideAsyncOrGenerator);
                    ValidateBlock(child.Block, scopes, insideAsyncOrGenerator, pushScope: true);
                }

                if (ifStatement.ElseBlock is not null)
                    ValidateBlock(ifStatement.ElseBlock, scopes, insideAsyncOrGenerator, pushScope: true);
                return;

            case ForStatement forStatement:
                scopes.Add(new HashSet<string>(StringComparer.Ordinal));
                try
                {
                    ValidateStatement(forStatement.Init, scopes, insideAsyncOrGenerator);
                    ValidateExpression(forStatement.Condition, scopes, insideAsyncOrGenerator);
                    ValidateStatement(forStatement.Operation, scopes, insideAsyncOrGenerator);
                    ValidateBlock(forStatement.Block, scopes, insideAsyncOrGenerator, pushScope: true);
                }
                finally
                {
                    scopes.RemoveAt(scopes.Count - 1);
                }
                return;

            case ForInStatement forIn:
                ValidateForInScope(forIn.Ids, forIn.Expression, forIn.Filter, forIn.Body, scopes,
                    insideAsyncOrGenerator);
                return;

            case AsyncForInStatement asyncForIn:
                ValidateForInScope(asyncForIn.Ids, asyncForIn.Expression, asyncForIn.Filter, asyncForIn.Body,
                    scopes, insideAsyncOrGenerator);
                return;

            case TryStatement tryStatement:
                ValidateBlock(tryStatement.TryBlock, scopes, insideAsyncOrGenerator, pushScope: true);
                foreach (var catchClause in tryStatement.CatchClauses)
                {
                    scopes.Add(new HashSet<string>(StringComparer.Ordinal));
                    try
                    {
                        if (catchClause.BoundName is { Length: > 0 } name) scopes[^1].Add(name);
                        if (catchClause.Filter is not null)
                            ValidateExpression(catchClause.Filter, scopes, insideAsyncOrGenerator);
                        ValidateBlock(catchClause.Body, scopes, insideAsyncOrGenerator, pushScope: false);
                    }
                    finally
                    {
                        scopes.RemoveAt(scopes.Count - 1);
                    }
                }

                if (tryStatement.ElseBlock is not null)
                    ValidateBlock(tryStatement.ElseBlock, scopes, insideAsyncOrGenerator, pushScope: true);
                if (tryStatement.FinallyBlock is not null)
                    ValidateBlock(tryStatement.FinallyBlock, scopes, insideAsyncOrGenerator, pushScope: true);
                return;

            case UsingStatement usingStatement:
                ValidateExpression(usingStatement.ResourceExpression, scopes, insideAsyncOrGenerator);
                scopes.Add(new HashSet<string>(StringComparer.Ordinal));
                try
                {
                    if (usingStatement.VariableName is { Length: > 0 } name && name != "_")
                        scopes[^1].Add(name);
                    ValidateBlock(usingStatement.BlockStatement, scopes, insideAsyncOrGenerator, pushScope: false);
                }
                finally
                {
                    scopes.RemoveAt(scopes.Count - 1);
                }
                return;

            case ReturnStatement { Expression: not null } ret:
                ValidateExpression(ret.Expression, scopes, insideAsyncOrGenerator);
                return;

            case ThrowStatement { Expression: not null } throwStatement:
                ValidateExpression(throwStatement.Expression, scopes, insideAsyncOrGenerator);
                return;

            case FuncRunStatement { Expression: not null } run:
                ValidateExpression(run.Expression, scopes, insideAsyncOrGenerator);
                return;

            default:
                foreach (var child in AstTreeChildEnumerator.GetChildren(statement))
                {
                    if (child is LangExpression expression)
                        ValidateExpression(expression, scopes, insideAsyncOrGenerator);
                    else if (child is OldStatement childStatement)
                        ValidateStatement(childStatement, scopes, insideAsyncOrGenerator);
                }
                return;
        }
    }

    private static void ValidateForInScope(IReadOnlyList<LangId> ids, LangExpression expression,
        LangExpression? filter, OldStatement body, List<HashSet<string>> scopes,
        bool insideAsyncOrGenerator)
    {
        ValidateExpression(expression, scopes, insideAsyncOrGenerator);
        scopes.Add(new HashSet<string>(StringComparer.Ordinal));
        try
        {
            foreach (var id in ids)
            {
                if (!string.IsNullOrEmpty(id.IdName) && id.IdName != "_")
                    scopes[^1].Add(id.IdName);
            }

            if (filter is not null) ValidateExpression(filter, scopes, insideAsyncOrGenerator);
            if (body is BlockStatement block)
                ValidateBlock(block, scopes, insideAsyncOrGenerator, pushScope: true);
            else
                ValidateStatement(body, scopes, insideAsyncOrGenerator);
        }
        finally
        {
            scopes.RemoveAt(scopes.Count - 1);
        }
    }

    private static void ValidateExpression(LangExpression expression, List<HashSet<string>> scopes,
        bool insideAsyncOrGenerator)
    {
        if (expression is LambdaExpression lambda)
        {
            var localScopes = new List<HashSet<string>>
            {
                new(lambda.Parameters.Select(static p => p.IdName), StringComparer.Ordinal)
            };
            ValidateBlock(lambda.Body, localScopes, lambda.IsAsync || ContainsYield(lambda.Body),
                pushScope: false);
            return;
        }

        foreach (var child in AstTreeChildEnumerator.GetChildren(expression))
        {
            if (child is LangExpression childExpression)
                ValidateExpression(childExpression, scopes, insideAsyncOrGenerator);
            else if (child is OldStatement statement)
                ValidateStatement(statement, scopes, insideAsyncOrGenerator);
        }
    }

    private static void ValidateInvariantIdentifiers(LangExpression predicate, List<HashSet<string>> scopes)
    {
        var identifiers = new List<LangId>();
        CollectIdentifiers(predicate, identifiers);
        foreach (var id in identifiers)
        {
            if (id.IdName == "_" || scopes.Any(scope => scope.Contains(id.IdName)))
                continue;
            throw new ContractDeclarationError(id.Position.Line > 0 ? id.Position : default,
                $"循环不变量只能引用循环外已绑定的局部标量或形参，'{id.IdName}' 不在允许作用域内");
        }
    }

    private static void CollectIdentifiers(LangExpression expression, List<LangId> identifiers)
    {
        if (expression is LangId id)
        {
            identifiers.Add(id);
            return;
        }

        foreach (var child in AstTreeChildEnumerator.GetChildren(expression))
        {
            if (child is LangExpression childExpression)
                CollectIdentifiers(childExpression, identifiers);
        }
    }
}
