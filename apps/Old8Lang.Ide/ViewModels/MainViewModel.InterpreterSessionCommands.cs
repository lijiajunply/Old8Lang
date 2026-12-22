using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Services;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    [RelayCommand]
    public void RunSelectionInSession()
    {
        if (ActiveTab is not { IsOld8File: true } || ActiveTab.IsFormMode)
        {
            StatusBarMessage = "请先打开一个 .old8 源码文档，再把选区或当前语句发送到解释会话。";
            return;
        }

        RunSelectionInSessionRequested?.Invoke();
    }

    public Task RunSnippetInSessionAsync(string code, int startLine) =>
        _interpreterSessionService.RunSnippetInSessionAsync(code, startLine);

    private void AppendSessionOutput(string text)
    {
        Dispatcher.UIThread.Post(() => ExecutionOutput.AppendSessionOutput(text));
    }

    [RelayCommand]
    public Task ResetInterpreterSessionAsync() => _interpreterSessionService.ResetInterpreterSessionAsync();

    [RelayCommand]
    public Task CancelSessionExecutionAsync() => _interpreterSessionService.CancelSessionExecutionAsync();

    [RelayCommand]
    public void StopInterpreterSession() => _interpreterSessionService.StopInterpreterSession();

    private void CloseInterpreterSession(string reason) => _interpreterSessionService.Close(reason);

    public async Task RunProjectScriptAsync(ProjectScriptEntry entry)
    {
        if (entry.IsEnvironmentScript)
        {
            ProjectScriptStatus = $"{entry.DisplayLabel}：环境内脚本当前 CLI 不合并执行，已禁用运行。";
            StatusBarMessage = ProjectScriptStatus;
            return;
        }

        var workspace = _activeProjectContext;
        if (workspace.Kind != WorkspaceKind.Project || string.IsNullOrWhiteSpace(workspace.RootDirectory) || workspace.ConfigError is not null)
        {
            StatusBarMessage = workspace.ConfigError is not null
                ? $"项目配置错误，已中止脚本：{workspace.ConfigError}"
                : "请先打开包含 o8package.json 的项目目录后再运行脚本。";
            return;
        }

        var sessionId = _runSession.TryBeginStart($"脚本 {entry.DisplayLabel}");
        if (sessionId is null)
        {
            // 防重复启动
            return;
        }

        var sid = sessionId.Value;

        try
        {
            var configTab = OpenTabs.FirstOrDefault(t =>
                t.IsProjectConfig &&
                !string.IsNullOrWhiteSpace(workspace.ConfigFilePath) &&
                string.Equals(t.FilePath, workspace.ConfigFilePath, StringComparison.OrdinalIgnoreCase));
            if (configTab is not null)
            {
                var index = JsonSourceIndex.Parse(configTab.Document.Text);
                if (!index.IsValid)
                {
                    var line = index.ErrorOffset >= 0
                        ? JsonSourceIndex.LineFromOffset(configTab.Document.Text, index.ErrorOffset) + 1
                        : 1;
                    ActiveTab = configTab;
                    NavigateToLocationRequested?.Invoke(configTab.FilePath, line, 1);
                    ProjectScriptStatus = $"o8package.json 存在语法错误（第 {line} 行），已中止运行。";
                    StatusBarMessage = ProjectScriptStatus;
                    _runSession.CompleteFailed(sid, ProjectScriptStatus);
                    return;
                }

                if (configTab.IsDirty)
                {
                    if (configTab.CheckExternalModification())
                    {
                        ProjectScriptStatus = "项目配置已被外部修改，已中止运行；请先重载或覆盖保存。";
                        StatusBarMessage = ProjectScriptStatus;
                        _runSession.CompleteFailed(sid, ProjectScriptStatus);
                        return;
                    }

                    if (ConfirmSaveAndRunAsync is not null)
                    {
                        var confirmed = await ConfirmSaveAndRunAsync(entry.DisplayLabel);
                        if (!confirmed)
                        {
                            _runSession.CompleteExited(sid, null);
                            return;
                        }
                    }

                    try
                    {
                        await _documentSaveService.SaveTabAsync(configTab);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
                    {
                        ProjectScriptStatus = $"保存配置失败：{ex.Message}（已中止运行，草稿保留）";
                        StatusBarMessage = ProjectScriptStatus;
                        _runSession.CompleteFailed(sid, ProjectScriptStatus);
                        return;
                    }
                }

                var latest = ProjectScriptIndex.Parse(configTab.Document.Text)
                    .FirstOrDefault(e => !e.IsEnvironmentScript && string.Equals(e.Name, entry.Name, StringComparison.Ordinal));
                if (latest is null)
                {
                    ProjectScriptStatus = $"脚本 “{entry.Name}” 已失效，请在配置中重新确认后运行。";
                    StatusBarMessage = ProjectScriptStatus;
                    _runSession.CompleteFailed(sid, ProjectScriptStatus);
                    return;
                }

                entry = latest;
            }

            _runCts?.Cancel();
            _runCts = new CancellationTokenSource();
            var ct = _runCts.Token;

            ClearOutput();
            IsBottomDebugAreaVisible = true;
            BottomTabIndex = 1;
            IsProjectScriptRunning = true;
            ActiveProjectScript = entry;
            HasLastScript = true;
            ProjectScriptStatus = $"运行中：{entry.DisplayLabel}（由脚本决定执行模式）";
            StatusBarMessage = ProjectScriptStatus;

            if (!_runSession.TryMarkRunning(sid))
            {
                _runSession.CompleteExited(sid, null);
                ProjectScriptStatus = $"{entry.DisplayLabel}：已停止";
                StatusBarMessage = ProjectScriptStatus;
                return;
            }

            // 脚本命令自带 --env 时由 CLI 决定环境文件优先级，IDE 不再注入进程环境覆盖它。
            var commandUsesEnvFile = ProjectScriptIndex.CommandDeclaresEnvFile(entry.Command);
            var envVars = commandUsesEnvFile
                ? null
                : _workspaceService.ResolveEnvironmentVariables(_runConfigurationService.BuildCurrentRunConfig(null), _activeProjectContext);
            if (commandUsesEnvFile)
            {
                AppendSessionOutput(sid, ">>> 脚本命令显式使用 --env，已跳过 IDE 环境变量注入。\n");
            }

            AppendSessionOutput(sid, $">>> run {entry.Name}  (cwd={workspace.RootDirectory} · 由脚本决定执行模式)\n");

            var exitCode = await _runnerService.RunScriptAsync(
                entry.Name,
                workspace.RootDirectory,
                environmentVariables: envVars,
                onOutput: line => AppendSessionOutput(sid, line + "\n"),
                onError: line => AppendSessionOutput(sid, "[stderr] " + line + "\n"),
                cancellationToken: ct);

            if (_runSession.CompleteExited(sid, exitCode))
            {
                AppendSessionOutput(sid, $"\n>>> 进程退出，退出码：{exitCode}\n", allowAfterStop: true);
                ProjectScriptStatus = $"{entry.DisplayLabel}：退出码 {exitCode}";
                StatusBarMessage = ProjectScriptStatus;
            }
        }
        catch (OperationCanceledException)
        {
            if (_runSession.CompleteExited(sid, null))
            {
                AppendSessionOutput(sid, "\n>>> 已停止脚本。\n", allowAfterStop: true);
                ProjectScriptStatus = $"{entry.DisplayLabel}：已停止";
                StatusBarMessage = ProjectScriptStatus;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
        {
            if (_runSession.CompleteFailed(sid, ex.Message))
            {
                AppendSessionOutput(sid, $"\n>>> 脚本执行失败：{ex.Message}\n", allowAfterStop: true);
                ProjectScriptStatus = $"脚本执行失败：{ex.Message}";
                StatusBarMessage = ProjectScriptStatus;
            }
        }
        finally
        {
            if (_runSession.IsCurrentSession(sid) && _runSession.Snapshot.IsActive)
            {
                _runSession.CompleteFailed(sid, "脚本会话异常终止");
            }

            IsProjectScriptRunning = false;
        }
    }

    [RelayCommand]
    public async Task RunLastScriptAsync()
    {
        if (string.IsNullOrWhiteSpace(_lastScriptName))
        {
            StatusBarMessage = "没有可重跑的上次脚本。";
            return;
        }

        var entry = ProjectScripts.FirstOrDefault(e =>
            !e.IsEnvironmentScript && string.Equals(e.Name, _lastScriptName, StringComparison.Ordinal));
        if (entry is null)
        {
            _lastScriptName = null;
            HasLastScript = false;
            StatusBarMessage = "上次脚本已失效，请在项目树中重新选择。";
            return;
        }

        await RunProjectScriptAsync(entry);
    }

    DocumentTabViewModel? IInterpreterSessionHost.ActiveTab => ActiveTab;

    WorkspaceState IInterpreterSessionHost.ActiveProjectContext => _activeProjectContext;

    string IInterpreterSessionHost.SelectedEnvironment => SelectedEnvironment;

    ExecutionMode IInterpreterSessionHost.SelectedMode => SelectedMode;

    string IInterpreterSessionHost.StdinText
    {
        get => StdinText;
        set => StdinText = value;
    }

    string IInterpreterSessionHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    string IInterpreterSessionHost.SessionStatusText
    {
        get => SessionStatusText;
        set => SessionStatusText = value;
    }

    void IInterpreterSessionHost.AppendSessionOutput(string text) => AppendSessionOutput(text);

    void IInterpreterSessionHost.NavigateToLocation(string filePath, int line, int column) =>
        NavigateToLocationRequested?.Invoke(filePath, line, column);

    void IInterpreterSessionHost.ActivateInterpreterPanel()
    {
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 5;
    }
}
