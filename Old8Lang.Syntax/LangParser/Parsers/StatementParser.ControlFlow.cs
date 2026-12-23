using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// 语句解析器 - 控制流语句
/// </summary>
public partial class StatementParser
{
    private LangExpression ParseHeaderExpression()
    {
        var previous = Context.EnterObjectInitializerSuppression();
        try
        {
            return _expressionParser.ParseExpression();
        }
        finally
        {
            Context.ExitObjectInitializerSuppression(previous);
        }
    }

    public IfStatement ParseIfStatement()
    {
        var ifToken = CurrentToken;
        Expect(LangTokenType.If);
        LangExpression condition;
        Context.EnterIfCondition();
        try
        {
            condition = ParseHeaderExpression();
        }
        finally
        {
            Context.ExitIfCondition();
        }
        var ifBindings = ValidateIfPatternCondition(condition);
        var ifBlock = ParseBlock(ifBindings);
        Context.BlockDeclaredNames(ifBindings);
        var oldIfs = new List<IfChild?>();
        while (CurrentToken.Type == LangTokenType.Elif)
        {
            var elifToken = CurrentToken;
            Expect(LangTokenType.Elif);
            LangExpression elifCondition;
            Context.EnterIfCondition();
            try
            {
                elifCondition = ParseHeaderExpression();
            }
            finally
            {
                Context.ExitIfCondition();
            }
            var elifBindings = ValidateIfPatternCondition(elifCondition);
            var elifBlock = ParseBlock(elifBindings);
            Context.BlockDeclaredNames(elifBindings);
            var elifPosition = new SourcePosition(elifToken.Line, elifToken.Column);
            oldIfs.Add(new IfChild(elifCondition, elifBlock, elifPosition));
        }

        BlockStatement? elseBlock = null;
        if (CurrentToken.Type == LangTokenType.Else)
        {
            Expect(LangTokenType.Else);
            elseBlock = ParseBlock();
        }

        var ifPosition = new SourcePosition(ifToken.Line, ifToken.Column);
        return new IfStatement(new IfChild(condition, ifBlock, ifPosition), oldIfs, elseBlock, ifPosition);
    }

    // forStatement = "for" set "," expression "," statement block ;

    /// <summary>
    /// 解析循环体：循环体内允许 break / continue（嵌套的循环会累加深度）
    /// </summary>
    private BlockStatement ParseLoopBody(IEnumerable<string>? predeclaredNames = null)
    {
        Context.EnterLoop();
        try
        {
            return ParseBlock(predeclaredNames);
        }
        finally
        {
            Context.ExitLoop();
        }
    }

    /// <summary>通过头部是否先出现顶层赋值 '<-' 还是顶层 'in' 区分计数 for 与遍历 for-in。</summary>
    private bool IsForInHeader()
    {
        var depth = 0;
        for (var i = CurrentIndex + 1; i < Tokens.Count; i++)
        {
            var type = Tokens[i].Type;
            if (type is LangTokenType.LeftParen or LangTokenType.LeftBracket or LangTokenType.LeftBrace)
            {
                depth++;
                continue;
            }
            if (type is LangTokenType.RightParen or LangTokenType.RightBracket or LangTokenType.RightBrace)
            {
                if (depth > 0) depth--;
                continue;
            }
            if (depth != 0) continue;
            if (type == LangTokenType.Assignment) return false;
            if (type == LangTokenType.In) return true;
            if (type is LangTokenType.EndOfFile or LangTokenType.Semicolon) break;
        }
        return false;
    }

    public ForStatement ParseForStatement()
    {
        var forToken = CurrentToken;
        Expect(LangTokenType.For);
        SetStatement set;
        LangExpression condition;
        OldStatement statement;
        var savedForHeader = Context.EnterForHeader();
        try
        {
            set = ParseSet();
            Expect(LangTokenType.Comma);
            condition = ParseHeaderExpression();
            Expect(LangTokenType.Comma);
            statement = ParseStatement();
        }
        finally
        {
            Context.ExitForHeader(savedForHeader);
        }
        var block = ParseLoopBody();
        var position = new SourcePosition(forToken.Line, forToken.Column);
        return new ForStatement(set, condition, statement, block, position);
    }

