using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;

namespace Old8Lang.Error;

/// <summary>
/// try 成功分支（else）的确定赋值检查：try 内新建、但并非所有正常落底路径都赋值的局部变量，
/// 在 else 中读取时报告语义错误。三种执行模式与 LSP 共用这一份分析。
/// </summary>
public static class TryElseDefiniteAssignmentValidator
{
    private static readonly Assembly SyntaxAssembly = typeof(OldStatement).Assembly;

    private static readonly HashSet<string> IgnoredNames =
        new(StringComparer.Ordinal) { "_", "this", "super", "true", "false", "null" };

    private static readonly ConditionalWeakTable<TryStatement, HashSet<string>> ElseVisibleNames = new();

    private static readonly IReadOnlySet<string> EmptyVisibleNames = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// 某条 try 成功分支里可读的、try 内新建的局部名集合（各正常落底路径都已赋值）。
    /// 未分析过的节点返回 false，调用方可退回按运行时捕获结果处理。
    /// </summary>
    public static bool TryGetElseVisibleNames(TryStatement statement, out IReadOnlySet<string> names)
    {
        if (ElseVisibleNames.TryGetValue(statement, out var found))
        {
            names = found;
            return true;
        }

        names = EmptyVisibleNames;
        return false;
    }

    /// <summary>
    /// 校验整棵程序；发现首个错误时抛出 <see cref="SemanticError"/>，定位到读取处的标识符。
    /// </summary>
    public static void Validate(BlockStatement program)
    {
        ArgumentNullException.ThrowIfNull(program);

        var errors = new List<SemanticError>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        AnalyzeBlock(program, known, errors);

        if (errors.Count > 0)
        {
            throw errors[0];
        }
    }

    private static void AnalyzeBlock(BlockStatement block, HashSet<string> known, List<SemanticError> errors)
    {
        foreach (var statement in EnumerateStatements(block))
        {
            AnalyzeStatement(statement, known, errors);
            CollectAssignedNames(statement, known);
        }
    }

    private static void AnalyzeStatement(OldStatement statement, HashSet<string> known, List<SemanticError> errors)
    {
        switch (statement)
        {
            case FuncInit { Syntax.IsDeclarationOnly: false } func:
                AnalyzeFunctionBody(func.Syntax, known, errors);
                return;
            case AsyncFuncInit { Syntax.IsDeclarationOnly: false } asyncFunc:
                AnalyzeFunctionBody(asyncFunc.Syntax, known, errors);
                return;
            case ClassInit classInit:
                AnalyzeClassBody(classInit.Syntax, known, errors);
                return;
            case TryStatement tryStatement:
                ValidateTry(tryStatement, known, errors);
                return;
            case IfStatement ifStatement:
                foreach (var child in ifStatement.Children)
                {
                    AnalyzeBlock(child.Block, new HashSet<string>(known, StringComparer.Ordinal), errors);
                }

                if (ifStatement.ElseBlock is not null)
                {
                    AnalyzeBlock(ifStatement.ElseBlock, new HashSet<string>(known, StringComparer.Ordinal), errors);
                }

                return;
            case BlockStatement nestedBlock:
                AnalyzeBlock(nestedBlock, new HashSet<string>(known, StringComparer.Ordinal), errors);
                return;
            case WhileStatement whileStatement when whileStatement.Block is not null:
                AnalyzeNested(whileStatement.Block, known, errors);
                return;
            case ForStatement forStatement:
                AnalyzeStatement(forStatement.Init, known, errors);
                AnalyzeNested(forStatement.Block, known, errors);
                AnalyzeStatement(forStatement.Operation, known, errors);
                return;
            case ForInStatement forInStatement:
            {
                var loopKnown = new HashSet<string>(known, StringComparer.Ordinal);
                foreach (var id in forInStatement.Ids)
                    loopKnown.Add(id.IdName);
                AnalyzeNested(forInStatement.Body, loopKnown, errors);
                return;
            }
            case AsyncForInStatement asyncForInStatement:
            {
                var loopKnown = new HashSet<string>(known, StringComparer.Ordinal);
                foreach (var id in asyncForInStatement.Ids)
                    loopKnown.Add(id.IdName);
                AnalyzeNested(asyncForInStatement.Body, loopKnown, errors);
                return;
            }
            case SwitchStatement switchStatement:
                AnalyzeSwitchStatement(switchStatement, known, errors);
                return;
            case DeferStatement deferStatement:
                AnalyzeNested(deferStatement.Statement, known, errors);
                return;
            case UsingStatement usingStatement:
                AnalyzeBlock(usingStatement.BlockStatement, new HashSet<string>(known, StringComparer.Ordinal), errors);
                return;
        }
    }

