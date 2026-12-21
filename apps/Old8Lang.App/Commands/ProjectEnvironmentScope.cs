using Old8Lang.Runtime;
using Old8Lang.ProjectManagement;

namespace Old8Lang.App.Commands;

/// <summary>
/// 应用入口文件所在项目的环境变量，并在命令结束时恢复进程环境。
/// </summary>
internal sealed class ProjectEnvironmentScope : IDisposable
{
    private readonly Dictionary<string, string?> _originalValues = new(StringComparer.Ordinal);
    private bool _disposed;

    private ProjectEnvironmentScope()
    {
    }

    public static ProjectEnvironmentScope Apply(string entryFile, string? environment, bool printProjectInfo)
    {
        var scope = new ProjectEnvironmentScope();
        var entryDirectory = Path.GetDirectoryName(Path.GetFullPath(entryFile))
            ?? Directory.GetCurrentDirectory();
        var projectRoot = ProjectConfig.FindProjectRoot(entryDirectory);
        if (projectRoot is null)
        {
            return scope;
        }

        var projectConfig = ProjectConfig.LoadFromDirectory(projectRoot);
        if (projectConfig is null)
        {
            return scope;
        }

        var envManager = new EnvironmentManager(projectConfig, environment, projectRoot);
        if (printProjectInfo)
        {
            ExecutionOutput.WriteLine($"[项目模式] 环境: {envManager.CurrentEnvironment}");
            ExecutionOutput.WriteLine($"[项目模式] 运行时: {envManager.GetRuntimeMode()}");
        }

        foreach (var (key, value) in envManager.GetAllVariables())
        {
            if (string.IsNullOrEmpty(key))
            {
                continue;
            }

            scope._originalValues[key] = Environment.GetEnvironmentVariable(key);
            Environment.SetEnvironmentVariable(key, value);
        }

        return scope;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var (key, originalValue) in _originalValues)
        {
            Environment.SetEnvironmentVariable(key, originalValue);
        }

        _originalValues.Clear();
    }
}
