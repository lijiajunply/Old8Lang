using System.Collections.ObjectModel;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Services;

/// <summary>命令上下文构建与执行所需的宿主状态和回调。</summary>
public interface ICommandExecutionHost
{
    DocumentTabViewModel? ActiveTab { get; }
    ObservableCollection<DocumentTabViewModel> OpenTabs { get; }
    ObservableCollection<ProblemItemViewModel> Problems { get; }
    DebugViewModel Debug { get; }
    bool IsRunning { get; }
    bool IsBuilding { get; }
    ExecutionMode SelectedMode { get; }
    bool HasLastScript { get; }
    ShortcutPreset ShortcutPreset { get; }
    bool IsLspRequestAvailable { get; }
    string StatusBarMessage { get; set; }
}

/// <summary>
/// 命令上下文与快捷键执行编排：构建当前命令可用性上下文、解析合成快捷键命令并经统一注册表执行、
/// 维护状态栏连续按键提示。
/// </summary>
public sealed class CommandExecutionService(
    WorkspaceService workspaceService,
    IdeCommandRegistry commandRegistry,
    RecentHistoryService recentHistoryService,
    ICommandExecutionHost host)
{
    private string? _activeShortcutHint;

    public IdeCommandContext BuildCommandContext() => new()
    {
        HasActiveDocument = host.ActiveTab is not null,
        ActiveDocumentIsOld8 = host.ActiveTab is { IsOld8File: true },
        ActiveDocumentIsReadOnly = host.ActiveTab is { IsReadOnly: true },
        ActiveDocumentIsFormAvailable = host.ActiveTab is { IsFormAvailable: true },
        ActiveDocumentIsProjectConfig = host.ActiveTab is { IsProjectConfig: true },
        ActiveDocumentIsFormMode = host.ActiveTab is { IsFormMode: true },
        HasWorkspace = workspaceService.Current.Kind != WorkspaceKind.None,
        IsProjectWorkspace = workspaceService.Current.Kind == WorkspaceKind.Project,
        IsLspRunning = host.IsLspRequestAvailable,
        IsRunning = host.IsRunning,
        IsBuilding = host.IsBuilding,
        IsDebugging = host.Debug.IsDebugging,
        IsDebugPaused = host.Debug.IsPaused,
        CanDebugContinue = host.Debug.IsDebugging && host.Debug.IsPaused,
        IsIlMode = host.SelectedMode == ExecutionMode.Il,
        HasLastScript = host.HasLastScript,
        HasUnsavedDocuments = host.OpenTabs.Any(t => t.IsDirty && !t.IsReadOnly),
        HasLocatableProblems = host.Problems.Any(p => !string.IsNullOrWhiteSpace(p.FilePath) && p.Line > 0),
        ShortcutPreset = host.ShortcutPreset,
        Platform = ShortcutFormatting.DetectCurrentPlatform(),
        IsMacOs = OperatingSystem.IsMacOS()
    };

    public Task<bool> ExecuteShortcutCommandAsync(string commandId)
    {
        var resolved = ShortcutBindingTable.ResolveCommandId(commandId, BuildCommandContext());
        return ExecuteCommandAsync(resolved);
    }

    public async Task<bool> ExecuteCommandAsync(string commandId)
    {
        var context = BuildCommandContext();
        var (executed, reason) = await commandRegistry.ExecuteAsync(commandId, context);
        if (executed)
        {
            recentHistoryService.RecordRecentCommand(commandId);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(reason))
        {
            host.StatusBarMessage = reason;
        }

        return false;
    }

    public void SetShortcutHint(string? hint)
    {
        if (hint is null)
        {
            if (_activeShortcutHint is not null &&
                string.Equals(host.StatusBarMessage, _activeShortcutHint, StringComparison.Ordinal))
            {
                host.StatusBarMessage = "就绪";
            }

            _activeShortcutHint = null;
            return;
        }

        _activeShortcutHint = hint;
        host.StatusBarMessage = hint;
    }
}
