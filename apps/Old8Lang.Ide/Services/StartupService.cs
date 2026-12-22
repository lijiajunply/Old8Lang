using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Services;

/// <summary>IDE 启动初始化所需的宿主状态与回调。</summary>
public interface IStartupHost
{
    IdeSettings CurrentSettings { get; }
    void ApplyGlobalSettings(IdeSettings settings);
    void ApplyUiPreferences(IdeUiPreferences preferences);
    void ApplyStartupAppearance();
    ExecutionMode SelectedMode { get; set; }
    string PreprocessorSymbolsText { get; set; }
    string StatusBarMessage { get; set; }
    void RestoreBreakpoints(IReadOnlyList<PersistedBreakpoint> breakpoints);
    void RestoreRecentFiles(IReadOnlyList<string> recentFiles);
    void RestoreLastScript(string? lastScriptName);
    Task OpenFolderAsync(string folderPath);
    Task OpenFileAsync(string filePath);
    IReadOnlyList<DocumentTabViewModel> OpenTabs { get; }
    DocumentTabViewModel? ActiveTab { get; set; }
    string LspStatusText { get; set; }
}

/// <summary>
/// IDE 启动编排：恢复会话与全局设置、应用外观与界面偏好、恢复断点/最近文件/上次脚本，
/// 重新打开工作区与文档，并同步初始运行模式与预处理器符号。
/// </summary>
public sealed class StartupService(
    WorkspaceService workspaceService,
    IdeSettingsStore settingsStore,
    LspClient lspClient,
    IStartupHost host)
{
    public async Task InitializeAsync()
    {
        var session = workspaceService.ResolveStartupSession(workspaceService.LoadSessionState());
        var settingsResult = settingsStore.Load(session);
        host.ApplyGlobalSettings(settingsResult.Settings);
        host.ApplyUiPreferences(IdeUiPreferences.FromSession(session));
        host.ApplyStartupAppearance();

        host.SelectedMode = session.SelectedMode ?? host.CurrentSettings.Run.DefaultExecutionMode;

        if (session.PreprocessorSymbols.Count > 0)
        {
            host.PreprocessorSymbolsText = string.Join(";", session.PreprocessorSymbols);
        }
        else if (host.CurrentSettings.Run.DefaultPreprocessorSymbols.Count > 0)
        {
            host.PreprocessorSymbolsText = string.Join(";", host.CurrentSettings.Run.DefaultPreprocessorSymbols);
        }

        if (!string.IsNullOrWhiteSpace(settingsResult.WarningMessage))
        {
            host.StatusBarMessage = settingsResult.WarningMessage;
        }

        host.RestoreBreakpoints(session.Breakpoints);
        host.RestoreRecentFiles([.. session.RecentFiles.Where(File.Exists).Take(20)]);
        host.RestoreLastScript(session.LastScriptName);

        if (!string.IsNullOrWhiteSpace(session.WorkspaceRoot) && Directory.Exists(session.WorkspaceRoot))
        {
            await host.OpenFolderAsync(session.WorkspaceRoot);
        }

        foreach (var path in session.OpenFiles.Where(File.Exists))
        {
            await host.OpenFileAsync(path);
        }

        if (!string.IsNullOrWhiteSpace(session.ActiveFile) && File.Exists(session.ActiveFile))
        {
            var tab = host.OpenTabs.FirstOrDefault(t =>
                string.Equals(t.FilePath, session.ActiveFile, StringComparison.OrdinalIgnoreCase));
            if (tab is not null) host.ActiveTab = tab;
        }

        host.LspStatusText = lspClient.IsRunning ? "LSP: 已连接" : "LSP: 未启动（首次打开 .old8 时启动）";
    }
}