    private static void AnalyzeNested(OldStatement? statement, HashSet<string> known, List<SemanticError> errors)
    {
        if (statement is null)
            return;

        if (statement is BlockStatement block)
        {
            AnalyzeBlock(block, new HashSet<string>(known, StringComparer.Ordinal), errors);
            return;
        }

        AnalyzeStatement(statement, new HashSet<string>(known, StringComparer.Ordinal), errors);
    }

    private static void AnalyzeSwitchStatement(SwitchStatement switchStatement, HashSet<string> known,
        List<SemanticError> errors)
    {
        foreach (var clause in switchStatement.SwitchCaseList)
        {
            AnalyzeBlock(clause.BlockStatement, new HashSet<string>(known, StringComparer.Ordinal), errors);
        }

        if (switchStatement.DefaultBlockStatement is not null)
        {
            AnalyzeBlock(switchStatement.DefaultBlockStatement, new HashSet<string>(known, StringComparer.Ordinal),
                errors);
        }
    }

    private static void AnalyzeFunctionBody(FunctionSyntax syntax, HashSet<string> outerNames,
        List<SemanticError> errors)
    {
        var known = new HashSet<string>(outerNames, StringComparer.Ordinal);
        foreach (var parameter in syntax.Parameters)
        {
            known.Add(parameter.IdName);
        }

        AnalyzeBlock(syntax.Body, known, errors);
    }

    private static void AnalyzeClassBody(ClassSyntax syntax, HashSet<string> outerNames, List<SemanticError> errors)
    {
        var known = new HashSet<string>(outerNames, StringComparer.Ordinal);
        foreach (var statement in EnumerateStatements(syntax.Body))
        {
            switch (statement)
            {
                case ClassFuncInitStatement classFunc:
                    AnalyzeFunctionBody(classFunc.Function, known, errors);
                    break;
                case AsyncFuncInit { Syntax.IsDeclarationOnly: false } asyncFunc:
                    AnalyzeFunctionBody(asyncFunc.Syntax, known, errors);
                    break;
            }
        }
    }

    private static void ValidateTry(TryStatement tryStatement, HashSet<string> outerNames, List<SemanticError> errors)
    {
        var preexisting = new HashSet<string>(outerNames, StringComparer.Ordinal);

        // 嵌套 try 仍需检查，并按前面语句的确定赋值累积可见名，
        // 避免外层已确定赋值的变量在嵌套 try 的 else 中被误报。
        var analysisKnown = new HashSet<string>(preexisting, StringComparer.Ordinal);
        foreach (var statement in EnumerateStatements(tryStatement.TryBlock))
        {
            AnalyzeStatement(statement, new HashSet<string>(analysisKnown, StringComparer.Ordinal), errors);
            if (!ProcessStatement(statement, analysisKnown, preexisting))
                break;
            CollectDeclarationNames(statement, analysisKnown);
        }

        foreach (var clause in tryStatement.CatchClauses)
        {
            var catchKnown = new HashSet<string>(preexisting, StringComparer.Ordinal);
            if (clause.BoundName is not null)
                catchKnown.Add(clause.BoundName);
            AnalyzeBlock(clause.Body, catchKnown, errors);
        }

        if (tryStatement.FinallyBlock is not null)
        {
            AnalyzeBlock(tryStatement.FinallyBlock, new HashSet<string>(preexisting, StringComparer.Ordinal), errors);
        }

        if (tryStatement.ElseBlock is null)
            return;

        var definite = new HashSet<string>(preexisting, StringComparer.Ordinal);
        var fallsThrough = ProcessBlock(tryStatement.TryBlock, definite, preexisting);
        if (!fallsThrough)
        {
            // 无正常落底路径时 else 不可达，也不向运行时暴露任何 try 内新局部。
            ElseVisibleNames.AddOrUpdate(tryStatement, new HashSet<string>(StringComparer.Ordinal));
            AnalyzeBlock(tryStatement.ElseBlock, new HashSet<string>(preexisting, StringComparer.Ordinal), errors);
            return;
        }

        var assignedAnywhere = new HashSet<string>(StringComparer.Ordinal);
        CollectAssignedNames(tryStatement.TryBlock, assignedAnywhere);
        assignedAnywhere.ExceptWith(preexisting);

        var need = new HashSet<string>(assignedAnywhere, StringComparer.Ordinal);
        need.ExceptWith(definite);

        var visible = new HashSet<string>(assignedAnywhere, StringComparer.Ordinal);
        visible.ExceptWith(need);
        ElseVisibleNames.AddOrUpdate(tryStatement, visible);

        var elseKnown = new HashSet<string>(preexisting, StringComparer.Ordinal);
        elseKnown.UnionWith(visible);
        AnalyzeBlock(tryStatement.ElseBlock, elseKnown, errors);

        if (need.Count == 0)
            return;

        var state = new ReadState(need, new HashSet<string>(definite, StringComparer.Ordinal), errors);
        CheckBlock(tryStatement.ElseBlock, state);
    }

