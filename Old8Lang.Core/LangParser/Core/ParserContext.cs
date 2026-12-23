using Old8Lang.Error;

namespace Old8Lang.LangParser.Core;

/// <summary>
/// 解析器共享上下文，管理 tokens、索引、源代码等状态
/// </summary>
public partial class ParserContext
{
    private readonly List<LangToken> _tokens;
    private TokenIndexCache? _tokenIndexCache; // Token 索引缓存
    private int _recursionDepth; // 递归深度计数器
    private int _loopDepth; // 当前解析位置所在的循环嵌套层数
    private int _catchDepth; // 当前解析位置所在的 catch 处理体嵌套层数
    private int _compoundAssignmentTempCounter; // 单次解析文档内复合赋值临时名分配器
    private readonly List<SyntaxError> _syntaxErrors = [];

    /// <summary>
    /// 已记录、并经过局部恢复的语法错误（保持出现顺序）。
    /// </summary>
    public IReadOnlyList<SyntaxError> SyntaxErrors => _syntaxErrors;

    public void RecordSyntaxError(SyntaxError error) => _syntaxErrors.Add(error);

    /// <summary>
    /// 为复合赋值降级生成文档内唯一的隐藏临时变量名；编号随解析上下文重置，
    /// 同一文档内所有子解析器共享同一分配器，保证确定性且同作用域不重名。
    /// </summary>
    public string NextCompoundAssignmentTempName() =>
        $"<>__o8_compound_{++_compoundAssignmentTempCounter}";

    /// <summary>
    /// 当前解析位置所在的循环嵌套层数（用于 <c>break</c> / <c>continue</c> 的解析期校验）
    /// </summary>
    public int LoopDepth => _loopDepth;

    /// <summary>
    /// 当前解析位置所在的有效 catch 处理体嵌套层数（用于裸 <c>throw</c> 的解析期校验）
    /// </summary>
    public int CatchDepth => _catchDepth;

    public void EnterCatch() => _catchDepth++;

    public void ExitCatch() => _catchDepth = Math.Max(0, _catchDepth - 1);

    /// <summary>
    /// 进入不继承外层 catch 资格的独立执行体（defer 体、异步流体等）
    /// </summary>
    public int EnterCatchBoundary()
    {
        var saved = _catchDepth;
        _catchDepth = 0;
        return saved;
    }

    public void ExitCatchBoundary(int savedDepth) => _catchDepth = savedDepth;

    /// <summary>
    /// 进入循环体：循环深度加一
    /// </summary>
    public void EnterLoop() => _loopDepth++;

    /// <summary>
    /// 离开循环体：循环深度减一
    /// </summary>
    public void ExitLoop() => _loopDepth = Math.Max(0, _loopDepth - 1);


    /// <summary>当前是否位于异步函数体内部（供 await using 等仅限挂起位置的语法校验）。</summary>
    public bool IsInsideAsyncFunction { get; private set; }

    public bool EnterAsyncFunctionBody()
    {
        var previous = IsInsideAsyncFunction;
        IsInsideAsyncFunction = true;
        return previous;
    }

    public bool EnterSyncFunctionBody()
    {
        var previous = IsInsideAsyncFunction;
        IsInsideAsyncFunction = false;
        return previous;
    }

    public void ExitAsyncFunctionBody(bool previous) => IsInsideAsyncFunction = previous;

    /// <summary>
    /// 进入函数 / 方法 / Lambda 体：保存并清零循环深度，
    /// 使 <c>break</c> / <c>continue</c> 不能跨越函数边界。
    /// </summary>
    /// <returns>进入前的循环深度</returns>
    public (int LoopDepth, int CatchDepth) EnterFunctionBody()
    {
        var saved = (_loopDepth, _catchDepth);
        _loopDepth = 0;
        _catchDepth = 0;
        return saved;
    }

    /// <summary>
    /// 离开函数体：恢复进入前的循环深度
    /// </summary>
    /// <param name="savedDepth">进入前的循环深度与 catch 深度</param>
    public void ExitFunctionBody((int LoopDepth, int CatchDepth) savedDepth)
    {
        _loopDepth = savedDepth.LoopDepth;
        _catchDepth = savedDepth.CatchDepth;
    }

