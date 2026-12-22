using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Services;

/// <summary>运行/调试配置解析所需的宿主状态。</summary>
public interface IRunConfigurationHost
{
    WorkspaceState ActiveProjectContext { get; }
    string? ActiveDocumentFilePath { get; }
    ExecutionMode SelectedMode { get; }
    string SelectedEnvironment { get; }
    string DefaultEnvironmentLabel { get; }
    string PreprocessorSymbolsText { get; }
}

/// <summary>
/// 运行与调试入口解析编排：根据当前活动文档、项目上下文、模式与环境设置构造运行配置，
/// 并解析当前入口、项目入口及带覆盖入口的解析结果。
/// </summary>
public sealed class RunConfigurationService(
    WorkspaceService workspaceService,
    IRunConfigurationHost host)
{
    public (string? EntryPath, string? Error) ResolveCurrentEntry()
        => workspaceService.ResolveEntryFile(
            BuildCurrentRunConfig(null),
            host.ActiveDocumentFilePath,
            host.ActiveProjectContext);

    public (string? EntryPath, string? Error) ResolveEntryForAction(string? entryOverride, bool projectEntryOnly)
    {
        if (entryOverride is not null)
        {
            return workspaceService.ResolveEntryFile(
                BuildCurrentRunConfig(entryOverride),
                host.ActiveDocumentFilePath,
                host.ActiveProjectContext);
        }

        return projectEntryOnly ? ResolveProjectEntry() : ResolveCurrentEntry();
    }

    public (string? EntryPath, string? Error) ResolveProjectEntry()
    {
        var context = host.ActiveProjectContext;
        if (context.Kind != WorkspaceKind.Project)
        {
            return (null, "当前文档不属于项目，无法运行项目入口。");
        }

        if (context.ConfigError is not null)
        {
            return (null, $"项目配置错误：{context.ConfigError}");
        }

        return workspaceService.ResolveEntryFile(
            BuildCurrentRunConfig(null),
            activeDocumentPath: null,
            context);
    }

    public RunConfiguration BuildCurrentRunConfig(string? entryOverride) => new()
    {
        EntryFilePath = entryOverride,
        ExplicitMode = host.SelectedMode,
        EnvironmentName = host.SelectedEnvironment == host.DefaultEnvironmentLabel ? null : host.SelectedEnvironment,
        WorkingDirectory = host.ActiveProjectContext.RootDirectory
                          ?? workspaceService.Current.RootDirectory
                          ?? (host.ActiveDocumentFilePath is not null ? Path.GetDirectoryName(host.ActiveDocumentFilePath) : null),
        PreprocessorSymbols = [.. ParsePreprocessorSymbols()]
    };

    public IReadOnlyList<string> ParsePreprocessorSymbols()
        => host.PreprocessorSymbolsText.Split(
            [';', ',', ' '],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