    #region 确定赋值计算

    private static bool ProcessBlock(BlockStatement block, HashSet<string> defined, HashSet<string> preexisting)
    {
        foreach (var statement in EnumerateStatements(block))
        {
            if (!ProcessStatement(statement, defined, preexisting))
                return false;
        }

        return true;
    }

    private static bool ProcessStatement(OldStatement statement, HashSet<string> defined, HashSet<string> preexisting)
    {
        switch (statement)
        {
            case SetStatement set:
                AddAssignmentTargets(set, defined);
                return true;
            case BlockStatement block:
                return ProcessBlock(block, defined, preexisting);
            case TryStatement tryStatement:
                return ProcessTry(tryStatement, defined, preexisting);
            case UsingStatement usingStatement:
            {
                var body = new HashSet<string>(defined, StringComparer.Ordinal);
                if (!string.IsNullOrEmpty(usingStatement.VariableName))
                    body.Add(usingStatement.VariableName);
                if (!ProcessBlock(usingStatement.BlockStatement, body, preexisting))
                    return false;
                if (!string.IsNullOrEmpty(usingStatement.VariableName))
                    body.Remove(usingStatement.VariableName);
                defined.Clear();
                defined.UnionWith(body);
                return true;
            }
            case IfStatement ifStatement:
                return ProcessIf(ifStatement, defined, preexisting);
            case WhileStatement whileStatement:
                ProcessNested(whileStatement.Block, defined, preexisting);
                return true;
            case ForStatement forStatement:
                AddAssignmentTargets(forStatement.Init, defined);
                ProcessNested(forStatement.Block, defined, preexisting);
                return true;
            case ForInStatement forInStatement:
                ProcessNested(forInStatement.Body, defined, preexisting);
                return true;
            case AsyncForInStatement asyncForInStatement:
                ProcessNested(asyncForInStatement.Body, defined, preexisting);
                return true;
            case SwitchStatement switchStatement:
                return ProcessSwitch(switchStatement, defined, preexisting);
            case ReturnStatement:
            case ThrowStatement:
            case BreakStatement:
            case ContinueStatement:
                return false;
            default:
                return true;
        }
    }

    private static bool ProcessIf(IfStatement ifStatement, HashSet<string> defined, HashSet<string> preexisting)
    {
        var branchResults = new List<HashSet<string>>();
        foreach (var child in ifStatement.Children)
        {
            var branch = new HashSet<string>(defined, StringComparer.Ordinal);
            if (ProcessBlock(child.Block, branch, preexisting))
                branchResults.Add(branch);
        }

        if (ifStatement.ElseBlock is not null)
        {
            var elseBranch = new HashSet<string>(defined, StringComparer.Ordinal);
            if (ProcessBlock(ifStatement.ElseBlock, elseBranch, preexisting))
                branchResults.Add(elseBranch);
        }
        else
        {
            // 没有 else 时存在一条不进入任何分支的路径。
            branchResults.Add(new HashSet<string>(defined, StringComparer.Ordinal));
        }

        if (branchResults.Count == 0)
            return false;

        var intersection = new HashSet<string>(branchResults[0], StringComparer.Ordinal);
        for (var i = 1; i < branchResults.Count; i++)
        {
            intersection.IntersectWith(branchResults[i]);
        }

        defined.Clear();
        defined.UnionWith(intersection);
        return true;
    }

