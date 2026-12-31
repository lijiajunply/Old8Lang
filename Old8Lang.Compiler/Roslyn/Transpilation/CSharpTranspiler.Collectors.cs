using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void CollectLockedNames(OldStatement statement)
    {
        switch (statement)
        {
            case BlockStatement block:
                foreach (var child in block.ImportStatements.Concat(block.OtherStatements)) CollectLockedNames(child);
                break;
            case SetStatement set:
                if (set.Id is { } id && set.Value is LangExpression value)
                {
                    if (TryGetLockArgument(value, out var lockedName))
                    {
                        _lockedNames.Add(lockedName);
                        _lockedWrappers.Add(id.IdName);
                    }
                    else if (value is CallExpression { Id.IdName: "lock" or "Lock" })
                    {
                        _lockedWrappers.Add(id.IdName);
                    }
                }

                break;
            case FuncRunStatement { Expression: { } expression }:
                CollectLockedNames(expression);
                break;
            case IfStatement ifStatement:
                foreach (var child in ifStatement.Children) CollectLockedNames(child.Block);
                if (ifStatement.ElseBlock is not null) CollectLockedNames(ifStatement.ElseBlock);
                break;
            case WhileStatement whileStatement:
                CollectLockedNames(whileStatement.Block);
                break;
            case ForStatement forStatement:
                CollectLockedNames(forStatement.Block);
                break;
            case ForInStatement forIn:
                CollectLockedNames(forIn.Body);
                break;
            case FuncInit func:
                CollectLockedNames(func.Body);
                break;
            case AsyncFuncInit asyncFunc:
                CollectLockedNames(asyncFunc.Body);
                break;
            case TryStatement tryStatement:
                CollectLockedNames(tryStatement.TryBlock);
                foreach (var clause in tryStatement.CatchClauses) CollectLockedNames(clause.Body);
                if (tryStatement.ElseBlock is not null) CollectLockedNames(tryStatement.ElseBlock);
                if (tryStatement.FinallyBlock is not null) CollectLockedNames(tryStatement.FinallyBlock);
                break;
        }
    }

    private void CollectLockedNames(LangExpression expression)
    {
        if (TryGetLockArgument(expression, out var lockedName))
        {
            _lockedNames.Add(lockedName);
        }
    }

    private static bool TryGetLockArgument(LangExpression expression, out string lockedName)
    {
        lockedName = string.Empty;
        LangExpression? argument = expression switch
        {
            CallExpression call when call.Id.IdName is "lock" or "Lock" => call.Arguments.FirstOrDefault(),
            FunctionCallExpression { FunctionExpression: LangId { IdName: "lock" or "Lock" } } call =>
                call.Arguments.FirstOrDefault(),
            Instance instance when instance.Id.IdName is "lock" or "Lock" => instance.Ids.FirstOrDefault(),
            _ => null
        };
        if (argument is LangId id)
        {
            lockedName = id.IdName;
            return true;
        }

        return false;
    }

    private void CollectDeletedNames(OldStatement statement) => CollectDeletedNamesFromNode(statement);

    private void CollectDeletedNames(LangExpression expression) => CollectDeletedNamesFromNode(expression);

    private void CollectDeletedNamesFromNode(object root)
    {
        var stack = new Stack<object>();
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!visited.Add(node)) continue;
            if (node is DelStatement del)
            {
                _deletedNames.Add(del.Id.IdName);
                continue;
            }

            if (node is LambdaExpression lambda)
            {
                if (lambda.Body is not null) stack.Push(lambda.Body);
                continue;
            }

            foreach (var child in AstNodeTraversal.EnumerateChildren(node))
                stack.Push(child);
        }
    }
}
