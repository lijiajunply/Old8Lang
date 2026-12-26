using System.Globalization;
using Old8Lang.Interpreter;
using Old8Lang.ProjectManagement;
using Old8Lang.Testing.Coverage;

namespace Old8Lang.App.Testing;

/// <summary>
/// <c>--coverage</c> 的一次运行：结束时写出报告并显示总行覆盖率，脚本失败时同样写出
/// </summary>
public sealed class CoverageSession : IDisposable
{
    private static string? _reportPath;

    private readonly CoverageCollector _collector;
    private readonly string _mode;
    private readonly IDisposable? _scope;

    private CoverageSession(string mode, string filePath, LangInterpreter? interpreter)
    {
        _mode = mode;
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? Directory.GetCurrentDirectory();
        _collector = new CoverageCollector(ProjectConfig.FindProjectRoot(directory) ?? directory);
        if (interpreter is not null)
        {
            interpreter.DebugHook = new CoverageHook(_collector);
        }
        else
        {
            // 编译型后端在编译每个源文件时查询当前收集目标
            _scope = _collector.Activate();
        }
    }

    /// <summary>要求收集覆盖率、但还没有运行任何脚本</summary>
    public static bool IsPending { get; private set; }

    /// <summary>设置报告路径；同名旧报告会先删除，避免 CI 读到上次的结果</summary>
    public static void Configure(string? reportPath)
    {
        _reportPath = reportPath;
        IsPending = reportPath is not null;
        if (reportPath is not null && File.Exists(reportPath))
        {
            File.Delete(reportPath);
        }
    }

    /// <summary>提示当前命令不支持覆盖率，返回失败退出码</summary>
    public static int ReportUnsupported()
    {
        ExecutionOutput.WriteLine("错误: --coverage 只能在运行脚本时使用（-f、-il、-vm）");
        return 1;
    }

    /// <summary>开始收集解释模式的覆盖率；没有要求收集时返回空</summary>
    public static CoverageSession? Begin(LangInterpreter interpreter, string filePath) =>
        Begin("interpreter", filePath, interpreter);

    /// <summary>开始收集 IL 或虚拟机模式的覆盖率，必须在编译脚本之前调用</summary>
    public static CoverageSession? BeginCompiled(string mode, string filePath) => Begin(mode, filePath, null);

    private static CoverageSession? Begin(string mode, string filePath, LangInterpreter? interpreter)
    {
        if (_reportPath is null)
        {
            return null;
        }

        IsPending = false;
        return new CoverageSession(mode, filePath, interpreter);
    }

    public void Dispose()
    {
        _scope?.Dispose();

        // 脚本本身无法解析时没有任何数据，写出空报告会被当成 100%。
        if (!_collector.HasSources)
        {
            return;
        }

        var files = _collector.GetFiles();
        CoberturaReportWriter.Write(_reportPath!, _collector, _mode);
        var total = files.Sum(file => file.Lines.Count);
        var covered = files.Sum(file => file.Lines.Count(line => line.Hits > 0));
        var rate = total == 0 ? "没有可执行行" : (100d * covered / total).ToString("0.0", CultureInfo.InvariantCulture) + "%";
        ExecutionOutput.WriteLine($"行覆盖率: {rate}（{covered}/{total} 行，{files.Count} 个文件），报告: {_reportPath}");
    }
}