    private static bool ProcessSwitch(SwitchStatement switchStatement, HashSet<string> defined,
        HashSet<string> preexisting)
    {
        var exits = new List<HashSet<string>>();
        foreach (var clause in switchStatement.SwitchCaseList)
        {
            var branch = new HashSet<string>(defined, StringComparer.Ordinal);
            if (ProcessBlock(clause.BlockStatement, branch, preexisting))
                exits.Add(branch);
        }

        if (switchStatement.DefaultBlockStatement is not null)
        {
            var defaultBranch = new HashSet<string>(defined, StringComparer.Ordinal);
            if (ProcessBlock(switchStatement.DefaultBlockStatement, defaultBranch, preexisting))
                exits.Add(defaultBranch);
        }
        else
        {
            // 没有 default 时存在一条所有 case 都未命中的路径。
            exits.Add(new HashSet<string>(defined, StringComparer.Ordinal));
        }

        if (exits.Count == 0)
            return false;

        var intersection = new HashSet<string>(exits[0], StringComparer.Ordinal);
        for (var i = 1; i < exits.Count; i++)
            intersection.IntersectWith(exits[i]);

        defined.Clear();
        defined.UnionWith(intersection);
        return true;
    }

    private static bool ProcessTry(TryStatement tryStatement, HashSet<string> defined, HashSet<string> preexisting)
{
    var entry = new HashSet<string>(defined, StringComparer.Ordinal);
    var tryDefined = new HashSet<string>(entry, StringComparer.Ordinal);
    var tryFallsThrough = ProcessBlock(tryStatement.TryBlock, tryDefined, preexisting);
    var exits = new List<HashSet<string>>();

    if (tryFallsThrough)
    {
        if (tryStatement.ElseBlock is null)
        {
            exits.Add(tryDefined);
        }
        else
        {
            var elseDefined = new HashSet<string>(tryDefined, StringComparer.Ordinal);
            if (ProcessBlock(tryStatement.ElseBlock, elseDefined, preexisting))
                exits.Add(elseDefined);
        }
    }

    foreach (var clause in tryStatement.CatchClauses)
    {
        // 异常可能发生在 try 内任何赋值之前，catch 路径只能继承进入 try 前的确定赋值。
        var catchDefined = new HashSet<string>(entry, StringComparer.Ordinal);
        var boundName = clause.BoundName;
        if (boundName is not null)
            catchDefined.Add(boundName);
        if (ProcessBlock(clause.Body, catchDefined, preexisting))
        {
            // catch 绑定名是子句局部作用域，不因 catch 正常结束而泄漏到 try 之后。
            if (boundName is not null && !entry.Contains(boundName))
                catchDefined.Remove(boundName);
            exits.Add(catchDefined);
        }
    }

    if (tryStatement.FinallyBlock is not null)
    {
        for (var i = exits.Count - 1; i >= 0; i--)
        {
            if (!ProcessBlock(tryStatement.FinallyBlock, exits[i], preexisting))
                exits.RemoveAt(i);
        }
    }

    if (exits.Count == 0)
        return false;

    var intersection = new HashSet<string>(exits[0], StringComparer.Ordinal);
    for (var i = 1; i < exits.Count; i++)
        intersection.IntersectWith(exits[i]);

    defined.Clear();
    defined.UnionWith(intersection);
    return true;
}

private static void ProcessNested(OldStatement? statement, HashSet<string> defined, HashSet<string> preexisting)
    {
        if (statement is BlockStatement block)
        {
            ProcessBlock(block, new HashSet<string>(defined, StringComparer.Ordinal), preexisting);
        }
    }

    private static void CollectDeclarationNames(OldStatement statement, HashSet<string> defined)
    {
        switch (statement)
        {
            case FuncInit { Id: not null } func:
                defined.Add(func.Id.IdName);
                return;
            case AsyncFuncInit { Id: not null } asyncFunc:
                defined.Add(asyncFunc.Id.IdName);
                return;
            case ClassInit classInit when !string.IsNullOrEmpty(classInit.Syntax.ClassName):
                defined.Add(classInit.Syntax.ClassName);
                return;
        }
    }

    private static void AddAssignmentTargets(SetStatement set, HashSet<string> defined)
    {
        if (set.Id is not null)
        {
            if (!IgnoredNames.Contains(set.Id.IdName))
                defined.Add(set.Id.IdName);
            return;
        }

        if (set.DestructuringPattern is not null)
        {
            foreach (var target in set.DestructuringPattern.Targets)
            {
                if (!target.IsDiscard)
                    defined.Add(target.Name);
            }

            if (!set.DestructuringPattern.Rest.IsDiscard)
                defined.Add(set.DestructuringPattern.Rest.Name);
            return;
        }

        CollectPatternNames(set.LeftExpression, defined);
    }

