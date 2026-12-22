using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Services;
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
        await _debugSessionSync.ResetSessionAsync($"dap-{sid}");
        DebugSession.ActiveSessionId = sid;

        try
        {
            var (entryPath, error) = _runConfigurationService.ResolveEntryForAction(entryOverride, projectEntryOnly: false);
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

            if (!await _documentSaveService.SaveDirtyDocumentsBeforeActionAsync(entryPath))
            {
                _debugSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            (entryPath, error) = _runConfigurationService.ResolveEntryForAction(entryOverride, projectEntryOnly: false);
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

            var debugEnv = _workspaceService.ResolveEnvironmentVariables(_runConfigurationService.BuildCurrentRunConfig(entryPath), _activeProjectContext);
            var caps = await _dapClient.ConnectStdioAsync(workingDirectory, debugEnv);
            if (!_debugSession.IsCurrentSession(sid)) return;
            Debug.ApplyCapabilities(caps);

            await _debugSessionSync.SyncAllBreakpointsToDapAsync();
            await _dapClient.LaunchAsync(
                entryPath,
                mode: debugMode,
                stopOnEntry: Debug.StopOnEntry,
                noDebug: Debug.NoDebug,
                cwd: workingDirectory,
                preprocessorSymbols: _runConfigurationService.ParsePreprocessorSymbols());

            if (caps.SupportsConfigurationDoneRequest)
            {
                await _dapClient.ConfigurationDoneAsync();
            }

            _debugSession.TryMarkRunning(sid);
            StatusBarMessage = $"正在调试 ({debugMode})：{Path.GetFileName(entryPath)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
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
        await _debugSessionSync.ResetSessionAsync($"dap-{sid}");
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
            await _debugSessionSync.SyncAllBreakpointsToDapAsync();

            var (entryPath, _) = _runConfigurationService.ResolveCurrentEntry();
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
        {
            _debugSession.CompleteFailed(sid, ex.Message);
        }
    }

    [RelayCommand]
    public async Task DebugContinueAsync()
    {
        if (!_dapClient.IsConnected || !_debugSession.TryBeginContinue(DebugSession.ActiveSessionId)) return;
        await _debugSessionSync.ClearInlineSnapshotAsync();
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
        await _debugSessionSync.ClearInlineSnapshotAsync();
        await _dapClient.StepOverAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task DebugStepInAsync()
    {
        if (!_dapClient.IsConnected || !_debugSession.Snapshot.CanStep) return;
        await _debugSessionSync.ClearInlineSnapshotAsync();
        await _dapClient.StepInAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task DebugStepOutAsync()
    {
        if (!_dapClient.IsConnected || !_debugSession.Snapshot.CanStep) return;
        await _debugSessionSync.ClearInlineSnapshotAsync();
        await _dapClient.StepOutAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task StopDebugAsync()
    {
        var sid = _debugSession.TryRequestStop();
        if (sid is null) return;
        try
        {
            _debugSessionSync.ResetBreakpointSession();
            await _debugSessionSync.ClearInlineSnapshotAsync();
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
            var res = await _dapClient.EvaluateAsync(Debug.WatchExpression, Debug.SelectedFrame?.Id);
            Debug.WatchResult = string.IsNullOrEmpty(res.Type) ? res.Result : $"{res.Result} ({res.Type})";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
        {
            Debug.WatchResult = $"求值失败：{ex.Message}";
        }
    }

    public Task ToggleBreakpointAsync(string filePath, int line) =>
        _breakpointEditService.ToggleBreakpointAsync(filePath, line);

    public Task SetBreakpointEnabledAsync(string filePath, int line, bool enabled) =>
        _breakpointEditService.SetBreakpointEnabledAsync(filePath, line, enabled);

    public Task RemoveBreakpointAsync(string filePath, int line) =>
        _breakpointEditService.RemoveBreakpointAsync(filePath, line);

    public Task SetAllBreakpointsEnabledAsync(bool enabled) =>
        _breakpointEditService.SetAllBreakpointsEnabledAsync(enabled);

    public Task RemoveAllBreakpointsAsync() => _breakpointEditService.RemoveAllBreakpointsAsync();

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

    public Task<bool> ApplyBreakpointAdvancedEditAsync(
        BreakpointItemViewModel breakpoint,
        BreakpointAdvancedEdit edit) =>
        _breakpointEditService.ApplyBreakpointAdvancedEditAsync(breakpoint, edit);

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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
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
                await _debugSessionSync.UpdateInlineSnapshotForFrameAsync(frame, inlineSnapshot);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            AppendBuildLog($"[DAP] 更新调试内联快照失败：{ex.Message}");
        }

        EditorDecorationsChanged?.Invoke();
    }


    string IBreakpointEditHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    void IBreakpointEditHost.NotifyEditorDecorationsChanged() => EditorDecorationsChanged?.Invoke();

    internal static (List<BreakpointItemViewModel> Supported, List<DapSourceBreakpoint> Requested) PlanBreakpointSync(
        IEnumerable<BreakpointItemViewModel> all,
        DapCapabilities? capabilities,
        IReadOnlySet<int> conflictingLines) =>
        BreakpointSyncPlanner.Plan(all, capabilities, conflictingLines);

    internal static void ApplyBreakpointSyncResults(
        IReadOnlyList<BreakpointItemViewModel> supported,
        IReadOnlyList<DapBreakpointResult> results,
        IReadOnlySet<int> conflictingLines) =>
        BreakpointSyncPlanner.ApplyResults(supported, results, conflictingLines);

    /// <summary>
    /// 窗口失焦或应用退到后台时，统一把各处已揭示的敏感值重新遮罩。
    /// </summary>
    public void MaskSensitiveForms() => _documentSaveService.MaskSensitiveForms();

    WorkspaceState IRunConfigurationHost.ActiveProjectContext => _activeProjectContext;

    string? IRunConfigurationHost.ActiveDocumentFilePath => ActiveTab?.FilePath;

    ExecutionMode IRunConfigurationHost.SelectedMode => SelectedMode;

    string IRunConfigurationHost.SelectedEnvironment => SelectedEnvironment;

    string IRunConfigurationHost.DefaultEnvironmentLabel => DefaultEnvironmentLabel;

    string IRunConfigurationHost.PreprocessorSymbolsText => PreprocessorSymbolsText;
} 
