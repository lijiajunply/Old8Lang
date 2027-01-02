using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Frontend;
using Old8Lang.LangParser;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.TypeSystem;
using Old8Lang.Profiler;

namespace Old8Lang.Interpreter;

/// <summary>
/// Old8Lang 解释器核心类，负责将代码转换为抽象语法树并执行
/// </summary>
/// <remarks>
/// 解释器是Old8Lang的核心组件之一，提供了代码的词法分析、语法分析和执行功能。
/// 它支持两种运行模式：解释模式和 IL 模式（通过与编译器协同工作）。
/// </remarks>
public class LangInterpreter : ILangInterpreter, ISourceContextProvider
{
    /// <summary>
    /// 变量管理器，负责管理解释器运行时的变量和作用域
    /// </summary>
    public VariateManager Manager { get; } = new();

    /// <summary>
    /// 类型注解管理器，负责类型注解的解析和验证
    /// </summary>
    public TypeAnnotationManager TypeAnnotationManager { get; }

    /// <summary>
    /// 性能监控器（可选）
    /// </summary>
    public IPerformanceMonitor? PerformanceMonitor { get; set; }

    /// <inheritdoc />
    public Debugging.IDebugExecutionHook? DebugHook { get; set; }

    /// <summary>
    /// 源代码
    /// </summary>
    private string? SourceCode { get; set; }

    /// <summary>
    /// 输出提供者，用于控制解释器的输出方式
    /// </summary>
    public AbsOutputProvider OutputProvider { get; set; }

    /// <summary>
    /// 是否启用编译优化
    /// </summary>
    public bool IsCompileOptimization { get; set; }

    /// <summary>
    /// 模块缓存，用于存储已解析的模块，提高导入性能
    /// 键为模块的绝对路径，值为解析后的BlockStatement
    /// </summary>
    public Dictionary<string, BlockStatement> ModuleCache { get; set; } = new();

    /// <inheritdoc />
    public IReadOnlySet<string> ModulePreprocessorSymbols { get; private set; } = new HashSet<string>();

    /// <summary>
    /// 初始化LangInterpreter实例
    /// </summary>
    /// <remarks>使用进程默认模块目录，这是 CLI 与既有测试的兼容路径。</remarks>
    public LangInterpreter() : this((IPerformanceMonitor?)null)
    {
    }

    /// <summary>
    /// 初始化LangInterpreter实例，并指定性能监控器
    /// </summary>
    /// <param name="performanceMonitor">性能监控器（可选）</param>
    /// <remarks>
    /// 未指定模块目录时使用进程默认目录，这是 CLI 与既有测试的兼容路径。
    /// 嵌入式宿主应通过宿主组合根创建解释器并传入自己的模块目录。
    /// </remarks>
    public LangInterpreter(IPerformanceMonitor? performanceMonitor)
        : this(performanceMonitor, StandardLibraryRegistry.DefaultCatalog)
    {
    }

    /// <summary>
    /// 初始化使用指定标准库目录的解释器。
    /// </summary>
    /// <param name="standardLibraries">宿主提供的模块目录。</param>
    public LangInterpreter(StandardLibraryCatalog standardLibraries)
        : this(null, standardLibraries)
    {
    }

    /// <summary>
    /// 初始化解释器，并指定性能监控器和模块目录。
    /// </summary>
    /// <param name="performanceMonitor">性能监控器（可选）。</param>
    /// <param name="standardLibraries">宿主提供的模块目录。</param>
    /// <param name="dslPlugins">宿主提供的 DSL 插件目录；为 null 时使用进程默认目录。</param>
    public LangInterpreter(
        IPerformanceMonitor? performanceMonitor,
        StandardLibraryCatalog standardLibraries,
        Runtime.Dsl.DslPluginDirectory? dslPlugins = null)
    {
        ArgumentNullException.ThrowIfNull(standardLibraries);
        PerformanceMonitor = performanceMonitor;
        if (performanceMonitor is PerformanceMonitor concretePerformanceMonitor)
        {
            concretePerformanceMonitor.SetObjectPoolStatisticsSource(ObjectPoolManager.Instance.GetAllStats);
        }
        Manager.StandardLibraries = standardLibraries;
        Manager.DslPlugins = dslPlugins ?? Runtime.Dsl.DslPluginRegistry.DefaultDirectory;
        Manager.Interpreter = this;
        OutputProvider = new ConsoleOutputProvider(Manager);
        Manager.LangInfo ??= Apis.ReadJson();

        // 初始化类型注解管理器
        TypeAnnotationManager = new TypeAnnotationManager(Manager);

        // 初始化类型检查器
        TypeChecker.Initialize(Manager);

        // 注册全局对象
        Manager.Set(new LangId("Task"), TaskClassLangValue.GetInstance());
        Manager.Set(new LangId("DateTime"), DateTimeClassLangValue.GetInstance());
        Manager.Set(new LangId("TimeSpan"), TimeSpanClassLangValue.GetInstance());
        Manager.Set(new LangId("Thread"), ThreadClassLangValue.GetInstance());
        Manager.Set(new LangId("TaskScheduler"), TaskSchedulerClassLangValue.GetInstance());
        Manager.Set(new LangId("Bytes"), BytesConstructor.GetInstance());
        Manager.Set(new LangId("CancellationTokenSource"), CancellationTokenSourceConstructor.GetInstance());
        Manager.Set(new LangId("TaskCompletionSource"), TaskCompletionSourceConstructor.GetInstance());
        Manager.Set(new LangId("Assert"), AssertClassLangValue.GetInstance());
        Manager.Set(new LangId("TestRunner"), TestRunnerClassLangValue.GetInstance());
        Manager.Set(new LangId("Mock"), MockLibClassLangValue.GetInstance());
    }