    /// <summary>
    /// 源代码（用于错误上下文）
    /// </summary>
    public string? SourceCode { get; }

    /// <summary>
    /// 文件名（用于错误报告）
    /// </summary>
    public string? FileName { get; }

    /// <summary>
    /// 当前令牌索引
    /// </summary>
    public int CurrentIndex { get; set; }

    /// <summary>
    /// 文件头指令集合
    /// </summary>
    public FileHeaderDirectives HeaderDirectives { get; } = new();

    /// <summary>
    /// 是否启用 Token 索引缓存（默认启用）
    /// </summary>
    public bool EnableTokenIndexCache { get; set; } = true;

    /// <summary>
    /// 正在解析的函数/方法/lambda 函数体嵌套深度（0 表示处于顶层或普通块中）
    /// 用于校验 defer 只能出现在函数级作用域内
    /// </summary>
    public int FunctionScopeDepth { get; private set; }

    /// <summary>
    /// 进入函数体解析（函数、方法、lambda）
    /// </summary>
    public void EnterFunctionScope()
    {
        FunctionScopeDepth++;
    }

    /// <summary>
    /// 退出函数体解析
    /// </summary>
    public void ExitFunctionScope()
    {
        if (FunctionScopeDepth > 0)
        {
            FunctionScopeDepth--;
        }
    }

    /// <summary>嵌套语句块深度（0 表示模块顶层直接语句）。</summary>
    public int BlockNestingDepth { get; private set; }

    public void EnterBlockNesting() => BlockNestingDepth++;

    public void ExitBlockNesting() => BlockNestingDepth = Math.Max(0, BlockNestingDepth - 1);

    /// <summary>
    /// 正在解析的 defer 体所属的函数作用域深度（-1 表示不在 defer 体内）。
    /// defer 在函数退出时执行，没有可恢复的挂起点，await 无法在其中完成。
    /// </summary>
    public int DeferBodyScopeDepth { get; private set; } = -1;

    /// <summary>
    /// 进入 defer 体解析，返回进入前的状态供退出时恢复。
    /// </summary>
    public int EnterDeferBody()
    {
        var previous = DeferBodyScopeDepth;
        DeferBodyScopeDepth = FunctionScopeDepth;
        return previous;
    }

    /// <summary>
    /// 退出 defer 体解析。
    /// </summary>
    public void ExitDeferBody(int previous) => DeferBodyScopeDepth = previous;

    /// <summary>
    /// 当前是否处于会被函数退出截断的 defer 体。
    /// 嵌套函数/lambda 体有自己的挂起点，深度变化后不再算在 defer 体内。
    /// </summary>
    public bool IsInsideDeferBody => DeferBodyScopeDepth >= 0 && FunctionScopeDepth == DeferBodyScopeDepth;

    /// <summary>
    /// 正在解析的 match 守卫所属的函数作用域深度（-1 表示不在守卫内）。
    /// 守卫在 IL 状态机里求值时求值栈上已有 match 目标值，无法挂起。
    /// </summary>
    public int MatchGuardScopeDepth { get; private set; } = -1;

    /// <summary>
    /// 进入 match 守卫解析，返回进入前的状态供退出时恢复。
    /// </summary>
    public int EnterMatchGuard()
    {
        var previous = MatchGuardScopeDepth;
        MatchGuardScopeDepth = FunctionScopeDepth;
        return previous;
    }

    /// <summary>
    /// 退出 match 守卫解析。
    /// </summary>
    public void ExitMatchGuard(int previous) => MatchGuardScopeDepth = previous;

    /// <summary>
    /// 当前是否处于会被守卫求值截断的 match 守卫内（嵌套函数/lambda 体另有自己的挂起点）。
    /// </summary>
    public bool IsInsideMatchGuard => MatchGuardScopeDepth >= 0 && FunctionScopeDepth == MatchGuardScopeDepth;

    /// <summary>
    /// 正在解析的 catch 过滤条件所属的函数作用域深度（-1 表示不在过滤条件内）。
    /// </summary>
    public int CatchFilterScopeDepth { get; private set; } = -1;

    public int EnterCatchFilter()
    {
        var previous = CatchFilterScopeDepth;
        CatchFilterScopeDepth = FunctionScopeDepth;
        return previous;
    }

