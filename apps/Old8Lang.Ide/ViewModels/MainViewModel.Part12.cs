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
    private async Task HandleDapStoppedAsync(DapStoppedEvent ev)
    {
        var sid = DebugSession.ActiveSessionId;
        var detail = string.IsNullOrEmpty(ev.Description) ? ev.Reason : $"{ev.Reason} ({ev.Description})";
        if (sid > 0 && !_debugSession.TryMarkPaused(sid, detail))
        {
            return;
        }

        await ClearDebugInlineSnapshotAsync();
        DebugSession.PauseGeneration++;
        Debug.ActiveThreadId = ev.ThreadId;

        try
        {
            if (ev.Reason.Equals("exception", StringComparison.OrdinalIgnoreCase) && Debug.SupportsExceptionInfo)
            {
                var exInfo = await _dapClient.GetExceptionInfoAsync(ev.ThreadId);
                Debug.ExceptionSummary = exInfo is null ? "" : $"{exInfo.ExceptionId}: {exInfo.Description}";
            }

            var frames = await _dapClient.GetStackTraceAsync(ev.ThreadId);
            Debug.CallStack.Clear();
            foreach (var f in frames) Debug.CallStack.Add(f);

            if (frames.Count > 0)
            {
                await SelectDebugFrameAsync(frames[0]);
            }
        }
        catch (Exception ex)
        {
            AppendBuildLog($"[DAP] 处理暂停事件失败：{ex.Message}");
        }
    }

    private async Task SyncAllBreakpointsToDapAsync()
    {
        foreach (var group in Debug.Breakpoints
                     .Where(b => DocumentClassifier.IsOld8Source(b.FilePath))
                     .GroupBy(b => b.FilePath, StringComparer.OrdinalIgnoreCase))
        {
            await SyncFileBreakpointsToDapAsync(group.Key);
        }

        if (Debug.SupportsFunctionBreakpoints && Debug.FunctionBreakpoints.Count > 0)
        {
            await _dapClient.SetFunctionBreakpointsAsync([.. Debug.FunctionBreakpoints]);
        }
    }

    internal static (List<BreakpointItemViewModel> Supported, List<DapSourceBreakpoint> Requested) PlanBreakpointSync(
        IEnumerable<BreakpointItemViewModel> all,
        DapCapabilities? capabilities,
        IReadOnlySet<int> conflictingLines)
    {
        var supported = new List<BreakpointItemViewModel>();
        var requested = new List<DapSourceBreakpoint>();
        foreach (var breakpoint in all.OrderBy(b => b.Line))
        {
            breakpoint.State = BreakpointState.Pending;
            breakpoint.ActualLine = null;
            breakpoint.StatusMessage = conflictingLines.Contains(breakpoint.Line)
                ? "多个断点已移动到同一行，请检查各自配置" : null;
            if (!breakpoint.Enabled) continue;

            if (capabilities is null ||
                (!string.IsNullOrWhiteSpace(breakpoint.Condition) && !capabilities.SupportsConditionalBreakpoints) ||
                (!string.IsNullOrWhiteSpace(breakpoint.HitCondition) && !capabilities.SupportsHitConditionalBreakpoints) ||
                (!string.IsNullOrWhiteSpace(breakpoint.LogMessage) && !capabilities.SupportsLogPoints))
            {
                breakpoint.StatusMessage = string.Join("；", new[]
                {
                    breakpoint.StatusMessage, "当前调试适配器不支持此断点配置，未提交"
                }.Where(message => !string.IsNullOrWhiteSpace(message)));
                continue;
            }

            supported.Add(breakpoint);
            requested.Add(new DapSourceBreakpoint(
                breakpoint.Line,
                breakpoint.Condition,
                breakpoint.HitCondition,
                breakpoint.LogMessage));
        }

        return (supported, requested);
    }

    private async Task SyncFileBreakpointsToDapAsync(string filePath)
    {
        await _breakpointSync.RunAsync(filePath, async () =>
        {
            var all = Debug.Breakpoints
                .Where(b => string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
                .OrderBy(b => b.Line).ToList();
            var conflictingLines = all.GroupBy(b => b.Line)
                .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
            var capabilities = _dapClient.Capabilities;
            var (supported, requested) = PlanBreakpointSync(all, capabilities, conflictingLines);

            EditorDecorationsChanged?.Invoke();
            var results = await _dapClient.SetBreakpointsAsync(filePath, requested);
            return (supported, results, conflictingLines);
        }, response =>
        {
            ApplyBreakpointSyncResults(response.supported, response.results, response.conflictingLines);
            EditorDecorationsChanged?.Invoke();
        });
    }

    internal static void ApplyBreakpointSyncResults(
        IReadOnlyList<BreakpointItemViewModel> supported,
        IReadOnlyList<DapBreakpointResult> results,
        IReadOnlySet<int> conflictingLines)
    {
        for (var i = 0; i < supported.Count; i++)
        {
            var breakpoint = supported[i];
            if (i < results.Count)
            {
                var result = results[i];
                breakpoint.ActualLine = result.Line;
                breakpoint.StatusMessage = string.Join("；", new[]
                {
                    conflictingLines.Contains(breakpoint.Line) ? "多个断点已移动到同一行，请检查各自配置" : null,
                    result.Message
                }.Where(message => !string.IsNullOrWhiteSpace(message)));
                breakpoint.State = result.Verified ? BreakpointState.Verified : BreakpointState.Rejected;
            }
            else
            {
                breakpoint.State = BreakpointState.Pending;
                breakpoint.ActualLine = null;
                breakpoint.StatusMessage = "适配器未返回该断点的绑定结果";
            }
        }
    }

    private async Task ResetDebugSessionTokenAsync(string token)
    {
        _breakpointSync.ResetSession();
        await ClearDebugInlineSnapshotAsync();
        DebugSession.SessionToken = token;
        DebugSession.PauseGeneration = 0;
        DebugSession.SnapshotFiles.Clear();
    }

    private async Task ClearDebugInlineSnapshotAsync()
    {
        DebugSession.InlineHintsByFile.Clear();
        var files = DebugSession.SnapshotFiles.ToArray();
        DebugSession.SnapshotFiles.Clear();
        var token = string.IsNullOrWhiteSpace(DebugSession.SessionToken) ? null : DebugSession.SessionToken;
        var generation = DebugSession.PauseGeneration;
        if (!_lspClient.IsRunning || files.Length == 0)
        {
            return;
        }

        foreach (var file in files)
        {
            try
            {
                await _lspClient.UpdateDebugSnapshotAsync(
                    file, 0, 0, null, clear: true,
                    sessionId: token, pauseGeneration: generation);
            }
            catch (Exception __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }
        }
    }

    private async Task UpdateDebugInlineSnapshotForFrameAsync(
        DapStackFrame frame,
        IReadOnlyDictionary<string, string> variables)
    {
        if (frame.SourcePath is not { } sourcePath || !DocumentClassifier.IsOld8Source(sourcePath))
        {
            return;
        }

        var tab = FindOpenTabByPath(sourcePath);
        if (tab is null)
        {
            return;
        }

        var token = DebugSession.SessionToken;
        var generation = DebugSession.PauseGeneration;
        var version = tab.DocumentVersion;
        var stoppedLine = Math.Max(0, frame.Line - 1);
        var updated = await _lspClient.UpdateDebugSnapshotAsync(
            sourcePath, frame.Id, stoppedLine, variables, clear: false,
            sessionId: token, pauseGeneration: generation, documentVersion: version);
        if (!updated)
        {
            return;
        }

        DebugSession.SnapshotFiles.Add(sourcePath);
        if (token != DebugSession.SessionToken || generation != DebugSession.PauseGeneration || !_dapClient.IsConnected)
        {
            return;
        }

        var lineNumber = Math.Clamp(stoppedLine + 1, 1, tab.Document.LineCount);
        var line = tab.Document.GetLineByNumber(lineNumber);
        var stoppedRange = new LspRange(
            new LspPosition(stoppedLine, 0),
            new LspPosition(stoppedLine, line.Length));
        IReadOnlyList<LspInlineValue> values;
        try
        {
            values = await _lspClient.RequestInlineValuesAsync(
                sourcePath,
                new LspRange(new LspPosition(0, 0), new LspPosition(stoppedLine, line.Length)),
                stoppedRange,
                frame.Id);
        }
        catch
        {
            return;
        }

        // 迟到响应或期间发生的编辑一律丢弃，避免把旧帧的值画到当前缓冲。
        if (token != DebugSession.SessionToken || generation != DebugSession.PauseGeneration ||
            tab.DocumentVersion != version || !ReferenceEquals(FindOpenTabByPath(sourcePath), tab))
        {
            return;
        }

        var hints = new List<(int Offset, string Label)>();
        foreach (var value in values.Where(v => v.IsRuntimeValue))
        {
            var offset = GetDocumentOffset(tab.Document, value.Range.Start);
            hints.Add((offset, value.Text));
        }

        if (hints.Count == 0)
        {
            DebugSession.InlineHintsByFile.Remove(sourcePath);
        }
        else
        {
            DebugSession.InlineHintsByFile[sourcePath] = hints;
        }
    }

    private static int GetDocumentOffset(TextDocument document, LspPosition position)
    {
        var lineNumber = Math.Clamp(position.Line + 1, 1, document.LineCount);
        var line = document.GetLineByNumber(lineNumber);
        var column = Math.Clamp(position.Character, 0, line.Length);
        return line.Offset + column;
    }

    private async Task EnsureLspStartedAsync(string? rootDir, bool forceRestart = false)
    {
        if (_lspClient.IsRunning && !forceRestart) return;
        try
        {
            LspStatusText = "LSP: 启动中...";
            await _lspClient.StartAsync(rootDir);
            LspStatusText = "LSP: 已连接";
            AppendBuildLog($"[LSP] 已启动语言服务器 (root={rootDir ?? "<single-file>"})");
            OnLspStarted();
            await PushProjectConfigurationAsync();
            await RefreshWorkspaceIndexStatusAsync();
        }
        catch (Exception ex)
        {
            LspStatusText = "LSP: 启动失败";
            AppendBuildLog($"[LSP] 启动失败：{ex.Message}");
        }
    }

    private async Task RefreshActiveDocumentIntelligenceAsync(DocumentTabViewModel tab)
    {
        if (tab.IsReadOnly) return;
        if (!tab.IsOld8File)
        {
            if (ActiveTab == tab)
            {
                Ast.SetUnsupportedFile(tab.Title);
                DocumentOutline.Clear();
                CurrentSymbolName = "";
            }

            return;
        }

        if (!_lspClient.IsRunning)
        {
            if (ActiveTab == tab)
            {
                Ast.ApplySnapshot(null);
            }

            return;
        }

        try
        {
            var ast = await _lspClient.RequestAstAsync(
                tab.FilePath,
                tab.DocumentVersion,
                preprocessorSignature: PreprocessorSymbolsText);
            if (ActiveTab == tab)
            {
                Ast.ApplySnapshot(ast);
            }

            var symbols = await _lspClient.RequestDocumentSymbolsAsync(tab.FilePath);
            if (ActiveTab == tab)
            {
                DocumentOutline.Clear();
                foreach (var s in symbols) DocumentOutline.Add(s);
                UpdateCaretContext(tab.CaretLine, tab.CaretColumn);
            }
        }
        catch (Exception ex)
        {
            AppendBuildLog($"[LSP] 刷新文档智能失败：{ex.Message}");
        }
    }

    private async Task<bool> SaveDirtyDocumentsBeforeActionAsync(string? targetPath = null)
    {
        var dirtyTabs = OpenTabs.Where(t => t.IsDirty && !t.IsReadOnly).ToList();
        if (dirtyTabs.Count == 0) return true;

        // 先整体校验项目配置，避免前几个文件已保存、最后卡在无效 JSON 上。
        foreach (var configTab in dirtyTabs.Where(t => t.IsProjectConfig))
        {
            if (!ProjectConfigValidator.TryValidate(configTab.Document.Text, out var configError))
            {
                configTab.LocalStatusMessage = $"项目配置无法保存：{configError}";
                StatusBarMessage = $"{configTab.Title} 配置无效，已中止当前操作。";
                return false;
            }
        }

        // 未命名脏标签无法直接保存到磁盘：先友好中止，避免后续路径规范化抛异常。
        var untitledTab = dirtyTabs.FirstOrDefault(t => string.IsNullOrWhiteSpace(t.FilePath));
        if (untitledTab is not null)
        {
            untitledTab.LocalStatusMessage = "未命名文档需先另存为磁盘文件后再运行。";
            StatusBarMessage = $"{untitledTab.Title} 尚未保存到磁盘，已中止当前操作。";
            return false;
        }

        var targetFullPath = string.IsNullOrWhiteSpace(targetPath) ? null : Path.GetFullPath(targetPath);
        var relatedTabs = new HashSet<DocumentTabViewModel>();
        if (targetFullPath is not null)
        {
            foreach (var tab in dirtyTabs)
            {
                if (string.Equals(Path.GetFullPath(tab.FilePath), targetFullPath, StringComparison.OrdinalIgnoreCase) ||
                    (tab.IsProjectConfig && !string.IsNullOrWhiteSpace(_activeProjectContext.ConfigFilePath) &&
                     string.Equals(Path.GetFullPath(tab.FilePath), Path.GetFullPath(_activeProjectContext.ConfigFilePath), StringComparison.OrdinalIgnoreCase)))
                {
                    relatedTabs.Add(tab);
                }
            }

            var unrelated = dirtyTabs.Where(t => !relatedTabs.Contains(t)).ToList();
            if (unrelated.Count > 0 && ConfirmSaveDirtyFilesAsync is not null)
            {
                var labels = unrelated
                    .Select(t =>
                    {
                        var basePath = _activeProjectContext.RootDirectory ?? Path.GetDirectoryName(t.FilePath);
                        var displayPath = string.IsNullOrWhiteSpace(basePath)
                            ? t.FilePath
                            : Path.GetRelativePath(basePath, t.FilePath);
                        return $"{t.Title}（{displayPath}）";
                    })
                    .ToList();
                var confirmed = await ConfirmSaveDirtyFilesAsync(labels);
                if (!confirmed)
                {
                    StatusBarMessage = "已取消启动：未确认保存关联的未保存修改。";
                    return false;
                }
            }
        }

        var snapshots = dirtyTabs.ToDictionary(
            t => t,
            t => (Version: t.DocumentVersion, Text: t.Document.Text));

        foreach (var tab in dirtyTabs)
        {
            if (tab.CheckExternalModification())
            {
                tab.LocalStatusMessage = "磁盘文件已被外部修改，已暂停批量保存；请重载或覆盖保存后重试。";
                StatusBarMessage = $"{tab.Title} 存在外部修改冲突，已中止当前操作。";
                return false;
            }

            if (string.IsNullOrWhiteSpace(tab.FilePath))
            {
                tab.LocalStatusMessage = "未命名文档需先另存为磁盘文件后再运行。";
                StatusBarMessage = $"{tab.Title} 尚未保存到磁盘，已中止当前操作。";
                return false;
            }

            try
            {
                await SaveTabAsync(tab);
            }
            catch (Exception ex)
            {
                tab.LocalStatusMessage = $"保存失败：{ex.Message}（草稿保留在缓冲区）";
                StatusBarMessage = $"{tab.Title} 保存失败，已中止当前操作。";
                return false;
            }

            var snapshot = snapshots[tab];
            if (tab.DocumentVersion != snapshot.Version ||
                !string.Equals(tab.Document.Text, snapshot.Text, StringComparison.Ordinal))
            {
                StatusBarMessage = $"{tab.Title} 在保存期间再次变化，已中止本次启动。";
                return false;
            }
        }

        return true;
    }

    private async Task SaveTabAsync(DocumentTabViewModel tab)
    {
        if (tab.IsProjectConfig &&
            !ProjectConfigValidator.TryValidate(tab.Document.Text, out var configError))
        {
            throw new InvalidOperationException(configError);
        }

        tab.SaveToDisk();
        if (tab.IsOld8File && tab.IsLspOpened && _lspClient.IsRunning)
        {
            await _lspClient.DidSaveAsync(tab.FilePath, tab.Document.Text);
            await RefreshWorkspaceIndexStatusAsync();
        }

        tab.EnvForm?.MaskAllRevealed();
        tab.ProjectForm?.MaskAllRevealed();

        if (tab.IsProjectConfig)
        {
            RefreshWorkspaceFromSavedConfig();
            if (_lspClient.IsRunning)
            {
                _ = RefreshTestsAsync();
            }
        }
    }

    /// <summary>
    /// 窗口失焦或应用退到后台时，统一把各处已揭示的敏感值重新遮罩。
    /// </summary>
    public void MaskSensitiveForms()
    {
        foreach (var tab in OpenTabs)
        {
            tab.EnvForm?.MaskAllRevealed();
            tab.ProjectForm?.MaskAllRevealed();
        }
    }

    private (string? EntryPath, string? Error) ResolveCurrentEntry()
        => _workspaceService.ResolveEntryFile(BuildCurrentRunConfig(null), ActiveTab?.FilePath, _activeProjectContext);

    private (string? EntryPath, string? Error) ResolveEntryForAction(string? entryOverride, bool projectEntryOnly)
    {
        if (entryOverride is not null)
        {
            return _workspaceService.ResolveEntryFile(
                BuildCurrentRunConfig(entryOverride),
                ActiveTab?.FilePath,
                _activeProjectContext);
        }

        return projectEntryOnly ? ResolveProjectEntry() : ResolveCurrentEntry();
    }

    private RunConfiguration BuildCurrentRunConfig(string? entryOverride) => new()
    {
        EntryFilePath = entryOverride,
        ExplicitMode = SelectedMode,
        EnvironmentName = SelectedEnvironment == DefaultEnvironmentLabel ? null : SelectedEnvironment,
        WorkingDirectory = _activeProjectContext.RootDirectory
                          ?? _workspaceService.Current.RootDirectory
                          ?? (ActiveTab is not null ? Path.GetDirectoryName(ActiveTab.FilePath) : null),
        PreprocessorSymbols = [.. ParsePreprocessorSymbols()]
    };

    private IReadOnlyList<string> ParsePreprocessorSymbols()
        => PreprocessorSymbolsText.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

} 
