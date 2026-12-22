using System.Collections.ObjectModel;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Services;

/// <summary>会话快照保存所需的宿主状态与回调。</summary>
public interface ISessionPersistenceHost
{
    ObservableCollection<DocumentTabViewModel> OpenTabs { get; }
    DocumentTabViewModel? ActiveTab { get; }
    IReadOnlyList<string> RecentFiles { get; }
    ExecutionMode SelectedMode { get; }
    string SelectedEnvironment { get; }
    string DefaultEnvironmentLabel { get; }
    IReadOnlyList<BreakpointItemViewModel> Breakpoints { get; }
    string? LastScriptName { get; }
    IdeUiPreferences BuildUiPreferences();
}

/// <summary>
/// 会话持久化编排：汇总工作区根、打开/最近文件、活动文件、运行模式/环境、预处理符号、上次脚本与断点，
/// 应用界面偏好并写回会话状态（含 AppData 镜像）。
/// </summary>
public sealed class SessionPersistenceService(
    WorkspaceService workspaceService,
    RunConfigurationService runConfigurationService,
    ISessionPersistenceHost host)
{
    public void SaveSession()
    {
        try
        {
            var state = new IdeSessionState
            {
                WorkspaceRoot = workspaceService.Current.RootDirectory,
                OpenFiles = [.. host.OpenTabs.Where(t => !t.IsReadOnly).Select(t => t.FilePath)],
                ActiveFile = host.ActiveTab is { IsReadOnly: false } ? host.ActiveTab.FilePath : null,
                RecentFiles = [.. host.RecentFiles.Take(20)],
                SelectedMode = host.SelectedMode,
                SelectedEnvironment = host.SelectedEnvironment == host.DefaultEnvironmentLabel ? null : host.SelectedEnvironment,
                PreprocessorSymbols = [.. runConfigurationService.ParsePreprocessorSymbols()],
                LastScriptName = host.LastScriptName,
                Breakpoints = [.. host.Breakpoints.Select(b => new PersistedBreakpoint(
                    b.FilePath, b.Line, b.Enabled, b.Condition, b.HitCondition, b.LogMessage))]
            };
            host.BuildUiPreferences().ApplyToSession(state);
            workspaceService.SaveSessionState(state, workspaceService.Current.RootDirectory, mirrorToAppData: true);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
    }
}