    public void ExitCatchFilter(int previous) => CatchFilterScopeDepth = previous;

    /// <summary>
    /// 当前是否处于不能直接挂起的 catch 过滤条件内；嵌套函数/lambda 体有自己的挂起点。
    /// </summary>
    private int _objectInitializerSuppressionDepth = -1;

    /// <summary>
    /// 控制流头部等“表达式后紧跟语句块”的位置，屏蔽顶层对象初始化器识别，避免把块体误吞为初始化器。
    /// 返回进入前的深度，供退出时恢复。
    /// </summary>
    public int EnterObjectInitializerSuppression()
    {
        var previous = _objectInitializerSuppressionDepth;
        _objectInitializerSuppressionDepth = GetContainerDepthBefore(CurrentIndex);
        return previous;
    }

    public void ExitObjectInitializerSuppression(int previous)
    {
        _objectInitializerSuppressionDepth = previous;
    }

    public bool IsObjectInitializerSuppressed =>
        _objectInitializerSuppressionDepth >= 0 &&
        GetContainerDepthBefore(CurrentIndex) <= _objectInitializerSuppressionDepth;

    /// <summary>是否正在解析 if / elif 条件（用于启用条件模式语法）。</summary>
    public int IfConditionDepth { get; private set; }

    private int _interfaceBodyDepth;

    public void EnterInterfaceBody() => _interfaceBodyDepth++;

    public void ExitInterfaceBody() => _interfaceBodyDepth = Math.Max(0, _interfaceBodyDepth - 1);

    public bool IsInsideInterfaceBody => _interfaceBodyDepth > 0;

    private readonly Stack<int> _classBodyFunctionDepths = new();

    /// <summary>进入类/接口/mixin 成员体解析（用于区分类内 init 构造协议与普通函数）。</summary>
    public void EnterClassBody() => _classBodyFunctionDepths.Push(FunctionScopeDepth);

    public void ExitClassBody()
    {
        if (_classBodyFunctionDepths.Count > 0) _classBodyFunctionDepths.Pop();
    }

    public bool IsInsideClassBody =>
        _classBodyFunctionDepths.Count > 0 &&
        FunctionScopeDepth == _classBodyFunctionDepths.Peek() &&
        !IsInsideInterfaceBody;

    private readonly Stack<int> _constructorBodyFunctionDepths = new();

    /// <summary>进入构造方法体解析（用于限制构造函数 return 表达式）。</summary>
    public void EnterConstructorBody() => _constructorBodyFunctionDepths.Push(FunctionScopeDepth);

    public void ExitConstructorBody()
    {
        if (_constructorBodyFunctionDepths.Count > 0) _constructorBodyFunctionDepths.Pop();
    }

    public bool IsInsideConstructorBody =>
        _constructorBodyFunctionDepths.Count > 0 &&
        FunctionScopeDepth == _constructorBodyFunctionDepths.Peek();

    private int _tempNameCounter;

    /// <summary>生成解析器内部临时名字（不参与用户语法）。</summary>
    public string CreateTempName(string prefix) => $"__o8_{prefix}_{++_tempNameCounter}";

    private readonly List<HashSet<string>> _ifConditionAllowed = [];

    public void EnterIfCondition()
    {
        IfConditionDepth++;
        _ifConditionAllowed.Add(new HashSet<string>(StringComparer.Ordinal));
    }

    public void ExitIfCondition()
    {
        IfConditionDepth = Math.Max(0, IfConditionDepth - 1);
        if (_ifConditionAllowed.Count > 0)
            _ifConditionAllowed.RemoveAt(_ifConditionAllowed.Count - 1);
    }

    public bool IsInsideIfCondition => IfConditionDepth > 0;

    public void AllowIfConditionBinding(string name)
    {
        if (_ifConditionAllowed.Count > 0 && !string.IsNullOrEmpty(name) && name != "_")
            _ifConditionAllowed[^1].Add(name);
    }

    public bool IsAllowedInCurrentIfCondition(string name) =>
        _ifConditionAllowed.Count > 0 && _ifConditionAllowed[^1].Contains(name);

