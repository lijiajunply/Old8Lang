using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Ide.Core.Runner;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Worker;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Services;
using Old8Lang.Ide.Core.Sessions;
using Old8Lang.Ide.Core.Testing;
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

    public async Task RunSnippetInSessionAsync(string code, int startLine)
    {
        if (ActiveTab is not { IsOld8File: true } tab)
        {
            StatusBarMessage = "请先打开一个 .old8 源码文档。";
            return;
        }

        var sourcePath = tab.FilePath;
        var root = _activeProjectContext.RootDirectory;
        if (string.IsNullOrWhiteSpace(root))
        {
            root = Path.GetDirectoryName(sourcePath) ?? Directory.GetCurrentDirectory();
        }

        var tool = _pathsResolver.ResolveCli(root);
        if (!tool.IsAvailable || string.IsNullOrWhiteSpace(tool.Command))
        {
            StatusBarMessage = tool.Error ?? "Old8Lang CLI 不可用，无法启动解释会话。";
            return;
        }

        var envVars = _activeProjectContext.Kind == WorkspaceKind.Project
            ? _workspaceService.ResolveEnvironmentVariables(BuildCurrentRunConfig(null), _activeProjectContext)
            : null;
        var envSignature = envVars is null
            ? ""
            : string.Join(";", envVars.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}={pair.Value}"));
        var sessionKey = $"{root}|{tool.Command}|{SelectedEnvironment}|{SelectedMode}|{envSignature}";
        if (_interpreterSession is not null &&
            !string.Equals(_sessionKey, sessionKey, StringComparison.Ordinal))
        {
            CloseInterpreterSession("项目环境或工具已变更，旧解释会话已关闭；本次发送将重新打开。");
        }

        if (_interpreterSession is null)
        {
            _sessionRoot = root;
            _sessionKey = sessionKey;
            InterpreterSessionClient? client = null;
            client = new InterpreterSessionClient(
                _pathsResolver,
                root,
                envVars,
                eventData =>
                {
                    if (string.Equals(eventData.Kind, "output", StringComparison.Ordinal) && eventData.Text is { Length: > 0 } text)
                    {
                        AppendSessionOutput(text);
                    }
                },
                stderr => AppendSessionOutput($"[stderr] {stderr}\n"),
                prompt => Dispatcher.UIThread.Invoke(() =>
                {
                    var value = StdinText;
                    StdinText = string.Empty;
                    if (string.IsNullOrEmpty(value) && prompt is { Length: > 0 })
                    {
                        StatusBarMessage = prompt;
                    }

                    return value;
                }),
                (reason, expected) => Dispatcher.UIThread.Post(() =>
                {
                    AppendSessionOutput($"[解释会话已退出] {reason}\n");
                    if (ReferenceEquals(_interpreterSession, client))
                    {
                        _interpreterSession = null;
                        _sessionKey = null;
                        _sessionRoot = null;
                        SessionStatusText = expected ? "解释会话: 已停止" : "解释会话: 已退出";
                    }

                    if (!expected)
                    {
                        StatusBarMessage = $"解释会话意外退出：{reason}";
                    }
                }));
            _interpreterSession = client;
        }

        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 5;
        var relative = path_relative(sourcePath, root);
        AppendSessionOutput($"\n>>> 解释会话 · {relative}:{startLine + 1}\n--- 发送的语句 ---\n{code}\n--- 执行结果 ---\n");
        SessionStatusText = "解释会话: 运行中...";
        StatusBarMessage = "解释会话运行中...";
        _sessionExecuting = true;
        try
        {
            var result = await _interpreterSession.ExecuteAsync(code, sourcePath, startLine);
            if (string.Equals(result.Status, "ok", StringComparison.Ordinal))
            {
                AppendSessionOutput(">>> 执行完成\n");
                SessionStatusText = "解释会话: 就绪";
                StatusBarMessage = "解释会话执行完成";
            }
            else if (string.Equals(result.Status, "cancelled", StringComparison.Ordinal))
            {
                AppendSessionOutput(">>> 当前片段已取消，解释会话与已有绑定保留\n");
                SessionStatusText = "解释会话: 就绪";
                StatusBarMessage = "解释会话当前执行已取消";
            }
            else
            {
                var error = result.Error ?? "执行失败";
                AppendSessionOutput($">>> 执行失败：{error}\n");
                SessionStatusText = "解释会话: 执行失败";
                StatusBarMessage = $"解释会话执行失败：{error.Split('\n')[0]}";
                if (!string.IsNullOrWhiteSpace(result.Source) && result.Line is { } line && line > 0)
                {
                    NavigateToLocationRequested?.Invoke(
                        result.Source,
                        line,
                        Math.Max(1, (result.Column ?? 0) + 1));
                }
            }
        }
        catch (Exception ex)
        {
            AppendSessionOutput($">>> 会话请求失败：{ex.Message}\n");
            SessionStatusText = "解释会话: 请求失败";
            StatusBarMessage = $"解释会话请求失败：{ex.Message}";
        }
        finally
        {
            _sessionExecuting = false;
        }
    }

    private static string path_relative(string filePath, string root)
    {
        try
        {
            return Path.GetRelativePath(root, filePath).Replace('\\', '/');
        }
        catch
        {
            return Path.GetFileName(filePath);
        }
    }

    private void AppendSessionOutput(string text)
    {
        Dispatcher.UIThread.Post(() =>
        {
            ExecutionOutput.SessionBuffer.Append(text);
            if (ExecutionOutput.SessionBuffer.Length > 120_000)
            {
                ExecutionOutput.SessionBuffer.Remove(0, ExecutionOutput.SessionBuffer.Length - 90_000);
            }

            SessionOutputText = ExecutionOutput.SessionBuffer.ToString();
        });
    }

    [RelayCommand]
    public async Task ResetInterpreterSessionAsync()
    {
        if (_interpreterSession is null)
        {
            StatusBarMessage = "当前没有正在运行的 Old8Lang 解释会话。";
            return;
        }

        try
        {
            var result = await _interpreterSession.ResetAsync();
            AppendSessionOutput(string.Equals(result.Status, "ok", StringComparison.Ordinal)
                ? $">>> 解释会话已重置（resetCount={result.ResetCount ?? 0}）\n"
                : $">>> 解释会话重置失败：{result.Error ?? "未知错误"}\n");
            SessionStatusText = "解释会话: 已重置";
        }
        catch (Exception ex)
        {
            AppendSessionOutput($">>> 解释会话重置失败：{ex.Message}\n");
            StatusBarMessage = $"解释会话重置失败：{ex.Message}";
        }
    }

    [RelayCommand]
    public async Task CancelSessionExecutionAsync()
    {
        if (_interpreterSession is null || !_sessionExecuting)
        {
            StatusBarMessage = "当前没有正在执行的解释会话片段。";
            return;
        }

        try
        {
            var result = await _interpreterSession.CancelAsync();
            AppendSessionOutput(string.Equals(result.Status, "ok", StringComparison.Ordinal)
                ? ">>> 已请求取消当前片段（保留解释会话）\n"
                : $">>> 取消请求失败：{result.Error ?? "未知错误"}\n");
            StatusBarMessage = "已请求取消当前解释会话片段";
        }
        catch (Exception ex)
        {
            StatusBarMessage = $"取消解释会话片段失败：{ex.Message}";
        }
    }

    [RelayCommand]
    public void StopInterpreterSession()
    {
        if (_interpreterSession is null)
        {
            StatusBarMessage = "当前没有正在运行的 Old8Lang 解释会话。";
            return;
        }

        CloseInterpreterSession("用户停止了 Old8Lang 解释会话。");
    }

    private void CloseInterpreterSession(string reason)
    {
        if (_interpreterSession is null)
        {
            return;
        }

        var session = _interpreterSession;
        _interpreterSession = null;
        _sessionExecuting = false;
        _sessionKey = null;
        _sessionRoot = null;
        session.Dispose();
        AppendSessionOutput($">>> {reason}\n");
        SessionStatusText = "解释会话: 已停止";
    }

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
                        await SaveTabAsync(configTab);
                    }
                    catch (Exception ex)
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
                : _workspaceService.ResolveEnvironmentVariables(BuildCurrentRunConfig(null), _activeProjectContext);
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
        catch (Exception ex)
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

} 
