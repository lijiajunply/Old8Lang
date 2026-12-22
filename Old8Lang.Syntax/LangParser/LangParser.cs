using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser.Core;
using Old8Lang.LangParser.Parsers;

namespace Old8Lang.LangParser;

/// <summary>
/// LangParser 门面类，负责将标记流转换为抽象语法树(AST)
/// </summary>
/// <remarks>
/// 该类采用门面设计模式，作为所有解析器的统一入口，保持向后兼容性。
/// 内部委托给专门的解析器类处理不同类型的语法结构，包括：
/// - 语句解析(StatementParser)
/// - 表达式解析(ExpressionParser)
/// - 主表达式解析(PrimaryParser)
/// - 函数解析(FunctionParser)
/// - 类解析(ClassParser)
/// </remarks>
public class LangParser
{
    /// <summary>
    /// 解析器共享上下文，包含标记列表、源代码和文件名等信息
    /// </summary>
    private readonly ParserContext _context;
    
    /// <summary>
    /// 语句解析器，负责解析各种语句结构
    /// </summary>
    private readonly StatementParser _statementParser;
    
    /// <summary>
    /// 表达式解析器，负责解析各种表达式
    /// </summary>
    private readonly ExpressionParser _expressionParser;

    /// <summary>
    /// 解析期间已记录并恢复的语法错误（按出现顺序）。
    /// </summary>
    public IReadOnlyList<SyntaxError> SyntaxErrors => _context.SyntaxErrors;

    /// <summary>
    /// 构造函数，初始化所有解析器并解决它们之间的循环依赖
    /// </summary>
    /// <param name="tokens">词法分析生成的标记列表</param>
    /// <param name="sourceCode">原始源代码（用于错误信息生成）</param>
    /// <param name="fileName">源代码文件名（用于错误信息生成）</param>
    public LangParser(List<LangToken> tokens, string? sourceCode = null, string? fileName = null)
        : this(tokens, [], sourceCode, fileName)
    {
    }

    /// <summary>
    /// 构造函数（带文件头指令），初始化所有解析器并解决它们之间的循环依赖
    /// </summary>
    /// <param name="tokens">词法分析生成的标记列表</param>
    /// <param name="headerDirectiveTokens">文件头指令 token 列表</param>
    /// <param name="sourceCode">原始源代码（用于错误信息生成）</param>
    /// <param name="fileName">源代码文件名（用于错误信息生成）</param>
    public LangParser(List<LangToken> tokens, List<LangToken> headerDirectiveTokens, string? sourceCode = null, string? fileName = null)
    {
        // 1. 创建共享上下文，供所有解析器使用
        _context = new ParserContext(tokens, sourceCode, fileName);

        // 解析文件头指令
        foreach (var directiveToken in headerDirectiveTokens)
        {
            if (directiveToken.Type == LangTokenType.FileHeaderDirective)
            {
                // Token的Value格式为 "directiveName:directiveValue"
                var parts = directiveToken.Value.Split(':', 2);
                if (parts.Length == 2)
                {
                    var directive = new FileHeaderDirectiveInfo(parts[0], parts[1], directiveToken.Line);
                    _context.HeaderDirectives.AddDirective(directive);
                }
            }
        }

        // 2. 按特定顺序创建各个解析器，解决它们之间的循环依赖
        // 解析器之间的依赖关系：
        // - StatementParser 依赖 ExpressionParser, FunctionParser, ClassParser, PrimaryParser
        // - ExpressionParser 依赖 PrimaryParser
        // - FunctionParser 依赖 StatementParser, ExpressionParser
        // - ClassParser 依赖 StatementParser
        // - PrimaryParser 依赖 StatementParser, ExpressionParser, FunctionParser
        // 使用延迟加载（Lambda表达式）解决循环依赖问题
        // 首先创建FunctionParser（需要延迟加载StatementParser和ExpressionParser）
        var functionParser = new FunctionParser(
            _context,
            () => _statementParser!,
            () => _expressionParser!);

        // 创建LinqParser（需要延迟加载ExpressionParser）
        var linqParser = new LinqParser(
            _context,
            () => _expressionParser!);

        // 创建PrimaryParser（需要延迟加载StatementParser和ExpressionParser）
        var primaryParser = new PrimaryParser(
            _context,
            () => _statementParser!,
            () => _expressionParser!,
            functionParser,
            linqParser);

        // 创建ExpressionParser（仅依赖PrimaryParser）
        _expressionParser = new ExpressionParser(_context, primaryParser, functionParser);

        // 创建ClassParser（需要延迟加载StatementParser、ExpressionParser和FunctionParser）
        var classParser = new ClassParser(
            _context,
            () => _statementParser!,
            () => _expressionParser,
            () => functionParser);

        // 创建ExtensionParser（需要延迟加载FunctionParser）
        var extensionParser = new ExtensionParser(
            _context,
            () => functionParser);

        // 最后创建StatementParser（依赖所有其他解析器）
        _statementParser = new StatementParser(
            _context,
            _expressionParser,
            functionParser,
            classParser,
            primaryParser,
            extensionParser);
    }