    // forInStatement = "async"? "for" pattern "in" expression ("if" expression)? block ;

    private (LangId LoopId, LangExpression? Filter) LowerLoopPattern(
        StructuralPattern pattern,
        LangExpression? guard,
        SourcePosition position)
    {
        if (pattern is StructuralBindingPattern binding)
        {
            return (new LangId(binding.Name, position: binding.Position), guard);
        }

        var tempName = Context.CreateTempName("for_item");
        var tempId = new LangId(tempName, position: position);
        var tempRef = new LangId(tempName, position: position);

        LangExpression condition = pattern is StructuralTypePattern typed
            ? new PatternConditionExpression(tempRef, typed.TypeName, typed.BindingName, null, position)
            : new PatternConditionExpression(tempRef, null, null, pattern, position);

        if (guard is not null)
        {
            condition = new Operation(condition, LangTokenType.And, guard, position);
        }

        return (tempId, condition);
    }

    public ForInStatement ParseForInStatement()
    {
        var forToken = CurrentToken;
        Expect(LangTokenType.For);

        var pattern = _primaryParser.ParseLoopPattern(out var bindings);
        Expect(LangTokenType.In);
        var expression = ParseHeaderExpression();
        LangExpression? guard = null;
        if (CurrentToken.Type == LangTokenType.If)
        {
            Expect(LangTokenType.If);
            guard = ParseHeaderExpression();
        }

        var bindingNames = bindings.Select(b => b.Name).ToList();
        var block = ParseLoopBody(bindingNames);
        var position = new SourcePosition(forToken.Line, forToken.Column);
        var (loopId, filter) = LowerLoopPattern(pattern, guard, position);
        return new ForInStatement(loopId, expression, block, position, filter: filter);
    }

    // asyncForInStatement = "async" "for" pattern "in" expression ("if" expression)? block ;

    public AsyncForInStatement ParseAsyncForInStatement()
    {
        var asyncForToken = CurrentToken;
        Expect(LangTokenType.For);

        var pattern = _primaryParser.ParseLoopPattern(out var bindings);
        Expect(LangTokenType.In);
        var expression = ParseHeaderExpression();
        LangExpression? guard = null;
        if (CurrentToken.Type == LangTokenType.If)
        {
            Expect(LangTokenType.If);
            guard = ParseHeaderExpression();
        }

        var bindingNames = bindings.Select(b => b.Name).ToList();
        var block = ParseLoopBody(bindingNames);
        var position = new SourcePosition(asyncForToken.Line, asyncForToken.Column);
        var (loopId, filter) = LowerLoopPattern(pattern, guard, position);

        return new AsyncForInStatement(loopId, expression, block, position, filter: filter);
    }

    // whileStatement = "while" expression block ;

    public WhileStatement ParseWhileStatement()
    {
        var whileToken = CurrentToken;
        Expect(LangTokenType.While);
        LangExpression condition;
        Context.EnterIfCondition();
        try
        {
            condition = ParseHeaderExpression();
        }
        finally
        {
            Context.ExitIfCondition();
        }
        var indicators = new List<ContractClauseSyntax>();
        while (ContextualKeywordRegistry.HasIdentity(CurrentToken, ContextualKeywordType.Invariant) &&
               Peek().Type == LangTokenType.LeftBrace)
        {
            var keywordToken = CurrentToken;
            CurrentIndex++;
            indicators.Add(_functionParser.ParseContractClauseTail(
                ContractClauseKind.Invariant, keywordToken));
        }

        var whileBindings = ValidateIfPatternCondition(condition);
        var block = ParseLoopBody(whileBindings);
        Context.BlockDeclaredNames(whileBindings);
        var position = new SourcePosition(whileToken.Line, whileToken.Column);
        return new WhileStatement(condition, block, position, indicators.Count > 0 ? indicators : null);
    }

    // switchStatement = "switch" expression "{" caseBlock* ( "default" block )? "}" ;

