using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Execution;

/// <summary>把 await using 降为既有 try/catch/finally、await 与协议校验节点，统一三后端清理与聚合。</summary>
public static class AwaitUsingLowering
{
    private static int _counter;

    public static IReadOnlyList<OldStatement> Lower(UsingStatement node)
    {
        var position = node.Position;
        var id = Interlocked.Increment(ref _counter);
        var userVariableName = node.VariableName is not null and not "_"
            ? node.VariableName
            : null;
        var resourceTempName = $"__await_using_resource_{id}";
        var resourceId = new LangId(resourceTempName, position: position);
        var userVariableId = userVariableName is null ? null : new LangId(userVariableName, position: position);
        var pendingName = $"__await_using_pending_{id}";
        var pendingId = new LangId(pendingName, position: position);
        var bodyErrorId = new LangId($"__await_using_body_error_{id}", position: position);
        var cleanupErrorId = new LangId($"__await_using_cleanup_error_{id}", position: position);
        var disposeTaskName = $"__await_using_dispose_{id}";
        var disposeTaskId = new LangId(disposeTaskName, position: position);

        var validate = new AwaitUsingValidateExpression(node.ResourceExpression, position);
        var acquire = new SetStatement(resourceId, validate, position);
        var bindUserVariable = userVariableId is null
            ? null
            : new SetStatement(userVariableId, new LangId(resourceTempName, position: position), position)
            {
                IsLocalDeclaration = true
            };
        var failed = new LangId($"__await_using_failed_{id}", position: position);
        var clearFailure = new SetStatement(failed, new ScalarLiteralExpression(LiteralSyntax.Bool(false, position)), position);
        var clearPending = new SetStatement(pendingId, new ScalarLiteralExpression(LiteralSyntax.Null(position)), position);

        var bodyBlock = new BlockStatement(
            [.. node.BlockStatement.ImportStatements, .. node.BlockStatement.OtherStatements], position);
        var innerCatchBody = new BlockStatement(new List<IOldLangTree>
        {
            new SetStatement(pendingId, bodyErrorId, position),
            new SetStatement(failed, new ScalarLiteralExpression(LiteralSyntax.Bool(true, position)), position)
        }, position);
        var innerCatch = new CatchClause([], CatchBindingKind.Named, bodyErrorId, null, innerCatchBody,
            position, position);
        var innerTry = new TryStatement(bodyBlock, [innerCatch], null, null, position);
        var outerTryBlock = new BlockStatement(new List<IOldLangTree> { innerTry }, position);

        var disposeCall = new Operation(
            resourceId,
            LangTokenType.Dot,
            new Instance(new LangId("DisposeAsync", position: position), [], position),
            position);
        var awaitDispose = new AwaitExpression(disposeCall, position) { IgnoreCancellation = true };
        var disposeBlock = new BlockStatement(new List<IOldLangTree>
        {
            new SetStatement(disposeTaskId, awaitDispose, position)
        }, position);

        var combineBlock = new BlockStatement(new List<IOldLangTree>
        {
            new FuncRunStatement(new AwaitUsingCombineExpression(pendingId, cleanupErrorId, position), position)
        }, position);
        var rethrowCleanupBlock = new BlockStatement(new List<IOldLangTree>
        {
            new FuncRunStatement(new AwaitUsingRethrowExpression(cleanupErrorId, position), position)
        }, position);
        var cleanupCatchBody = new BlockStatement(new List<IOldLangTree>
        {
            new IfStatement(new IfChild(failed, combineBlock, position), [], rethrowCleanupBlock, position)
        }, position);
        var cleanupCatch = new CatchClause([], CatchBindingKind.Named, cleanupErrorId, null, cleanupCatchBody,
            position, position);
        var cleanupTry = new TryStatement(disposeBlock, [cleanupCatch], null, null, position);

        var rethrowPendingBlock = new BlockStatement(new List<IOldLangTree>
        {
            new FuncRunStatement(new AwaitUsingRethrowExpression(pendingId, position), position)
        }, position);
        var rethrowPending = new IfStatement(new IfChild(failed, rethrowPendingBlock, position),
            [], null, position);

        var cleanupBody = new BlockStatement(new List<IOldLangTree> { cleanupTry, rethrowPending }, position);
        var outerTry = new TryStatement(outerTryBlock, [], null, cleanupBody, position);
        var lowered = new List<OldStatement> { acquire };
        if (bindUserVariable is not null)
            lowered.Add(bindUserVariable);
        lowered.Add(clearPending);
        lowered.Add(clearFailure);
        lowered.Add(outerTry);

        // 用独立的子作用域承载资源变量，退出后恢复外层同名绑定且不生成 del 二次删除。
        var scopedBlock = new BlockStatement(lowered, position);
        var scopeGuard = new IfStatement(
            new IfChild(new ScalarLiteralExpression(LiteralSyntax.Bool(true, position)), scopedBlock, position),
            [], null, position);
        return [scopeGuard];
    }
}
