using Old8Lang.ProjectManagement;
using Old8Lang.Testing;

namespace Old8Lang.App.Testing;

/// <summary>显式测试运行选项（由 CLI 全局选项解析）。</summary>
public sealed record TestRunOptions(
    bool Enabled,
    string? RunId,
    IReadOnlyList<string> Filters,
    string? EventsPath,
    string? JUnitPath = null);

/// <summary>显式测试运行入口：把 CLI 选项接入 Runtime TestRunner 的事件与筛选。</summary>
public static class TestModeSession
{
    private static TestRunOptions? _options;

    public static void Configure(TestRunOptions options)
    {
        _options = options;

        // 上次的报告必须先删除：脚本在开始测试前就失败时，CI 不应读到旧结果。
        if (options.JUnitPath is not null && File.Exists(options.JUnitPath))
        {
            File.Delete(options.JUnitPath);
        }
    }

    public static TestRunSession? BeginForFile(string filePath, string code)
    {
        var options = _options;
        if (options is null || !options.Enabled)
        {
            return null;
        }

        return new TestRunSession(options, filePath, code);
    }
}

/// <summary>
/// 单次测试文件执行会话；事件、筛选与统计由 Runtime 的 <see cref="TestRunRecorder"/> 统一完成，
/// 这里只负责按项目根计算相对路径。
/// </summary>
public sealed class TestRunSession : IDisposable
{
    private readonly TestRunRecorder _recorder;

    internal TestRunSession(TestRunOptions options, string filePath, string code)
    {
        _recorder = new TestRunRecorder(
            GetRelativePath(filePath), code, options.RunId ?? "", options.Filters, options.EventsPath, options.JUnitPath);
    }

    /// <summary>显式测试运行是否应以非零退出码结束</summary>
    public bool ShouldExitNonZero => _recorder.ShouldExitNonZero;

    public void MarkFailure(string message) => _recorder.MarkFailure(message);

    public void Dispose() => _recorder.Dispose();

    private static string GetRelativePath(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var directory = Path.GetDirectoryName(fullPath) ?? Directory.GetCurrentDirectory();
        var projectRoot = ProjectConfig.FindProjectRoot(directory);
        return projectRoot != null
            ? Path.GetRelativePath(projectRoot, fullPath)
            : Path.GetFileName(fullPath);
    }
}
