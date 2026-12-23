using Old8Lang.AST.Statement;
using Old8Lang.AST;

namespace Old8Lang.Semantic;

internal sealed partial class StaticSemanticAnalyzer
{
    private void AnalyzeForIn(ForInStatement forIn)
    {
        var iterableType = InferExpression(forIn.Expression);
        BeginScope();
        var scopeIdentity = CurrentScope.Identity;
        var ids = forIn.Ids;
        if (ids.Count >= 2 && iterableType.IsDict)
        {
            AddBinding(ids[0].IdName, iterableType.KeyType, false, ids[0].Position, false);
            for (var i = 1; i < ids.Count; i++)
                AddBinding(ids[i].IdName, iterableType.ValueType, false, ids[i].Position, false);
        }
        else
        {
            var elem = iterableType.IsList || iterableType.IsLazy ? iterableType.ElementType
                : iterableType.IsTuple ? MergeTypes(iterableType.ElementType, iterableType.Arguments.LastOrDefault() ?? Unknown)
                : iterableType.Name == "string" ? StaticType.Char
                : Unknown;
            AddBinding(ids[0].IdName, elem, false, ids[0].Position, false);
            for (var i = 1; i < ids.Count; i++)
                AddBinding(ids[i].IdName, Unknown, false, ids[i].Position, false);
        }

        if (forIn.Filter is not null)
        {
            InferExpression(forIn.Filter);
        }

        var entry = _flow.Clone();
        AnalyzeStatement(forIn.Body);
        var bodyFlow = _flow.Clone();
        bodyFlow.Terminated = false;
        bodyFlow.Breaks = false;
        bodyFlow.Continues = false;
        var exit = FlowState.Merge(entry, bodyFlow);
        exit.Terminated = false;
        exit.Breaks = false;
        exit.Continues = false;
        _flow.CopyFrom(exit);
        EndScope();
        foreach (var key in _flow.Variables.Keys.ToList())
        {
            if (_flow.Variables[key].ScopeIdentity == scopeIdentity)
                _flow.Variables.Remove(key);
        }
    }

    private void AnalyzeAsyncForIn(AsyncForInStatement forIn)
    {
        var iterableType = InferExpression(forIn.Expression);
        BeginScope();
        var scopeIdentity = CurrentScope.Identity;
        var elem = iterableType.IsTask ? iterableType.ElementType : iterableType;
        var element = elem.IsList || elem.IsLazy ? elem.ElementType : Unknown;
        AddBinding(forIn.Ids[0].IdName, element, false, forIn.Ids[0].Position, false);
        if (forIn.Filter is not null)
        {
            InferExpression(forIn.Filter);
        }
        var entry = _flow.Clone();
        AnalyzeStatement(forIn.Body);
        var bodyFlow = _flow.Clone();
        bodyFlow.Terminated = false;
        bodyFlow.Breaks = false;
        bodyFlow.Continues = false;
        var exit = FlowState.Merge(entry, bodyFlow);
        exit.Terminated = false;
        _flow.CopyFrom(exit);
        WithdrawProofsAfterAwait();
        EndScope();
        foreach (var key in _flow.Variables.Keys.ToList())
        {
            if (_flow.Variables[key].ScopeIdentity == scopeIdentity)
                _flow.Variables.Remove(key);
        }
    }
}