    private static void CollectPatternNames(LangExpression? expression, HashSet<string> defined)
    {
        switch (expression)
        {
            case LangId id:
                if (!IgnoredNames.Contains(id.IdName))
                    defined.Add(id.IdName);
                return;
            case TupleLiteralExpression tuple:
                foreach (var element in tuple.Elements)
                    CollectPatternNames(element, defined);
                return;
            case TupleLangValue tupleValue:
                foreach (var element in tupleValue.Elements)
                    CollectPatternNames(element, defined);
                return;
        }
    }

    #endregion

    #region else 读取检查

    private sealed class ReadState(HashSet<string> need, HashSet<string> defined, List<SemanticError> errors)
    {
        public HashSet<string> Need { get; } = need;
        public HashSet<string> Defined { get; } = defined;
        public List<SemanticError> Errors { get; } = errors;
        public HashSet<string> Reported { get; } = new(StringComparer.Ordinal);
        public HashSet<object> Visited { get; } = new(ReferenceEqualityComparer.Instance);

        public ReadState Clone()
        {
            var clone = new ReadState(Need, new HashSet<string>(Defined, StringComparer.Ordinal), Errors);
            clone.Reported.UnionWith(Reported);
            clone.Visited.UnionWith(Visited);
            return clone;
        }

        public void ResetTraversal()
        {
            Visited.Clear();
        }
    }

    private static void CheckBlock(BlockStatement block, ReadState state)
    {
        foreach (var statement in EnumerateStatements(block))
        {
            CheckStatement(statement, state);
            ProcessStatement(statement, state.Defined, []);
            if (statement is ReturnStatement or ThrowStatement or BreakStatement or ContinueStatement)
                break;
        }
    }

    private static void CheckStatement(OldStatement statement, ReadState state)
    {
        switch (statement)
        {
            case SetStatement set:
                ScanReads(set.Value, state);
                ScanAssignmentTargetReads(set.LeftExpression, state);
                return;
            case ReturnStatement returnStatement:
                ScanReads(returnStatement.Expression, state);
                return;
            case ThrowStatement throwStatement:
                ScanReads(throwStatement.Expression, state);
                ScanReads(throwStatement.CauseExpression, state);
                return;
            case YieldStatement yieldStatement:
                ScanReads(yieldStatement.YieldExpression, state);
                return;
            case FuncRunStatement funcRunStatement:
                ScanReads(funcRunStatement.Expression, state);
                return;
            case IfStatement ifStatement:
                foreach (var child in ifStatement.Children)
                {
                    ScanReads(child.Condition, state);
                    CheckBlock(child.Block, state.Clone());
                }

                if (ifStatement.ElseBlock is not null)
                    CheckBlock(ifStatement.ElseBlock, state.Clone());
                return;
            case WhileStatement whileStatement:
                ScanReads(whileStatement.Condition, state);
                if (whileStatement.Block is BlockStatement whileBlock)
                    CheckBlock(whileBlock, state.Clone());
                else if (whileStatement.Block is not null)
                    CheckStatement(whileStatement.Block, state.Clone());
                return;
            case ForStatement forStatement:
                CheckStatement(forStatement.Init, state);
                ScanReads(forStatement.Condition, state);
                CheckStatement(forStatement.Operation, state);
                CheckBlock(forStatement.Block, state.Clone());
                return;
            case ForInStatement forInStatement:
                ScanReads(forInStatement.Expression, state);
                var forInState = state.Clone();
                foreach (var id in forInStatement.Ids)
                    forInState.Defined.Add(id.IdName);
                CheckNested(forInStatement.Body, forInState);
                return;
            case AsyncForInStatement asyncForInStatement:
                ScanReads(asyncForInStatement.Expression, state);
                var asyncForState = state.Clone();
                foreach (var id in asyncForInStatement.Ids)
                    asyncForState.Defined.Add(id.IdName);
                CheckNested(asyncForInStatement.Body, asyncForState);
                return;
            case BlockStatement block:
                CheckBlock(block, state.Clone());
                return;
            case TryStatement nestedTry:
                CheckNestedTry(nestedTry, state);
                return;
            case BreakStatement:
            case ContinueStatement:
            case FuncInit:
            case AsyncFuncInit:
            case ClassInit:
                return;
            case DeferStatement deferStatement:
                CheckNested(deferStatement.Statement, state.Clone());
                return;
            case UsingStatement usingStatement:
                ScanReads(usingStatement.ResourceExpression, state);
                var usingState = state.Clone();
                if (!string.IsNullOrEmpty(usingStatement.VariableName))
                    usingState.Defined.Add(usingStatement.VariableName);
                CheckBlock(usingStatement.BlockStatement, usingState);
                return;
            case SwitchStatement switchStatement:
                ScanSwitchStatement(switchStatement, state);
                return;
            default:
                ScanReads(statement, state);
                return;
        }
    }