    /// <summary>
    /// 支持传递文件名以获取更准确的错误信息
    /// </summary>
    /// <param name="code">要编译的Old8Lang代码</param>
    /// <param name="fileName">源代码文件名（可选）</param>
    /// <returns>表示整个程序的块语句</returns>
    /// <exception cref="SyntaxError">当代码语法错误时抛出</exception>
    public BlockStatement Build(string code, string? fileName = null)
    {
        return Build(code, fileName, null);
    }

    /// <summary>
    /// 支持传递文件名和预编译符号以获取更准确的错误信息
    /// </summary>
    /// <param name="code">要编译的Old8Lang代码</param>
    /// <param name="fileName">源代码文件名（可选）</param>
    /// <param name="preprocessorSymbols">预编译符号管理器（可选）</param>
    /// <returns>表示整个程序的块语句</returns>
    /// <exception cref="SyntaxError">当代码语法错误时抛出</exception>
    public BlockStatement Build(string code, string? fileName, PreprocessorSymbols? preprocessorSymbols)
    {
        var entrySymbols = new HashSet<string>(
            preprocessorSymbols?.GetDefinedSymbols() ?? new HashSet<string>(), StringComparer.Ordinal);
        ModulePreprocessorSymbols = entrySymbols;
        // 入口文件自己的 #define/#undef 只影响入口文件（逐文件预处理），调用方符号表不被修改。
        var entryCopy = preprocessorSymbols is null ? null : new PreprocessorSymbols(entrySymbols);
        return BuildCore(code, fileName, entryCopy, moduleScope: false);
    }

    /// <summary>
    /// 模块构建入口：模块在独立作用域执行，内建 Result/CaptureAsync 不因调用方已绑定同名符号而跳过注入。
    /// </summary>
    public BlockStatement BuildModule(string code, string? fileName, PreprocessorSymbols? preprocessorSymbols = null) =>
        BuildCore(code, fileName, new PreprocessorSymbols(
            preprocessorSymbols?.GetDefinedSymbols() ?? ModulePreprocessorSymbols), moduleScope: true);

    private BlockStatement BuildCore(string code, string? fileName, PreprocessorSymbols? preprocessorSymbols, bool moduleScope)
    {
        var previousSourceCode = SourceCode;
        SourceCode = code;
        var previousPath = Manager.Path;
        // 模块解析只临时切换路径；解析嵌套模块后恢复到调用方入口路径，
        // 避免污染其它目录下的相对导入解析。
        Manager.Path = fileName ?? "";
        try
        {
            var debugHook = DebugHook;
            return SourceParser.Parse(code, new SourceParseOptions
            {
                FileName = fileName,
                PreprocessorSymbols = preprocessorSymbols,
                ModuleScope = moduleScope,
                ContextProvider = this,
                IsGlobalDefined = name => Manager.GetAny(new LangId(name)) is not null,
                OnSourceLoaded = debugHook is null ? null : debugHook.OnSourceLoaded
            });
        }
        finally
        {
            if (moduleScope)
            {
                Manager.Path = previousPath;
                // 模块解析只临时使用模块源码与上下文提供者；解析结束后恢复入口脚本上下文，
                // 否则后续主脚本运行期错误的源码片段会指向最后一个模块。
                SourceCode = previousSourceCode;
            }
        }
    }

    /// <summary>
    /// 静态方法，将代码转换为标记流
    /// </summary>
    /// <param name="code">要标记化的Old8Lang代码</param>
    /// <returns>标记列表</returns>
    public static List<LangToken> Tokenize(string code)
    {
        return LangTokenizer.Tokenize(code);
    }

    /// <summary>
    /// 获取错误位置附近的源代码上下文，用于生成更友好的错误信息
    /// </summary>
    /// <param name="position">错误发生的位置信息</param>
    /// <returns>错误位置前后的源代码行数组</returns>
    public string[] GetSourceContext(SourcePosition position)
    {
        return GetSourceContextWindow(position).Lines;
    }

    /// <summary>
    /// 获取错误位置附近的源代码上下文及其起始行号
    /// </summary>
    /// <param name="position">错误发生的位置信息</param>
    /// <returns>上下文窗口（行数组 + 首行真实行号）</returns>
    public SourceContextWindow GetSourceContextWindow(SourcePosition position)
    {
        if (string.IsNullOrEmpty(SourceCode))
        {
            return SourceContextWindow.Empty;
        }

        var lines = SplitSourceLines(SourceCode);
        var contextLines = new List<string>();

        // 确保行号至少为1，然后转换为0-based索引
        var safeLine = Math.Max(1, position.Line);
        var zeroBasedLine = safeLine - 1;

        // 获取错误行前后各2行，最多显示5行上下文
        var startLine = Math.Max(0, zeroBasedLine - 2);
        var endLine = Math.Min(lines.Length - 1, zeroBasedLine + 2);

        // 收集上下文行
        for (var i = startLine; i <= endLine; i++)
        {
            contextLines.Add(lines[i]);
        }

        // 起始行号按 1 起始回传，供错误渲染器标注真实行号
        return new SourceContextWindow([.. contextLines], startLine + 1);
    }

    /// <summary>
    /// 按行切分源代码
    /// </summary>
    /// <param name="sourceCode">源代码</param>
    /// <returns>源代码行数组</returns>
    /// <remarks>
    /// 必须保留空行：上下文行数组的下标要与真实行号一一对应，
    /// 一旦丢弃空行，错误位置标注就会整体前移。
    /// </remarks>
    internal static string[] SplitSourceLines(string sourceCode)
    {
        return sourceCode
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n');
    }

}
