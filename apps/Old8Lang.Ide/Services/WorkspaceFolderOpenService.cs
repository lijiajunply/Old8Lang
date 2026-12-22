using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;

using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Services;

/// <summary>打开工作区文件夹编排所需的宿主状态与回调。</summary>
public interface IWorkspaceFolderOpenHost
{
    void CloseInterpreterSession(string reason);
    void OnProjectRootOrModeInvalidated();
    void ClearRunDiagnostic();
    void ClearProjectSelections();
    void ApplyActiveProjectContext(WorkspaceState state, string? documentPath, bool restoreSelection);
    string DefaultEnvironmentLabel { get; }
    string SelectedEnvironment { get; set; }
    string WorkspaceTitle { get; set; }
    ExecutionMode SelectedMode { get; set; }
    void LoadProjectScripts(WorkspaceState state);
    bool HasOld8OpenTabs();
    Task RestartLspAsync();
    Task OpenFileAsync(string filePath);
    string StatusBarMessage { get; set; }
}

/// <summary>
/// 打开文件夹/项目编排：切换工作区状态、刷新文件树与环境、应用项目上下文与脚本，
/// 必要时重启 LSP 并自动打开项目 main 入口。
/// </summary>
public sealed class WorkspaceFolderOpenService(
    WorkspaceService workspaceService,
    WorkspaceExplorerViewModel workspaceExplorer,
    IWorkspaceFolderOpenHost host)
{
    public async Task OpenFolderAsync(string folderPath)
    {
        host.CloseInterpreterSession("项目/工作区已切换，解释会话已关闭。");
        var state = workspaceService.OpenFolderOrProject(folderPath);
        host.OnProjectRootOrModeInvalidated();
        host.ClearRunDiagnostic();
        workspaceExplorer.ReplaceFileTree(workspaceService.BuildFileTree());

        host.ClearProjectSelections();
        host.ApplyActiveProjectContext(state, documentPath: null, restoreSelection: false);

        workspaceExplorer.ReplaceEnvironments(state.AvailableEnvironments);

        host.SelectedEnvironment = host.DefaultEnvironmentLabel;

        if (state.Kind == WorkspaceKind.Project)
        {
            var projName = state.ProjectConfig?.ProjectName ?? Path.GetFileName(state.RootDirectory);
            host.WorkspaceTitle = state.ConfigError is null
                ? $"项目：{projName} ({state.RootDirectory})"
                : $"项目配置错误：{state.ConfigError}";

            if (state.ProjectConfig is not null)
            {
                host.SelectedMode = WorkspaceService.ParseRuntimeName(state.ProjectConfig.Old8Lang.Runtime);
            }
        }
        else
        {
            host.WorkspaceTitle = $"文件夹：{state.RootDirectory}";
        }

        host.LoadProjectScripts(state);

        if (host.HasOld8OpenTabs())
        {
            await host.RestartLspAsync();
        }

        // 若项目有 main 入口且存在，自动打开
        if (state.Kind == WorkspaceKind.Project && state.ProjectConfig?.Main is { Length: > 0 } mainRel &&
            state.RootDirectory is not null)
        {
            var mainPath = Path.GetFullPath(Path.Combine(state.RootDirectory, mainRel));
            if (File.Exists(mainPath))
            {
                await host.OpenFileAsync(mainPath);
            }
        }

        host.StatusBarMessage = $"工作区已打开：{state.RootDirectory}";
    }
}