    private static void ScanAssignmentTargetReads(LangExpression? expression, ReadState state)
    {
        switch (expression)
        {
            case null:
            case LangId:
                return;
            case TupleLiteralExpression tuple:
                foreach (var element in tuple.Elements)
                    ScanAssignmentTargetReads(element, state);
                return;
            case TupleLangValue tupleValue:
                foreach (var element in tupleValue.Elements)
                    ScanAssignmentTargetReads(element, state);
                return;
            default:
                ScanReads(expression, state);
                return;
        }
    }

    private static void ScanSwitchStatement(SwitchStatement switchStatement, ReadState state)
    {
        ScanReads(switchStatement.SwitchExpression, state);
        foreach (var clause in switchStatement.SwitchCaseList)
        {
            ScanReads(clause.Expression, state);
            CheckBlock(clause.BlockStatement, state.Clone());
        }

        if (switchStatement.DefaultBlockStatement is not null)
            CheckBlock(switchStatement.DefaultBlockStatement, state.Clone());
    }

    private static void ScanMatchExpression(MatchExpression match, ReadState state)
    {
        ScanReads(match.MatchValue, state);
        foreach (var clause in match.Cases)
        {
            var clauseState = state.Clone();
            if (clause.BindingVariable is not null)
                clauseState.Defined.Add(clause.BindingVariable);
            if (clause.Pattern is not null)
                ScanReads(clause.Pattern, state);
            ScanReads(clause.GuardCondition, clauseState);
            ScanReads(clause.ResultExpression, clauseState);
        }
    }

    private static void ScanListComprehension(ListComprehension comprehension, ReadState state)
    {
        ScanReads(comprehension.Iterable, state);
        var loopState = state.Clone();
        loopState.Defined.Add(comprehension.Variable.IdName);
        ScanReads(comprehension.Condition, loopState);
        ScanReads(comprehension.Expression, loopState);
        if (comprehension.NestedLoops is null)
            return;

        foreach (var nested in comprehension.NestedLoops)
            ScanListComprehension(nested, loopState);
    }

    private static void ScanLinqExpression(LinqExpression linq, ReadState state)
    {
        ScanReads(linq.FromClause.DataSource, state);
        var queryState = state.Clone();
        queryState.Defined.Add(linq.FromClause.RangeVariable);
        ScanLinqClauses(linq.BodyClauses, queryState);
        ScanLinqClause(linq.TerminationClause, queryState);
        if (linq.Continuation is not null)
            ScanLinqContinuation(linq.Continuation, queryState);
    }

    private static void ScanLinqClauses(IEnumerable<LinqClause>? clauses, ReadState state)
    {
        if (clauses is null)
            return;

        foreach (var clause in clauses)
            ScanLinqClause(clause, state);
    }

    private static void ScanLinqClause(LinqClause? clause, ReadState state)
    {
        switch (clause)
        {
            case null:
                return;
            case LetClause let:
                ScanReads(let.Expression, state);
                state.Defined.Add(let.Variable);
                return;
            case WhereClause where:
                ScanReads(where.Condition, state);
                return;
            case OrderByClause orderBy:
                if (orderBy.Orderings is null)
                    return;
                foreach (var ordering in orderBy.Orderings)
                    ScanReads(ordering.KeyExpression, state);
                return;
            case JoinClause join:
                ScanReads(join.InnerDataSource, state);
                ScanReads(join.OuterKeyExpression, state);
                ScanReads(join.InnerKeyExpression, state);
                state.Defined.Add(join.RangeVariable);
                if (join.GroupVariable is not null)
                    state.Defined.Add(join.GroupVariable);
                return;
            case SelectClause select:
                ScanReads(select.Projection, state);
                return;
            case GroupByClause groupBy:
                ScanReads(groupBy.ElementExpression, state);
                ScanReads(groupBy.KeyExpression, state);
                return;
        }
    }