    /// <summary>解析期块作用域已声明名字（供条件模式绑定冲突诊断）。</summary>
    private sealed class DeclaredScope
    {
        public HashSet<string> Declared { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Blocked { get; } = new(StringComparer.Ordinal);
    }

    private readonly List<DeclaredScope> _declaredScopes = [];

    public void EnterDeclaredScope() => _declaredScopes.Add(new DeclaredScope());
    public void ExitDeclaredScope()
    {
        if (_declaredScopes.Count > 0)
            _declaredScopes.RemoveAt(_declaredScopes.Count - 1);
    }

    public void RecordDeclaredName(string name)
    {
        if (_declaredScopes.Count > 0 && !string.IsNullOrEmpty(name))
            _declaredScopes[^1].Declared.Add(name);
    }

    public bool IsNameDeclaredInVisibleScopes(string name)
    {
        for (var i = _declaredScopes.Count - 1; i >= 0; i--)
            if (_declaredScopes[i].Declared.Contains(name))
                return true;
        return false;
    }

    /// <summary>把当前 if/elif 条件模式绑定记为分支外不可读；只作用于当前块作用域。</summary>
    public void BlockDeclaredNames(IEnumerable<string> names)
    {
        if (_declaredScopes.Count == 0) return;
        foreach (var name in names)
            if (!string.IsNullOrEmpty(name))
                _declaredScopes[^1].Blocked.Add(name);
    }

    public bool IsNameBlockedOutsideBranch(string name)
    {
        for (var i = _declaredScopes.Count - 1; i >= 0; i--)
        {
            if (_declaredScopes[i].Declared.Contains(name))
                return false;
            if (_declaredScopes[i].Blocked.Contains(name))
                return true;
        }
        return false;
    }

    public bool IsInsideCatchFilter =>
        CatchFilterScopeDepth >= 0 && FunctionScopeDepth == CatchFilterScopeDepth;

    /// <summary>
    /// 一个块级跟踪记录：记录本块解析期间出现的 throw 表达式。
    /// 解析器在块/函数体开始处压栈，遇到 throw 表达式时向最近函数级记录方向逐层标记；
    /// 块构建完成时把自身记录的布尔值写入 <c>BlockStatement.HasThrowExpression</c> 等标志，
    /// 供 <c>ErrorSyntaxScanner</c> 在编译期决定异常捕获信息开关（语句遍历无法到达表达式）。
    /// </summary>
    public sealed class ThrowExpressionScope
    {
        public bool HasThrowExpression { get; set; }

        public bool HasExplicitCauseThrowExpression { get; set; }

        public bool IsFunctionScope { get; init; }
    }

    private readonly List<ThrowExpressionScope> _throwExpressionScopes = [];

    /// <summary>
    /// 进入一个块/函数体的 throw 表达式跟踪范围，返回可读取标记结果的记录。
    /// </summary>
    /// <param name="functionScope">是否函数/编译单元边界：标记到此为止，不污染外层函数</param>
    public ThrowExpressionScope EnterThrowExpressionScope(bool functionScope)
    {
        var scope = new ThrowExpressionScope { IsFunctionScope = functionScope };
        _throwExpressionScopes.Add(scope);
        return scope;
    }

    public void ExitThrowExpressionScope()
    {
        if (_throwExpressionScopes.Count > 0)
        {
            _throwExpressionScopes.RemoveAt(_throwExpressionScopes.Count - 1);
        }
    }

    /// <summary>
    /// 标记一次 throw 表达式解析：从最内层块记录向最近函数级记录逐层置位。
    /// </summary>
    /// <param name="hasExplicitCause">是否带显式 from 原因</param>
    public void MarkThrowExpression(bool hasExplicitCause)
    {
        for (var i = _throwExpressionScopes.Count - 1; i >= 0; i--)
        {
            var scope = _throwExpressionScopes[i];
            scope.HasThrowExpression = true;
            if (hasExplicitCause)
            {
                scope.HasExplicitCauseThrowExpression = true;
            }

            if (scope.IsFunctionScope)
            {
                break;
            }
        }
    }

    /// <summary>
    /// 获取缓存的源代码行（延迟初始化，避免在无错误时分割）
    /// 注意：保留空行以确保行号正确匹配
    /// </summary>
    public string[] SourceLines => field ??=
        string.IsNullOrEmpty(SourceCode) ? [] : SourceCode.Split('\n');

