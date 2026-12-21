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
    public async Task NavigateToProjectScriptAsync(ProjectScriptEntry entry)
    {
        var configPath = _activeProjectContext.ConfigFilePath;
        if (configPath is null || !File.Exists(configPath)) return;

        await OpenFileAsync(configPath);
        ActiveProjectScript = ProjectScripts.FirstOrDefault(e =>
            e.IsEnvironmentScript == entry.IsEnvironmentScript &&
            string.Equals(e.Name, entry.Name, StringComparison.Ordinal) &&
            string.Equals(e.EnvironmentName, entry.EnvironmentName, StringComparison.Ordinal)) ?? entry;
        NavigateToLocationRequested?.Invoke(configPath, entry.KeyLine, entry.KeyColumn);
    }

    private (string? EntryPath, string? Error) ResolveProjectEntry()
    {
        if (_activeProjectContext.Kind != WorkspaceKind.Project)
        {
            return (null, "当前文档不属于项目，无法运行项目入口。");
        }

        if (_activeProjectContext.ConfigError is not null)
        {
            return (null, $"项目配置错误：{_activeProjectContext.ConfigError}");
        }

        return _workspaceService.ResolveEntryFile(BuildCurrentRunConfig(null), activeDocumentPath: null, _activeProjectContext);
    }

    private void ResetBreakpointVerification()
    {
        foreach (var breakpoint in Debug.Breakpoints)
        {
            breakpoint.State = BreakpointState.Pending;
            breakpoint.ActualLine = null;
            breakpoint.StatusMessage = null;
        }
    }

    // ==================== 内部辅助 ====================

    private void WireEvents()
    {
        _lspClient.DiagnosticsReceived += diagParams =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                var path = LspClient.FromDocumentUri(diagParams.Uri);
                var tab = OpenTabs.FirstOrDefault(t => string.Equals(t.FilePath, path, StringComparison.OrdinalIgnoreCase));
                if (tab is not null)
                {
                    if (!tab.IsOld8File)
                    {
                        return; // 非 Old8 文件不接收 LSP 语法诊断
                    }

                    if (diagParams.Version.HasValue && diagParams.Version.Value < tab.DocumentVersion)
                    {
                        return; // 丢弃过期版本的诊断
                    }

                    tab.ApplyLspDiagnostics(diagParams.Diagnostics);
                }

                RebuildProblemsList();
                EditorDecorationsChanged?.Invoke();
            });
        };

        _lspClient.TraceMessage += msg => AppendBuildLog(msg);
        _lspClient.ServerErrorReceived += err => AppendBuildLog($"[LSP stderr] {err}");
        _lspClient.ServerExited += () => Dispatcher.UIThread.Post(() => LspStatusText = "LSP: 已退出（可点击重启）");

        _runSession.StateChanged += snapshot =>
        {
            void Apply()
            {
                RunSessionState = snapshot.State;
                RunSessionStatusText = snapshot.StatusSummary;
            }

            if (Application.Current is null || Dispatcher.UIThread.CheckAccess()) Apply();
            else Dispatcher.UIThread.Post(Apply);
        };

        _debugSession.StateChanged += snapshot =>
        {
            void Apply()
            {
                Debug.ApplySessionSnapshot(snapshot);
                OnPropertyChanged(nameof(CanStartDebug));
                OnPropertyChanged(nameof(DebugStartTooltip));
            }

            if (Application.Current is null || Dispatcher.UIThread.CheckAccess()) Apply();
            else Dispatcher.UIThread.Post(Apply);
        };

        _workerClient.WorkerStderrReceived += line => AppendBuildLog("[Worker] " + line);

        _dapClient.OutputReceived += ev =>
        {
            var sid = DebugSession.ActiveSessionId;
            if (sid > 0 && _debugSession.IsCurrentSession(sid))
            {
                AppendOutput($"[{ev.Category}] {ev.Output}");
            }
        };
        _dapClient.ProtocolLog += log => AppendBuildLog(log);
        _dapClient.Terminated += () =>
        {
            var sid = DebugSession.ActiveSessionId;
            var generation = _dapClient.ConnectionGeneration;
            Dispatcher.UIThread.Post(() =>
            {
                if (sid != DebugSession.ActiveSessionId || generation != _dapClient.ConnectionGeneration) return;
                _breakpointSync.ResetSession();
                if (sid > 0)
                {
                    _debugSession.CompleteExited(sid);
                }

                ProcessPendingTestDebug();
                Debug.ClearRuntimeState();
                ResetBreakpointVerification();
                _ = ClearDebugInlineSnapshotAsync();
                EditorDecorationsChanged?.Invoke();
            });
        };
        _dapClient.Stopped += ev => Dispatcher.UIThread.Post(() => _ = HandleDapStoppedAsync(ev));
        _dapClient.Continued += _ev => Dispatcher.UIThread.Post(() =>
        {
            var sid = DebugSession.ActiveSessionId;
            if (sid > 0 && _debugSession.TryMarkRunning(sid))
            {
                Debug.ClearRuntimeState();
                _ = ClearDebugInlineSnapshotAsync();
                EditorDecorationsChanged?.Invoke();
            }
        });

        _workspaceService.ExternalFileChanged += changedPath =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                var tab = OpenTabs.FirstOrDefault(t => string.Equals(t.FilePath, changedPath, StringComparison.OrdinalIgnoreCase));
                tab?.CheckExternalModification();
                UpdateStaleState();
            });
        };
    }

}