    private static void ScanLinqContinuation(QueryContinuation continuation, ReadState state)
    {
        var continuationState = state.Clone();
        continuationState.Defined.Add(continuation.Variable);
        ScanLinqClauses(continuation.BodyClauses, continuationState);
        ScanLinqClause(continuation.TerminationClause, continuationState);
        if (continuation.Continuation is not null)
            ScanLinqContinuation(continuation.Continuation, continuationState);
    }

    private static void CheckNested(OldStatement? statement, ReadState state)
    {
        if (statement is BlockStatement block)
            CheckBlock(block, state);
        else if (statement is not null)
            CheckStatement(statement, state);
    }

    private static void CheckNestedTry(TryStatement tryStatement, ReadState state)
    {
        var tryDefined = new HashSet<string>(state.Defined, StringComparer.Ordinal);
        var fallsThrough = ProcessBlock(tryStatement.TryBlock,
            new HashSet<string>(state.Defined, StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal));
        CheckBlock(tryStatement.TryBlock, state.Clone());
        foreach (var clause in tryStatement.CatchClauses)
        {
            var catchState = state.Clone();
            if (clause.BoundName is not null)
                catchState.Defined.Add(clause.BoundName);
            ScanReads(clause.Filter, catchState);
            CheckBlock(clause.Body, catchState);
        }

        if (tryStatement.ElseBlock is not null && fallsThrough)
        {
            ProcessBlock(tryStatement.TryBlock, tryDefined, new HashSet<string>(StringComparer.Ordinal));
            var elseState = state.Clone();
            elseState.Defined.UnionWith(tryDefined);
            CheckBlock(tryStatement.ElseBlock, elseState);
        }

        if (tryStatement.FinallyBlock is not null)
            CheckBlock(tryStatement.FinallyBlock, state.Clone());
    }

