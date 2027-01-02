using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.LangParser;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Runtime.Options;
using Old8Lang.TypeSystem;

namespace Old8Lang.Frontend;

/// <summary>
/// 统一解析选项：与后端无关，完整描述入口/模块解析所需的运行时步骤。
/// </summary>
public sealed record SourceParseOptions
{
    /// <summary>源文件名（用于诊断与模块解析）。</summary>
    public string? FileName { get; init; }

    /// <summary>预定义预处理符号。</summary>
    public PreprocessorSymbols? PreprocessorSymbols { get; init; }

    /// <summary>
    /// 是否为孤立模块解析：模块使用独立类型别名作用域，并且内建 Result/CaptureAsync 总是注入。
    /// </summary>
    public bool ModuleScope { get; init; }

    /// <summary>诊断用源码上下文提供者；为空时使用基于当前源码文本的轻量提供者。</summary>
    public ISourceContextProvider? ContextProvider { get; init; }

    /// <summary>查询调用方全局作用域中是否已定义指定名称（用于决定是否注入 Result/CaptureAsync）。</summary>
    public Func<string, bool>? IsGlobalDefined { get; init; }

    /// <summary>解析完成后回调（供宿主调试钩子接收源文件加载事件）。</summary>
    public Action<string, BlockStatement>? OnSourceLoaded { get; init; }
}

/// <summary>
/// 不依赖解释器后端的统一源码解析入口。
/// 完整保留原 <c>LangInterpreter.BuildCore</c> 的 6 项运行时步骤：
/// ① 源上下文设置；② 词法/语法分析；③ 类型别名与 comptime 状态清理/模块登记；
/// ④ 契约校验；⑤ Result/CaptureAsync 前导注入；⑥ try-else 定值赋值校验与文件头指令应用。
/// </summary>
public static class SourceParser
{
    /// <summary>
    /// 解析入口源码（非模块作用域）。
    /// </summary>
    /// <param name="code">Old8Lang 源代码。</param>
    /// <param name="fileName">源文件名（可选）。</param>
    public static BlockStatement Parse(string code, string? fileName = null) =>
        Parse(code, new SourceParseOptions { FileName = fileName });

    /// <summary>
    /// 解析孤立模块源码：使用独立类型别名作用域并始终注入内建前导。
    /// </summary>
    /// <param name="code">Old8Lang 模块源代码。</param>
    /// <param name="fileName">模块文件名（可选）。</param>
    /// <param name="preprocessorSymbols">预定义预处理符号（可选）。</param>
    public static BlockStatement ParseModule(
        string code,
        string? fileName,
        PreprocessorSymbols? preprocessorSymbols = null) =>
        Parse(code, new SourceParseOptions
        {
            FileName = fileName,
            PreprocessorSymbols = preprocessorSymbols,
            ModuleScope = true
        });

    /// <summary>
    /// 按指定选项解析源码。
    /// </summary>
    /// <param name="code">Old8Lang 源代码。</param>
    /// <param name="options">解析选项。</param>
    /// <returns>程序根块语句。</returns>
    public static BlockStatement Parse(string code, SourceParseOptions options)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(options);

        var previousProvider = Old8Exception.CurrentSourceContextProvider;
        var provider = options.ContextProvider ?? new SourceTextContextProvider(code);
        try
        {
            Old8Exception.CurrentSourceContextProvider = provider;

            // 词法分析：将代码转换为标记流和文件头指令（支持预编译指令）
            var (tokens, headerDirectives) = LangTokenizer.TokenizeWithDirectives(code, options.PreprocessorSymbols);
            if (tokens is null)
                throw new SyntaxError(new SourcePosition(1, 1), "语法出错");

            // 语法分析：将标记流转换为抽象语法树
            var langParser = new LangParser.LangParser(tokens, headerDirectives, code, options.FileName);
            if (!options.ModuleScope)
            {
                TypeAliasRuntime.Clear();
                ComptimeRuntime.Clear();
            }

            var result = langParser.ParseProgram();
            if (options.ModuleScope)
                TypeAliasRuntime.PrepareModuleProgram(result, options.FileName ?? string.Empty);

            ContractProgramValidator.ValidateProgram(result, options.FileName);

            var isDefined = options.IsGlobalDefined ?? (static _ => false);
            ResultPrelude.Inject(
                result,
                tokens,
                includeResult: options.ModuleScope || !isDefined("Result"),
                includeCaptureAsync: options.ModuleScope || !isDefined("CaptureAsync"));

            // try 成功分支（else）的确定赋值：三种执行模式共用这一份语义检查。
            TryElseDefiniteAssignmentValidator.Validate(result);

            // 获取文件头指令并应用配置
            var directives = langParser.GetHeaderDirectives();
            IlCompilerOptions.ApplyHeaderDirectives(directives);

            if (options.FileName is not null)
                options.OnSourceLoaded?.Invoke(options.FileName, result);

            return result;
        }
        finally
        {
            if (options.ModuleScope)
            {
                // 模块解析只临时使用模块源码与上下文提供者；解析结束后恢复入口脚本上下文，
                // 否则后续主脚本运行期错误的源码片段会指向最后一个模块。
                Old8Exception.CurrentSourceContextProvider = previousProvider;
            }
        }
    }
}

/// <summary>
/// 轻量源码上下文提供者：只依赖当前源码文本，不携带解释器状态。
/// </summary>
public sealed class SourceTextContextProvider(string sourceCode) : ISourceContextProvider
{
    /// <inheritdoc />
    public SourceContextWindow GetSourceContextWindow(SourcePosition position)
    {
        if (string.IsNullOrEmpty(sourceCode))
        {
            return SourceContextWindow.Empty;
        }

        var lines = SplitSourceLines(sourceCode);
        var safeLine = Math.Max(1, position.Line);
        var zeroBasedLine = safeLine - 1;
        var startLine = Math.Max(0, zeroBasedLine - 2);
        var endLine = Math.Min(lines.Length - 1, zeroBasedLine + 2);

        var contextLines = new List<string>(Math.Max(0, endLine - startLine + 1));
        for (var i = startLine; i <= endLine; i++)
        {
            contextLines.Add(lines[i]);
        }

        // 起始行号按 1 起始回传，供错误渲染器标注真实行号。
        return new SourceContextWindow([.. contextLines], startLine + 1);
    }

    /// <summary>
    /// 按行切分源代码并保留空行：上下文行数组下标须与真实行号一一对应。
    /// </summary>
    internal static string[] SplitSourceLines(string sourceCode) =>
        sourceCode.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
}