    /// <summary>
    /// 解析程序的入口方法，将整个程序转换为抽象语法树
    /// </summary>
    /// <returns>表示整个程序的块语句(BlockStatement)</returns>
    /// <exception cref="SyntaxError">当解析过程中遇到语法错误时抛出</exception>
    /// <remarks>
    /// 语法规则：root = statement* ;
    /// 该方法会跳过空语句（单独的分号），并处理解析过程中可能出现的各种异常，
    /// 为异常添加上下文信息，使错误提示更加友好和有用。
    /// </remarks>
    public BlockStatement ParseProgram()
    {
        // 程序根块是独立编译单元：表达式位置的 throw 在解析期标记，供捕获信息开关使用
        var throwTracking = _context.EnterThrowExpressionScope(functionScope: true);
        try
        {
            var program = ParseProgramCore();
            program.HasThrowExpression = throwTracking.HasThrowExpression;
            program.HasExplicitCauseThrowExpression = throwTracking.HasExplicitCauseThrowExpression;
            return program;
        }
        finally
        {
            _context.ExitThrowExpressionScope();
        }
    }

    private BlockStatement ParseProgramCore()
    {
        var statements = new List<IOldLangTree>();
        _context.EnterDeclaredScope();
        try
        {
            // 循环解析所有语句，直到到达标记流末尾
            while (_context.CurrentIndex < _context.Tokens.Count)
            {
                // 分号和文档注释可以交错出现，统一作为声明间空白跳过
                // （文档注释会在 CollectPrecedingDocComments 中被处理）
                SkipTrivia();

                // 如果跳过分号和文档注释后到达文件末尾，退出循环
                if (_context.CurrentIndex >= _context.Tokens.Count)
                {
                    break;
                }

                // 解析一条语句并添加到语句列表中
                var parsedStatement = _statementParser.ParseStatement();
                statements.Add(parsedStatement);
                if (parsedStatement is SetStatement assigned && !string.IsNullOrEmpty(assigned.Id?.IdName))
                    _context.RecordDeclaredName(assigned.Id!.IdName);
            }

            if (_context.SyntaxErrors.Count > 0)
            {
                throw _context.SyntaxErrors[0];
            }

            // 返回包含所有语句的块语句
            SourcePosition startPos = default;
            SourcePosition endPos = default;
            if (_context.Tokens.Count > 0)
            {
                var first = _context.Tokens[0];
                var last = _context.Tokens[^1];
                startPos = new SourcePosition(first.Line, first.Column, _context.FileName, first.Value);
                endPos = new SourcePosition(last.Line, last.Column + Math.Max(1, last.Value.Length), _context.FileName, last.Value);
            }
            var program = new BlockStatement(statements, startPos, endPos);
            program.SetSyntaxHints(ScanSyntaxFeatureHints(_context.Tokens));
            return program;
        }
        catch (SyntaxError)
        {
            // 直接返回原始语法错误，不再重新包装
            throw;
        }
        catch (Exception ex)
        {
            // 处理其他类型的异常，转换为SyntaxError并添加上下文信息
            var currentToken = _context.CurrentToken;

            // 检查当前标记是否有效
            var tokenValue = currentToken.Type == LangTokenType.EndOfFile ? "<unknown>" : currentToken.Value;
            var line = currentToken.Line;
            var column = currentToken.Column;

            // 获取错误位置附近的源代码上下文
            SourceContextWindow context;
            try
            {
                context = GetSourceContextWindow(line);
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // 如果获取上下文失败，使用空窗口
                context = SourceContextWindow.Empty;
            }

            if (ex is Old8Exception old8Ex)
            {
                // 如果已经是Old8Exception，添加上下文信息后重新抛出
                throw new SyntaxError(
                    tokenValue,
                    line,
                    column,
                    _context.FileName,
                    $"解析错误：{old8Ex.Message}",
                    context);
            }

            // 其他类型的异常，转换为SyntaxError并添加上下文信息
            throw new SyntaxError(
                tokenValue,
                line,
                column,
                _context.FileName,
                $"解析时出现代码错误：{ex.Message}",
                context);
        }
        finally
        {
            _context.ExitDeclaredScope();
        }
    }