    private int[]? _containerDepthBefore;

    /// <summary>
    /// 获取指定令牌位置之前未闭合的容器（括号/方括号/花括号）嵌套深度。
    /// 深度表按令牌列表一次性预计算，避免解析大文件集合字面量时的二次扫描。
    /// </summary>
    public int GetContainerDepthBefore(int tokenIndex)
    {
        var count = _tokens.Count;
        var depths = _containerDepthBefore;
        if (depths is null || depths.Length != count + 1)
        {
            depths = new int[count + 1];
            var depth = 0;
            for (var i = 0; i < count; i++)
            {
                depths[i] = depth;
                switch (_tokens[i].Type)
                {
                    case LangTokenType.LeftParen:
                    case LangTokenType.LeftBracket:
                    case LangTokenType.LeftBrace:
                    case LangTokenType.QuestionLeftBracket:
                        depth++;
                        break;
                    case LangTokenType.RightParen:
                    case LangTokenType.RightBracket:
                    case LangTokenType.RightBrace:
                        if (depth > 0) depth--;
                        break;
                }
            }
            depths[count] = depth;
            _containerDepthBefore = depths;
        }

        var index = Math.Clamp(tokenIndex, 0, count);
        return depths[index];
    }

    /// <summary>
    /// 获取令牌列表
    /// </summary>
    public List<LangToken> Tokens => _tokens;

    /// <summary>
    /// 获取当前令牌
    /// </summary>
    public LangToken CurrentToken => CurrentIndex >= _tokens.Count
        ? CreateEndOfFileToken()
        : _tokens[CurrentIndex];

    /// <summary>
    /// 创建文件结束标记
    /// 注意：行号/列号必须取自最后一个真实标记，而不是标记下标，
    /// 否则在 EOF 处报错时会显示成 "第 N 行"（N 为标记数量）这类无意义的位置
    /// </summary>
    private LangToken CreateEndOfFileToken()
    {
        if (_tokens.Count == 0)
        {
            return new LangToken("", LangTokenType.EndOfFile, 1, 1);
        }

        var last = _tokens[^1];
        return new LangToken("", LangTokenType.EndOfFile, last.Line, last.Column + last.Value.Length);
    }

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="tokens">令牌列表</param>
    /// <param name="sourceCode">源代码</param>
    /// <param name="fileName">文件名</param>
    public ParserContext(List<LangToken> tokens, string? sourceCode = null, string? fileName = null)
    {
        _tokens = tokens;
        SourceCode = sourceCode;
        FileName = fileName;
        CurrentIndex = 0;
        _recursionDepth = 0;
    }

    /// <summary>
    /// 查看后续 Token
    /// </summary>
    /// <param name="offset">偏移量（默认为1）</param>
    /// <returns>后续令牌</returns>
    public LangToken Peek(int offset = 1)
    {
        return CurrentIndex + offset >= _tokens.Count
            ? CreateEndOfFileToken()
            : _tokens[CurrentIndex + offset];
    }

    /// <summary>
    /// 获取 Token 索引缓存（延迟初始化）
    /// </summary>
    /// <returns>Token 索引缓存实例</returns>
    public TokenIndexCache GetTokenIndexCache()
    {
        if (!EnableTokenIndexCache)
        {
            // 如果未启用缓存，返回一个新的未构建索引的实例
            return new TokenIndexCache(_tokens);
        }

        if (_tokenIndexCache is null)
        {
            _tokenIndexCache = new TokenIndexCache(_tokens);
            _tokenIndexCache.BuildIndex();
        }

        return _tokenIndexCache;
    }

    /// <summary>
    /// 进入递归层级（用于防止栈溢出）
    /// </summary>
    /// <exception cref="Error.SyntaxError">当递归深度超过限制时抛出</exception>
    public void EnterRecursion()
    {
        if (++_recursionDepth > 500)
        {
            throw new SyntaxError(
                "表达式嵌套过深",
                0,
                0,
                "表达式嵌套层数超过最大限制（500层），可能存在无限递归");
        }
    }

    /// <summary>
    /// 退出递归层级
    /// </summary>
    public void ExitRecursion()
    {
        _recursionDepth--;
    }
}
