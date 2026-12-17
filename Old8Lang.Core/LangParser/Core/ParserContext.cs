using Old8Lang.Error;

namespace Old8Lang.LangParser.Core;

/// <summary>
/// 解析器共享上下文，管理 tokens、索引、源代码等状态
/// </summary>
public class ParserContext
{
    private readonly List<LangToken> _tokens;
    private TokenIndexCache? _tokenIndexCache; // Token 索引缓存
    private int _recursionDepth; // 递归深度计数器
    private int _loopDepth; // 当前解析位置所在的循环嵌套层数
    private int _catchDepth; // 当前解析位置所在的 catch 处理体嵌套层数
    private readonly List<SyntaxError> _syntaxErrors = [];

    /// <summary>
    /// 已记录、并经过局部恢复的语法错误（保持出现顺序）。
    /// </summary>
    public IReadOnlyList<SyntaxError> SyntaxErrors => _syntaxErrors;

    public void RecordSyntaxError(SyntaxError error) => _syntaxErrors.Add(error);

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

    private string[]? _sourceLines;

    /// <summary>
    /// 获取缓存的源代码行（延迟初始化，避免在无错误时分割）
    /// 注意：保留空行以确保行号正确匹配
    /// </summary>
    public string[] SourceLines => _sourceLines ??=
        string.IsNullOrEmpty(SourceCode) ? Array.Empty<string>() : SourceCode.Split('\n');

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
            throw new Error.SyntaxError(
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