    /// <summary>
    /// 获取错误位置附近的源代码上下文及其起始行号
    /// </summary>
    /// <param name="line">错误发生的行号（从1开始）</param>
    /// <returns>上下文窗口（行数组 + 首行真实行号）</returns>
    private SourceContextWindow GetSourceContextWindow(int line)
    {
        // 使用上下文对象中缓存的分割结果，提高性能
        var lines = _context.SourceLines;

        if (lines.Length == 0)
        {
            return SourceContextWindow.Empty;
        }

        // 预分配容量，提高性能
        var contextLines = new List<string>(5);

        // line 为 1 起始行号，先换算成 0 起始下标
        var zeroBasedLine = Math.Max(0, line - 1);

        // 获取错误行前后各2行，最多显示5行上下文
        var startLine = Math.Max(0, zeroBasedLine - 2);
        var endLine = Math.Min(lines.Length - 1, zeroBasedLine + 2);

        // 收集上下文行
        for (var i = startLine; i <= endLine; i++)
        {
            contextLines.Add(lines[i]);
        }

        return new SourceContextWindow([.. contextLines], startLine + 1);
    }

    /// <summary>
    /// 获取文件头指令集合
    /// </summary>
    /// <returns>文件头指令集合</returns>
    public FileHeaderDirectives GetHeaderDirectives()
    {
        return _context.HeaderDirectives;
    }

    /// <summary>
    /// 解析单个表达式（供调试求值等复用主语法树的场景使用，不要求以分号结尾）
    /// </summary>
    /// <returns>表达式语法节点</returns>
    /// <exception cref="SyntaxError">表达式不完整、语法错误或存在尾随内容时抛出</exception>
    /// <remarks>
    /// 与 <see cref="ParseProgram"/> 共用同一套解析器，因此调试器求值不会出现
    /// “解释器能解析、求值器解析失败”的第二套语法。
    /// </remarks>
    public LangExpression ParseExpressionEntry()
    {
        SkipTrivia();

        var expression = _expressionParser.ParseExpression();

        SkipTrivia();

        if (_context.CurrentToken.Type != LangTokenType.EndOfFile)
        {
            var token = _context.CurrentToken;
            throw new SyntaxError(
                new SourcePosition(token.Line, token.Column, _context.FileName, token.Value),
                $"表达式之后存在无法解析的内容：'{token.Value}'",
                _context.SourceLines);
        }

        return expression;
    }

    /// <summary>
    /// 跳过表达式前后的空语句与文档注释
    /// </summary>
    private void SkipTrivia()
    {
        while (_context.CurrentToken.Type is LangTokenType.Semicolon or LangTokenType.DocComment)
        {
            _context.CurrentIndex++;
        }
    }

    /// <summary>
    /// 保守扫描标记流，记录源码是否可能出现影响编译前分析的语法特征。
    /// 只做字符串匹配，误报仅导致多执行一次分析，不会漏报。
    /// </summary>
    private static SyntaxFeatureHints ScanSyntaxFeatureHints(List<LangToken> tokens)
    {
        const SyntaxFeatureHints all =
            SyntaxFeatureHints.DeleteStatement |
            SyntaxFeatureHints.ConstDeclaration |
            SyntaxFeatureHints.LockCall |
            SyntaxFeatureHints.FunctionLikeDeclaration;
        var hints = SyntaxFeatureHints.Scanned;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Type == LangTokenType.Del)
            {
                hints |= SyntaxFeatureHints.DeleteStatement;
            }
            else if (token.Type is LangTokenType.Func or LangTokenType.Class or LangTokenType.Mixin
                         or LangTokenType.Interface or LangTokenType.Async or LangTokenType.Arrow
                         or LangTokenType.Extension)
            {
                hints |= SyntaxFeatureHints.FunctionLikeDeclaration;
            }
            else if (token.Type == LangTokenType.Identifier && token.Value.Length > 0)
            {
                // const 是类型注解标识符、lock 是普通调用标识符，二者都不是关键字；
                // 只检查标识符，避免文档注释/字符串里的同名子串带来大量误报。
                if (token.Value.Equals("lock", StringComparison.OrdinalIgnoreCase))
                {
                    hints |= SyntaxFeatureHints.LockCall;
                }

                if (token.Value.Contains("const", StringComparison.OrdinalIgnoreCase))
                {
                    hints |= SyntaxFeatureHints.ConstDeclaration;
                }
            }

            // 省略 func 关键字且无 -> 返回类型注解的函数声明形如 `name(params) { ... }`：
            // 参数列表结束后紧跟块起始（或 `if (...) {` 之类的误报，仅多扫一遍，无副作用）。
            if (token.Type == LangTokenType.LeftBrace &&
                i > 0 && tokens[i - 1].Type == LangTokenType.RightParen)
            {
                hints |= SyntaxFeatureHints.FunctionLikeDeclaration;
            }

            if ((hints & all) == all)
            {
                break;
            }
        }

        return hints;
    }

}