    public SwitchStatement ParseSwitchStatement()
    {
        var switchPos = CreateSourcePosition(CurrentToken);
        Expect(LangTokenType.Switch);
        var expression = ParseHeaderExpression();
        Expect(LangTokenType.LeftBrace);
        var cases = new List<CaseStatement>();
        while (CurrentToken.Type == LangTokenType.Case)
        {
            cases.Add(ParseCaseBlock());
        }

        BlockStatement? defaultBlock = null;
        if (CurrentToken.Type == LangTokenType.Default)
        {
            Expect(LangTokenType.Default);
            if (CurrentToken.Type == LangTokenType.Arrow)
            {
                throw CreateSyntaxError(
                    "语法错误：switch 语句不能混写 '->' 箭头分支；如需 switch 表达式，请用于表达式位置或用括号包裹");
            }
            defaultBlock = ParseBlock();
        }

        Expect(LangTokenType.RightBrace);
        return new SwitchStatement(expression, cases, defaultBlock, switchPos);
    }

    // caseBlock = "case" expression block ;

    public CaseStatement ParseCaseBlock()
    {
        var caseToken = CurrentToken;
        var position = new SourcePosition(caseToken.Line, caseToken.Column, tokenValue: caseToken.Value);
        Expect(LangTokenType.Case);
        var expression = ParseHeaderExpression();
        if (CurrentToken.Type == LangTokenType.Arrow)
        {
            throw CreateSyntaxError(
                "语法错误：switch 语句不能混写 '->' 箭头分支；如需 switch 表达式，请用于表达式位置或用括号包裹");
        }
        var block = ParseBlock();
        return new CaseStatement(expression, block, position);
    }
}

public partial class StatementParser
{
    private HashSet<string> ValidateIfPatternCondition(LangExpression condition)
    {
        var allBindings = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        WalkPatterns(condition, allowPattern: true, allBindings, seen);

        var bound = new HashSet<string>(StringComparer.Ordinal);
        ValidateVisibility(condition, bound, allBindings, allowPattern: true, forbiddenContext: null);
        return allBindings;
    }

    private void WalkPatterns(LangExpression expression, bool allowPattern,
        HashSet<string> allBindings, HashSet<string> seen)
    {
        switch (expression)
        {
            case PatternConditionExpression pattern:
                if (!allowPattern)
                    throw CreateSyntaxError(pattern.Position, "is",
                        "语法错误：条件模式只能出现在 if/elif 的 and 左侧或后续 and 项中，不能用于 or、xor、否定或其他表达式位置");
                foreach (var name in pattern.BindingNames)
                {
                    if (!seen.Add(name))
                        throw CreateSyntaxError(pattern.Position, name,
                            $"语法错误：条件模式中重复绑定变量 '{name}'");
                    if (Context.IsNameDeclaredInVisibleScopes(name))
                        throw CreateSyntaxError(pattern.Position, name,
                            $"语法错误：条件模式绑定 '{name}' 会覆盖当前作用域已有变量");
                    allBindings.Add(name);
                }
                return;
            case Operation op:
                var isAnd = op.Opera == LangTokenType.And;
                if (op.Left is not null)
                    WalkPatterns(op.Left, allowPattern && isAnd, allBindings, seen);
                if (op.Right is not null)
                    WalkPatterns(op.Right, allowPattern && isAnd, allBindings, seen);
                return;
        }

        foreach (var child in EnumerateChildExpressions(expression))
            WalkPatterns(child, false, allBindings, seen);
    }

