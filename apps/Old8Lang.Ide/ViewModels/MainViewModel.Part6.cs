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
    public void StopRun()
    {
        var stoppedSession = _runSession.TryRequestStop();
        if (stoppedSession is null)
        {
            // 幂等：已在停止或空闲时不重复操作
            return;
        }

        _runCts?.Cancel();
        _runnerService.Stop();
        StatusBarMessage = "正在停止进程...";
    }

    [RelayCommand]
    public async Task SendStdinAsync()
    {
        if (string.IsNullOrEmpty(StdinText)) return;
        var text = StdinText;
        StdinText = "";
        AppendOutput($"> {text}\n");
        await _runnerService.WriteStandardInputAsync(text);
    }

    // ==================== 调试命令 (D01-D08) ====================

    [RelayCommand]
    public Task StartDebugAsync() => StartDebugCoreAsync(entryOverride: null);

    public async Task DebugFileAsync(string filePath)
    {
        await OpenFileAsync(filePath);
        await StartDebugCoreAsync(entryOverride: filePath);
    }

    private async Task StartDebugCoreAsync(string? entryOverride)
    {
        var debugMode = Debug.DebugMode;
        if (SelectedMode == ExecutionMode.Il)
        {
            string? chosen = ChooseDebugBackendForIlAsync is null ? null : await ChooseDebugBackendForIlAsync();
            if (string.IsNullOrWhiteSpace(chosen))
            {
                Debug.StatusText = "已取消从 IL 启动源码调试；IL 仍可用运行、分析与错误定位。";
                StatusBarMessage = Debug.StatusText;
                return;
            }

            debugMode = string.Equals(chosen, "interpreter", StringComparison.OrdinalIgnoreCase)
                ? "interpreter"
                : "vm";
            StatusBarMessage = $"当前运行模式为 IL，本次临时使用 {debugMode} 启动源码调试。";
        }
        else if (string.IsNullOrWhiteSpace(debugMode))
        {
            debugMode = SelectedMode == ExecutionMode.Interpreter ? "interpreter" : "vm";
        }

        var sessionId = _debugSession.TryBeginStart($"DAP ({debugMode})");
        if (sessionId is null) return;
        var sid = sessionId.Value;
        await ResetDebugSessionTokenAsync($"dap-{sid}");
        DebugSession.ActiveSessionId = sid;

        try
        {
            var (entryPath, error) = ResolveEntryForAction(entryOverride, projectEntryOnly: false);
            if (entryPath is null)
            {
                StatusBarMessage = error ?? "无法确定调试入口。";
                _debugSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            if (!DocumentClassifier.IsOld8Source(entryPath))
            {
                StatusBarMessage = "调试入口必须是 .old8 源码文件。";
                _debugSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            if (!await SaveDirtyDocumentsBeforeActionAsync(entryPath))
            {
                _debugSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            (entryPath, error) = ResolveEntryForAction(entryOverride, projectEntryOnly: false);
            if (entryPath is null)
            {
                StatusBarMessage = error ?? "无法确定调试入口。";
                _debugSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            var workingDirectory = _activeProjectContext.RootDirectory
                                   ?? _workspaceService.Current.RootDirectory
                                   ?? Path.GetDirectoryName(entryPath);

            Debug.ClearRuntimeState();
            IsBottomDebugAreaVisible = true;
            BottomTabIndex = 1;

            var debugEnv = _workspaceService.ResolveEnvironmentVariables(BuildCurrentRunConfig(entryPath), _activeProjectContext);
            var caps = await _dapClient.ConnectStdioAsync(workingDirectory, debugEnv);
            if (!_debugSession.IsCurrentSession(sid)) return;
            Debug.ApplyCapabilities(caps);

            await SyncAllBreakpointsToDapAsync();
            await _dapClient.LaunchAsync(
                entryPath,
                mode: debugMode,
                stopOnEntry: Debug.StopOnEntry,
                noDebug: Debug.NoDebug,
                cwd: workingDirectory,
                preprocessorSymbols: ParsePreprocessorSymbols());

            if (caps.SupportsConfigurationDoneRequest)
            {
                await _dapClient.ConfigurationDoneAsync();
            }

            _debugSession.TryMarkRunning(sid);
            StatusBarMessage = $"正在调试 ({debugMode})：{Path.GetFileName(entryPath)}";
        }
        catch (Exception ex)
        {
            _debugSession.CompleteFailed(sid, ex.Message);
            AppendOutput($"[DAP] {ex.Message}\n");
        }
    }

    [RelayCommand]
    public async Task AttachRemoteDebugAsync()
    {
        var sessionId = _debugSession.TryBeginStart($"远程 {Debug.RemoteHost}:{Debug.RemotePort}");
        if (sessionId is null) return;
        var sid = sessionId.Value;
        await ResetDebugSessionTokenAsync($"dap-{sid}");
        DebugSession.ActiveSessionId = sid;

        try
        {
            Debug.ClearRuntimeState();

            var mappings = new List<DapPathMapping>();
            if (!string.IsNullOrWhiteSpace(_workspaceService.Current.RootDirectory) &&
                !string.IsNullOrWhiteSpace(Debug.RemoteRootPath))
            {
                mappings.Add(new DapPathMapping(_workspaceService.Current.RootDirectory, Debug.RemoteRootPath));
            }

            var caps = await _dapClient.ConnectTcpAsync(Debug.RemoteHost, Debug.RemotePort, mappings);
            if (!_debugSession.IsCurrentSession(sid)) return;
            Debug.ApplyCapabilities(caps);
            await SyncAllBreakpointsToDapAsync();

            var (entryPath, _) = ResolveCurrentEntry();
            await _dapClient.AttachAsync(
                entryPath is not null ? _dapClient.MapLocalToRemote(entryPath) : null,
                string.IsNullOrWhiteSpace(Debug.RemoteAuthToken) ? null : Debug.RemoteAuthToken,
                Debug.StopOnEntry);

            if (caps.SupportsConfigurationDoneRequest)
            {
                await _dapClient.ConfigurationDoneAsync();
            }

            _debugSession.TryMarkRunning(sid);
            StatusBarMessage = $"已附加到远程 {Debug.RemoteHost}:{Debug.RemotePort}";
        }
        catch (Exception ex)
        {
            _debugSession.CompleteFailed(sid, ex.Message);
        }
    }

    [RelayCommand]
    public async Task DebugContinueAsync()
    {
        if (!_dapClient.IsConnected || !_debugSession.TryBeginContinue(DebugSession.ActiveSessionId)) return;
        await ClearDebugInlineSnapshotAsync();
        Debug.ClearRuntimeState();
        await _dapClient.ContinueAsync(Debug.ActiveThreadId);
        EditorDecorationsChanged?.Invoke();
    }

    [RelayCommand]
    public async Task DebugPauseAsync()
    {
        if (!_dapClient.IsConnected || !_debugSession.Snapshot.CanPause) return;
        await _dapClient.PauseAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task DebugStepOverAsync()
    {
        if (!_dapClient.IsConnected || !_debugSession.Snapshot.CanStep) return;
        await ClearDebugInlineSnapshotAsync();
        await _dapClient.StepOverAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task DebugStepInAsync()
    {
        if (!_dapClient.IsConnected || !_debugSession.Snapshot.CanStep) return;
        await ClearDebugInlineSnapshotAsync();
        await _dapClient.StepInAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task DebugStepOutAsync()
    {
        if (!_dapClient.IsConnected || !_debugSession.Snapshot.CanStep) return;
        await ClearDebugInlineSnapshotAsync();
        await _dapClient.StepOutAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task StopDebugAsync()
    {
        var sid = _debugSession.TryRequestStop();
        if (sid is null) return;
        try
        {
            _breakpointSync.ResetSession();
            await ClearDebugInlineSnapshotAsync();
            await _dapClient.DisconnectAsync(terminateDebuggee: true);
        }
        finally
        {
            _debugSession.CompleteExited(sid.Value);
            ProcessPendingTestDebug();
            Debug.ClearRuntimeState();
            ResetBreakpointVerification();
            EditorDecorationsChanged?.Invoke();
        }
    }

    [RelayCommand]
    public async Task EvaluateWatchAsync()
    {
        if (!_dapClient.IsConnected || !_debugSession.Snapshot.CanEvaluate || string.IsNullOrWhiteSpace(Debug.WatchExpression)) return;
        try
        {
            var res = await _dapClient.EvaluateAsync(Debug.WatchExpression, Debug.SelectedFrame?.Id, "watch");
            Debug.WatchResult = string.IsNullOrEmpty(res.Type) ? res.Result : $"{res.Result} ({res.Type})";
        }
        catch (Exception ex)
        {
            Debug.WatchResult = $"求值失败：{ex.Message}";
        }
    }

    public async Task ToggleBreakpointAsync(string filePath, int line)
    {
        if (line < 1 || !DocumentClassifier.IsOld8Source(filePath)) return;
        var existing = Debug.Breakpoints.FirstOrDefault(b =>
            string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase) && b.Line == line);
        if (existing is not null)
        {
            await RemoveBreakpointAsync(filePath, line);
            return;
        }

        Debug.Breakpoints.Add(new BreakpointItemViewModel
        {
            FilePath = filePath,
            Line = line,
            State = BreakpointState.Pending
        });

        if (_dapClient.IsConnected)
        {
            await SyncBreakpointsAfterEditAsync(filePath);
        }

        EditorDecorationsChanged?.Invoke();
    }

    public async Task SetBreakpointEnabledAsync(string filePath, int line, bool enabled)
    {
        var breakpoint = Debug.Breakpoints.FirstOrDefault(b =>
            string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase) && b.Line == line);
        if (breakpoint is null || breakpoint.Enabled == enabled) return;

        // Enabled 的属性通知统一负责重置验证状态并排队同步；这里等待同一路径完成，
        // 串行协调器会合并本次变更，不会重复向调试适配器发送。
        breakpoint.Enabled = enabled;
        if (_dapClient.IsConnected) await SyncBreakpointsAfterEditAsync(filePath);
        EditorDecorationsChanged?.Invoke();
    }

    public async Task RemoveBreakpointAsync(string filePath, int line)
    {
        var breakpoint = Debug.Breakpoints.FirstOrDefault(b =>
            string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase) && b.Line == line);
        if (breakpoint is null) return;

        Debug.Breakpoints.Remove(breakpoint);
        if (_dapClient.IsConnected) await SyncBreakpointsAfterEditAsync(filePath);
        EditorDecorationsChanged?.Invoke();
    }

    public async Task SetAllBreakpointsEnabledAsync(bool enabled)
    {
        var affected = Debug.Breakpoints.Where(b => b.Enabled != enabled).ToArray();
        if (affected.Length == 0) return;

        foreach (var breakpoint in affected)
        {
            breakpoint.Enabled = enabled;
        }

        if (_dapClient.IsConnected) await SyncAllBreakpointsToDapAsync();
        EditorDecorationsChanged?.Invoke();
    }

    public async Task RemoveAllBreakpointsAsync()
    {
        if (Debug.Breakpoints.Count == 0) return;
        var affectedFiles = Debug.Breakpoints
            .Select(b => b.FilePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Debug.Breakpoints.Clear();
        if (_dapClient.IsConnected)
        {
            foreach (var filePath in affectedFiles)
            {
                await SyncFileBreakpointsToDapAsync(filePath);
            }
        }

        EditorDecorationsChanged?.Invoke();
    }

    public async Task JumpToBreakpointAsync(BreakpointItemViewModel breakpoint)
    {
        if (!File.Exists(breakpoint.FilePath))
        {
            StatusBarMessage = $"无法定位断点：文件不存在（{Path.GetFileName(breakpoint.FilePath)}）";
            return;
        }

        await JumpToSourceAsync(breakpoint.FilePath, breakpoint.Line);
    }

    public DapCapabilities? DebugCapabilities => _dapClient.Capabilities;

    private bool _applyingBreakpointAdvancedEdit;

    public async Task<bool> ApplyBreakpointAdvancedEditAsync(
        BreakpointItemViewModel breakpoint,
        BreakpointAdvancedEdit edit)
    {
        if (!BreakpointEditRules.TryValidate(edit.Condition, edit.HitCondition, edit.LogMessage, out var error))
        {
            StatusBarMessage = error ?? "断点条件无效。";
            return false;
        }

        var condition = BreakpointEditRules.NormalizeOptional(edit.Condition);
        var hitCondition = BreakpointEditRules.NormalizeOptional(edit.HitCondition);
        var logMessage = BreakpointEditRules.NormalizeOptional(edit.LogMessage);
        var capabilities = _dapClient.Capabilities;
        foreach (var (value, field) in new[]
                 {
                     (condition, BreakpointAdvancedField.Condition),
                     (hitCondition, BreakpointAdvancedField.HitCondition),
                     (logMessage, BreakpointAdvancedField.LogMessage)
                 })
        {
            if (value is not null && !BreakpointEditRules.CanEdit(capabilities, field))
            {
                StatusBarMessage = BreakpointEditRules.DisabledReason(capabilities, field);
                return false;
            }
        }

        if (breakpoint.Condition == condition &&
            breakpoint.HitCondition == hitCondition &&
            breakpoint.LogMessage == logMessage)
        {
            return true;
        }

        _applyingBreakpointAdvancedEdit = true;
        try
        {
            breakpoint.Condition = condition;
            breakpoint.HitCondition = hitCondition;
            breakpoint.LogMessage = logMessage;
        }
        finally
        {
            _applyingBreakpointAdvancedEdit = false;
        }

        breakpoint.State = BreakpointState.Pending;
        breakpoint.ActualLine = null;
        breakpoint.StatusMessage = null;
        EditorDecorationsChanged?.Invoke();
        if (_dapClient.IsConnected)
        {
            await SyncBreakpointsAfterEditAsync(breakpoint.FilePath);
        }

        return true;
    }

    private void OnBreakpointCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (BreakpointItemViewModel breakpoint in e.OldItems)
                breakpoint.PropertyChanged -= OnBreakpointPropertyChanged;
        if (e.NewItems is not null)
            foreach (BreakpointItemViewModel breakpoint in e.NewItems)
                breakpoint.PropertyChanged += OnBreakpointPropertyChanged;
    }

    private void OnBreakpointPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_applyingBreakpointAdvancedEdit)
        {
            return;
        }

        if (sender is not BreakpointItemViewModel breakpoint ||
            e.PropertyName is not (nameof(BreakpointItemViewModel.Enabled) or
                nameof(BreakpointItemViewModel.Condition) or nameof(BreakpointItemViewModel.HitCondition) or
                nameof(BreakpointItemViewModel.LogMessage))) return;

        breakpoint.State = BreakpointState.Pending;
        breakpoint.ActualLine = null;
        breakpoint.StatusMessage = null;
        EditorDecorationsChanged?.Invoke();
        if (_dapClient.IsConnected) _ = SyncBreakpointsAfterEditAsync(breakpoint.FilePath);
    }

    public async Task SelectDebugFrameAsync(DapStackFrame frame)
    {
        Debug.SelectedFrame = frame;
        Debug.ScopesAndVariables.Clear();
        Debug.Disassembly.Clear();

        // 先跳转到帧源码或拉取只读 sourceReference；作用域/反汇编失败不能阻碍暂停位置定位。
        if (!string.IsNullOrWhiteSpace(frame.SourcePath) && File.Exists(frame.SourcePath))
        {
            await OpenFileAsync(frame.SourcePath);
            NavigateToLocationRequested?.Invoke(frame.SourcePath, frame.Line, Math.Max(1, frame.Column));
            EditorDecorationsChanged?.Invoke();
        }
        else if (frame.SourceReference > 0 && _dapClient.IsConnected)
        {
            try
            {
                var remoteSource = await _dapClient.FetchSourceAsync(frame.SourceReference);
                if (remoteSource is not null)
                {
                    var virtualPath = $"[只读源码 #{frame.SourceReference}] {frame.SourceName ?? "remote.old8"}";
                    var tab = OpenTabs.FirstOrDefault(t => t.FilePath == virtualPath);
                    if (tab is null)
                    {
                        tab = new DocumentTabViewModel(virtualPath, remoteSource, isReadOnly: true);
                        OpenTabs.Add(tab);
                    }
                    ActiveTab = tab;
                    NavigateToLocationRequested?.Invoke(virtualPath, frame.Line, Math.Max(1, frame.Column));
                    EditorDecorationsChanged?.Invoke();
                }
            }
            catch (Exception ex)
            {
                AppendBuildLog($"[DAP] 读取远程栈帧源码失败：{ex.Message}");
            }
        }

        if (!_dapClient.IsConnected) return;

        var inlineSnapshot = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            var scopes = await _dapClient.GetScopesAsync(frame.Id);
            foreach (var scope in scopes)
            {
                var scopeNode = new VariableTreeItemViewModel
                {
                    Name = scope.Name,
                    Value = "",
                    VariablesReference = scope.VariablesReference
                };

                var vars = await _dapClient.GetVariablesAsync(scope.VariablesReference);
                foreach (var v in vars)
                {
                    scopeNode.Children.Add(new VariableTreeItemViewModel
                    {
                        Name = v.Name,
                        Value = v.Value,
                        Type = v.Type,
                        VariablesReference = v.VariablesReference
                    });
                    inlineSnapshot.TryAdd(v.Name, v.Value);
                }

                Debug.ScopesAndVariables.Add(scopeNode);
            }
        }
        catch (Exception ex)
        {
            AppendBuildLog($"[DAP] 加载作用域或变量失败：{ex.Message}");
        }

        // D06：如果支持反汇编且存在指令指针，拉取反汇编；解释器等后端未加载字节码时返回错误，不应中断帧加载。
        if (Debug.SupportsDisassemble && !string.IsNullOrWhiteSpace(frame.InstructionPointerReference))
        {
            try
            {
                var insts = await _dapClient.DisassembleAsync(frame.InstructionPointerReference, 40);
                foreach (var i in insts) Debug.Disassembly.Add(i);
            }
            catch (Exception ex)
            {
                AppendBuildLog($"[DAP] 加载反汇编失败：{ex.Message}");
            }
        }

        // D08：帧源码打开并定位后再推送快照与读取行内值，保证文档版本和目标文件一致。
        try
        {
            if (_lspClient.IsRunning && frame.SourcePath is { } inlineSourcePath &&
                DocumentClassifier.IsOld8Source(inlineSourcePath) && File.Exists(inlineSourcePath))
            {
                await UpdateDebugInlineSnapshotForFrameAsync(frame, inlineSnapshot);
            }
        }
        catch (Exception ex)
        {
            AppendBuildLog($"[DAP] 更新调试内联快照失败：{ex.Message}");
        }

        EditorDecorationsChanged?.Invoke();
    }

} 