    private static void ScanReads(object? node, ReadState state)
    {
        if (node is null or string)
            return;

        if (node is LangId id)
        {
            ReportRead(id, state);
            return;
        }

        if (node is LangValueType)
            return;

        var type = node.GetType();

        if (type.Assembly != SyntaxAssembly)
        {
            if (node is IEnumerable enumerable)
            {
                foreach (var item in enumerable)
                    ScanReads(item, state);
            }

            return;
        }

        if (IsOpaqueScope(node))
            return;

        if (!type.IsValueType && !state.Visited.Add(node))
            return;

        switch (node)
        {
            case MatchExpression match:
                ScanMatchExpression(match, state);
                return;
            case SwitchStatement switchStatement:
                ScanSwitchStatement(switchStatement, state);
                return;
            case ListComprehension comprehension:
                ScanListComprehension(comprehension, state);
                return;
            case LinqExpression linq:
                ScanLinqExpression(linq, state);
                return;
            case DeferStatement deferStatement:
                CheckNested(deferStatement.Statement, state.Clone());
                return;
            case UsingStatement usingStatement:
                ScanReads(usingStatement.ResourceExpression, state);
                var usingState = state.Clone();
                if (!string.IsNullOrEmpty(usingStatement.VariableName))
                    usingState.Defined.Add(usingStatement.VariableName);
                CheckBlock(usingStatement.BlockStatement, usingState);
                return;
            case SetStatement set:
                ScanReads(set.Value, state);
                ScanAssignmentTargetReads(set.LeftExpression, state);
                return;
            case ForInStatement forInStatement:
                ScanReads(forInStatement.Expression, state);
                var forInState = state.Clone();
                foreach (var loopId in forInStatement.Ids)
                    forInState.Defined.Add(loopId.IdName);
                CheckNested(forInStatement.Body, forInState);
                return;
            case AsyncForInStatement asyncForInStatement:
            {
                ScanReads(asyncForInStatement.Expression, state);
                var asyncForState = state.Clone();
                foreach (var loopId in asyncForInStatement.Ids)
                    asyncForState.Defined.Add(loopId.IdName);
                CheckNested(asyncForInStatement.Body, asyncForState);
                return;
            }
            case CatchClause clause:
            {
                var catchState = state.Clone();
                if (clause.BoundName is not null)
                    catchState.Defined.Add(clause.BoundName);
                ScanReads(clause.Filter, catchState);
                CheckBlock(clause.Body, catchState);
                return;
            }
            case FuncInit:
            case AsyncFuncInit:
            case ClassInit:
            case ExtensionDeclaration:
            case ClassSyntax:
            case FunctionSyntax:
            case LambdaExpression:
            case SelectStatement:
            case LazyComprehension:
            case AsyncStreamExpression:
                return;
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length != 0)
                continue;

            object? value;
            try
            {
                value = property.GetValue(node);
            }
            catch (TargetInvocationException)
            {
                continue;
            }

            ScanReads(value, state);
        }
    }

    private static bool IsOpaqueScope(object node) => node is not LangId && node is not LangValueType &&
        node is FuncInit or AsyncFuncInit or ClassInit or ClassSyntax or FunctionSyntax or LambdaExpression
            or SelectStatement or LazyComprehension or AsyncStreamExpression;

    private static void ReportRead(LangId id, ReadState state)
    {
        if (IgnoredNames.Contains(id.IdName))
            return;
        if (!state.Need.Contains(id.IdName) || state.Defined.Contains(id.IdName))
            return;

        var key = $"{id.IdName}@{id.Position.Line}:{id.Position.Column}";
        if (!state.Reported.Add(key))
            return;

        state.Errors.Add(new SemanticError(
            id,
            SemanticError.ErrorCode,
            $"变量 '{id.IdName}' 在 try 成功分支中未确定赋值，不能在 else 中读取。",
            "请在 try 中所有会正常执行到末尾的路径上先给该变量赋值。"));
    }

    #endregion

    #region 变量收集

    private static IEnumerable<OldStatement> EnumerateStatements(BlockStatement block)
    {
        foreach (var statement in block.ImportStatements)
            yield return statement;
        foreach (var statement in block.OtherStatements)
            yield return statement;
    }

    private static void CollectAssignedNames(OldStatement statement, HashSet<string> into)
    {
        CollectAssignedNames(statement, into, new HashSet<OldStatement>(ReferenceEqualityComparer.Instance));
    }

    private static void CollectAssignedNames(OldStatement statement, HashSet<string> into,
        HashSet<OldStatement> visited)
    {
        // 部分声明节点（ExternStatement / ExtensionDeclaration）的子索引返回自身，
        // 按引用去重防止无界递归。
        if (!visited.Add(statement))
            return;

        switch (statement)
        {
            case FuncInit func:
                if (func.Id is not null)
                    into.Add(func.Id.IdName);
                return;
            case AsyncFuncInit asyncFunc:
                if (asyncFunc.Id is not null)
                    into.Add(asyncFunc.Id.IdName);
                return;
            case ClassInit classInit:
                if (!string.IsNullOrEmpty(classInit.Syntax.ClassName))
                    into.Add(classInit.Syntax.ClassName);
                return;
            case SetStatement set:
                AddAssignmentTargets(set, into);
                return;
            case ForInStatement forInStatement:
                foreach (var id in forInStatement.Ids)
                {
                    if (!IgnoredNames.Contains(id.IdName))
                        into.Add(id.IdName);
                }

                CollectFromIndexed(forInStatement.Body, into, visited);
                return;
            case AsyncForInStatement asyncForInStatement:
                foreach (var id in asyncForInStatement.Ids)
                {
                    if (!IgnoredNames.Contains(id.IdName))
                        into.Add(id.IdName);
                }

                CollectFromIndexed(asyncForInStatement.Body, into, visited);
                return;
            case SwitchStatement switchStatement:
                foreach (var clause in switchStatement.SwitchCaseList)
                    CollectFromIndexed(clause.BlockStatement, into, visited);
                if (switchStatement.DefaultBlockStatement is not null)
                    CollectFromIndexed(switchStatement.DefaultBlockStatement, into, visited);
                return;
            case TryStatement tryStatement:
                CollectFromIndexed(tryStatement.TryBlock, into, visited);
                foreach (var clause in tryStatement.CatchClauses)
                {
                    if (clause.BoundName is not null)
                        into.Add(clause.BoundName);
                    CollectFromIndexed(clause.Body, into, visited);
                }

                if (tryStatement.ElseBlock is not null)
                    CollectFromIndexed(tryStatement.ElseBlock, into, visited);
                if (tryStatement.FinallyBlock is not null)
                    CollectFromIndexed(tryStatement.FinallyBlock, into, visited);
                return;
            case BlockStatement block:
                CollectFromIndexed(block, into, visited);
                return;
            default:
                CollectFromIndexed(statement, into, visited);
                return;
        }
    }

    private static void CollectFromIndexed(OldStatement? statement, HashSet<string> into,
        HashSet<OldStatement> visited)
    {
        if (statement is null)
            return;

        for (var i = 0; i < statement.Count; i++)
        {
            var child = statement[i];
            if (child is not null)
                CollectAssignedNames(child, into, visited);
        }
    }

    #endregion
}