    private void ValidateVisibility(LangExpression expression, HashSet<string> bound,
        HashSet<string> allBindings, bool allowPattern, string? forbiddenContext)
    {
        _ = allowPattern;
        if (expression is PatternConditionExpression pattern)
        {
            ValidateVisibility(pattern.MatchedValue, bound, allBindings, false, forbiddenContext);
            foreach (var name in pattern.BindingNames)
                bound.Add(name);
            return;
        }

        if (expression is Operation op)
        {
            if (op.Opera is LangTokenType.Or or LangTokenType.Xor)
                forbiddenContext = "or/xor";
            if (op.Left is null && op.Opera is LangTokenType.Exclamation or LangTokenType.Not)
                forbiddenContext = "否定";
            if (op.Left is not null)
                ValidateVisibility(op.Left, bound, allBindings, allowPattern && op.Opera == LangTokenType.And, forbiddenContext);
            if (op.Right is not null)
                ValidateVisibility(op.Right, bound, allBindings, allowPattern && op.Opera == LangTokenType.And, forbiddenContext);
            return;
        }

        if (expression is LangId id && allBindings.Contains(id.IdName))
        {
            if (forbiddenContext is not null)
                throw CreateSyntaxError(id.Position, id.IdName,
                    $"语法错误：条件模式绑定 '{id.IdName}' 不能在该布尔运算符或否定条件中读取");
            if (!bound.Contains(id.IdName))
                throw CreateSyntaxError(id.Position, id.IdName,
                    $"语法错误：条件模式绑定 '{id.IdName}' 在成功之前被读取");
        }

        foreach (var child in EnumerateChildExpressions(expression))
            ValidateVisibility(child, bound, allBindings, false, forbiddenContext);
    }

    private static IEnumerable<LangExpression> EnumerateChildExpressions(LangExpression expression)
    {
        switch (expression)
        {
            case Operation op:
                if (op.Left is not null) yield return op.Left;
                if (op.Right is not null) yield return op.Right;
                break;
            case TernaryExpression ternary:
                yield return ternary.Condition;
                yield return ternary.TrueExpression;
                yield return ternary.FalseExpression;
                break;
            case CallExpression call:
                yield return call.Id;
                foreach (var argument in call.Arguments) yield return argument;
                if (call.NamedArguments is not null)
                    foreach (var named in call.NamedArguments) yield return named.Value;
                break;
            case FunctionCallExpression call:
                yield return call.FunctionExpression;
                foreach (var argument in call.Arguments) yield return argument;
                foreach (var named in call.NamedArguments) yield return named.Value;
                break;
            case IndexExpression index:
                yield return index.Target;
                yield return index.Key;
                break;
            case NestedIndexExpression index:
                yield return index.Target;
                yield return index.Index;
                break;
            case SliceExpression slice:
                if (slice.Id is not null) yield return slice.Id;
                if (slice.Start is not null) yield return slice.Start;
                if (slice.End is not null) yield return slice.End;
                if (slice.Step is not null) yield return slice.Step;
                break;
            case NestedSliceExpression slice:
                yield return slice.Target;
                yield return slice.Start;
                if (slice.End is not null) yield return slice.End;
                if (slice.Step is not null) yield return slice.Step;
                break;
            case ListLiteralExpression list:
                foreach (var element in list.Elements) yield return element;
                break;
            case ArrayLiteralExpression array:
                foreach (var element in array.Elements) yield return element;
                break;
            case TupleLiteralExpression tuple:
                foreach (var element in tuple.Elements) yield return element;
                break;
            case DictionaryLiteralExpression dictionary:
                foreach (var entry in dictionary.Entries)
                {
                    yield return entry.Key;
                    yield return entry.Value;
                }
                break;
            case SpreadElementExpression spread:
                yield return spread.Expression;
                break;
            case ThrowExpression throwExpression:
                yield return throwExpression.Expression;
                if (throwExpression.CauseExpression is not null) yield return throwExpression.CauseExpression;
                break;
            case StringTemplateValue template:
                foreach (var part in template.ExpressionList) yield return part;
                break;
            case RangeLiteralExpression range:
                if (range.Start is not null) yield return range.Start;
                if (range.End is not null) yield return range.End;
                if (range.Step is not null) yield return range.Step;
                break;
            case LazyComprehension lazy:
                yield return lazy.Iterable;
                yield return lazy.Expression;
                if (lazy.Condition is not null) yield return lazy.Condition;
                foreach (var loop in lazy.NestedLoops ?? [])
                {
                    yield return loop.Iterable;
                    if (loop.Condition is not null) yield return loop.Condition;
                }
                break;
            case AwaitExpression awaitExpression:
                yield return awaitExpression.Expression;
                break;
        }
    }
}
