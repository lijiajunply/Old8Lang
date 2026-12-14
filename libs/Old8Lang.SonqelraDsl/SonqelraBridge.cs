using System.Collections;
using System.Reflection;
using System.Runtime.Loader;
using Old8Lang.Runtime.Dsl;

namespace Old8Lang.SonqelraDsl;

/// <summary>
/// 一次 Sonqelra 编译的领域负载：保留编译结果与源文件基准目录。
/// </summary>
internal sealed class SonqelraCompilation(object result, string filename, string sourceDirectory)
{
    /// <summary>Sonqelra.Lang 的 CompilationResult 实例。</summary>
    public object Result { get; } = result;

    /// <summary>传给 Sonqelra 编译器的文件名。</summary>
    public string Filename { get; } = filename;

    /// <summary>相对导入与默认导出的基准目录。</summary>
    public string SourceDirectory { get; } = sourceDirectory;
}

/// <summary>
/// 通过反射调用 Sonqelra.Lang 的桥接层。
/// </summary>
/// <remarks>
/// 适配插件不引用 Sonqelra 程序集；<c>Sonqelra.Lang</c> 及随包依赖由宿主包目录探针在运行时解析。
/// 这里只缓存两个入口方法，并把 Sonqelra 的 1 起始行列转成契约的 1 起始行、0 起始列。
/// </remarks>
internal sealed class SonqelraBridge
{
    private const string CompilerTypeName = "Sonqelra.Lang.Compiler";
    private const string ExportsTypeName = "Sonqelra.Lang.Exports";
    private const string LangAssemblyName = "Sonqelra.Lang";
    private const string ErrorCode = "SONQELRA_DSL_ERROR";

    private static readonly Lazy<SonqelraBridge> LazyInstance =
        new(Create, LazyThreadSafetyMode.ExecutionAndPublication);

    public static SonqelraBridge Instance => LazyInstance.Value;

    private readonly MethodInfo _compileSource;
    private readonly MethodInfo _executeExports;

    private SonqelraBridge(MethodInfo compileSource, MethodInfo executeExports)
    {
        _compileSource = compileSource;
        _executeExports = executeExports;
    }

    public SonqelraCompilation Compile(DslPluginRequest request)
    {
        var filename = request.HasSourceFile ? request.SourceFile : $"<{request.DslId}>";
        object? result;
        try
        {
            result = _compileSource.Invoke(null, [request.Body, filename]);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            throw MapException(exception.InnerException, filename);
        }

        if (result is null)
        {
            throw new DslPluginException(ErrorCode, "Sonqelra 编译未返回结果。");
        }

        return new SonqelraCompilation(result, filename, request.SourceDirectory);
    }

    public int ExecuteExports(SonqelraCompilation compilation, string baseDirectory)
    {
        try
        {
            _executeExports.Invoke(null, [compilation.Result, baseDirectory, null]);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            throw MapException(exception.InnerException, compilation.Filename);
        }

        return CountExports(compilation);
    }

    public string Describe(SonqelraCompilation compilation)
    {
        var lines = new List<string>();
        foreach (var scoreResult in ReadItems(compilation.Result, "Scores"))
        {
            var score = ReadProperty(scoreResult, "Score");
            var title = ReadProperty(score, "Title") as string ?? "";
            var tracks = ReadItems(score, "Tracks").Count;
            lines.Add($"score \"{title}\": tracks={tracks}");
        }

        foreach (var plan in ReadItems(compilation.Result, "Exports"))
        {
            var format = ReadProperty(plan, "Format") as string ?? "";
            var path = ReadProperty(plan, "Path") as string ?? "";
            lines.Add($"export {format} \"{path}\"");
        }

        return string.Join("\n", lines);
    }

    public int CountExports(SonqelraCompilation compilation) =>
        ReadItems(compilation.Result, "Exports").Count;

    private static SonqelraBridge Create()
    {
        var langAssembly = AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(LangAssemblyName));
        var compilerType = langAssembly.GetType(CompilerTypeName, throwOnError: true)!;
        var exportsType = langAssembly.GetType(ExportsTypeName, throwOnError: true)!;

        var compileSource = compilerType.GetMethod(
            "CompileSource",
            BindingFlags.Public | BindingFlags.Static,
            [typeof(string), typeof(string)]) ?? throw new MissingMethodException(
            CompilerTypeName, "CompileSource(string, string)");

        var executeExports = exportsType
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .SingleOrDefault(method => method.Name == "Execute" && method.GetParameters().Length == 3)
            ?? throw new MissingMethodException(ExportsTypeName, "Execute(CompilationResult, string, dictionary)");

        return new SonqelraBridge(compileSource, executeExports);
    }

    /// <summary>
    /// 把 Sonqelra 异常链中的源码跨度映射为插件诊断：正文错误给正文位置，导入文件错误给关联位置。
    /// </summary>
    private static DslPluginException MapException(Exception exception, string compileFilename)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var span = current.GetType().GetProperty("Span")?.GetValue(current);
            if (span is null)
            {
                continue;
            }

            var filename = ReadProperty(span, "Filename") as string ?? "";
            var start = ReadProperty(span, "Start");
            var line = ToInt(ReadProperty(start, "Line"), 1);
            var column = Math.Max(ToInt(ReadProperty(start, "Column"), 1) - 1, 0);

            if (string.Equals(filename, compileFilename, StringComparison.Ordinal))
            {
                return new DslPluginException(
                    ErrorCode,
                    current.Message,
                    bodyLine: line,
                    bodyColumn: column,
                    innerException: exception);
            }

            if (filename.Length > 0)
            {
                return new DslPluginException(
                    ErrorCode,
                    current.Message,
                    bodyLine: 1,
                    bodyColumn: 0,
                    relatedFile: filename,
                    relatedLine: line,
                    relatedColumn: column,
                    innerException: exception);
            }
        }

        return new DslPluginException(
            ErrorCode,
            $"Sonqelra 执行失败：{exception.Message}",
            innerException: exception);
    }

    private static List<object> ReadItems(object? owner, string propertyName)
    {
        if (owner is null || ReadProperty(owner, propertyName) is not IEnumerable enumerable)
        {
            return [];
        }

        var items = new List<object>();
        foreach (var item in enumerable)
        {
            if (item is not null)
            {
                items.Add(item);
            }
        }

        return items;
    }

    private static object? ReadProperty(object? owner, string propertyName) =>
        owner?.GetType().GetProperty(propertyName)?.GetValue(owner);

    private static int ToInt(object? value, int fallback) =>
        value is null ? fallback : Convert.ToInt32(value);
}
