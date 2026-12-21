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
    public async Task OpenFileAsync(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
        {
            StatusBarMessage = $"文件不存在：{fullPath}";
            return;
        }

        var existing = OpenTabs.FirstOrDefault(t => string.Equals(t.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            ActiveTab = existing;
            RecordRecentFile(fullPath);
            return;
        }

        if (_workspaceService.Current.Kind == WorkspaceKind.None)
        {
            _workspaceService.OpenSingleFile(fullPath);
            WorkspaceTitle = $"单文件：{Path.GetFileName(fullPath)}";
        }

        var content = await File.ReadAllTextAsync(fullPath, Encoding.UTF8);
        var tab = new DocumentTabViewModel(fullPath, content, workspaceRoot: _workspaceService.Current.RootDirectory);
        AttachTabBehaviors(tab);
        OpenTabs.Add(tab);
        ActiveTab = tab;

        if (tab.IsOld8File)
        {
            await EnsureLspStartedAsync(_workspaceService.Current.RootDirectory);
            if (_lspClient.IsRunning)
            {
                await _lspClient.DidOpenAsync(tab.FilePath, content, tab.DocumentVersion);
                tab.IsLspOpened = true;
            }
        }

        RefreshLocalDocumentState(tab);
        await RefreshActiveDocumentIntelligenceAsync(tab);
        RecordRecentFile(fullPath);
        StatusBarMessage = $"已打开：{fullPath}";
    }

    public async Task OpenFolderAsync(string folderPath)
    {
        CloseInterpreterSession("项目/工作区已切换，解释会话已关闭。");
        var state = _workspaceService.OpenFolderOrProject(folderPath);
        OnProjectRootOrModeInvalidated();
        ClearRunDiagnostic();
        FileTree.Clear();
        foreach (var node in _workspaceService.BuildFileTree())
        {
            FileTree.Add(node);
        }

        _projectSelections.Clear();
        _activeContextKey = null;
        ApplyActiveProjectContext(state, documentPath: null, restoreSelection: false);

        AvailableEnvironments.Clear();
        AvailableEnvironments.Add(DefaultEnvironmentLabel);
        foreach (var env in state.AvailableEnvironments)
        {
            AvailableEnvironments.Add(env);
        }

        SelectedEnvironment = DefaultEnvironmentLabel;

        if (state.Kind == WorkspaceKind.Project)
        {
            var projName = state.ProjectConfig?.ProjectName ?? Path.GetFileName(state.RootDirectory);
            WorkspaceTitle = state.ConfigError is null
                ? $"项目：{projName} ({state.RootDirectory})"
                : $"项目配置错误：{state.ConfigError}";

            if (state.ProjectConfig is not null)
            {
                SelectedMode = WorkspaceService.ParseRuntimeName(state.ProjectConfig.Old8Lang.Runtime);
            }
        }
        else
        {
            WorkspaceTitle = $"文件夹：{state.RootDirectory}";
        }

        LoadProjectScripts(_activeProjectContext);

        if (OpenTabs.Any(t => t.IsOld8File))
        {
            await RestartLspAsync();
        }

        // 若项目有 main 入口且存在，自动打开
        if (state.Kind == WorkspaceKind.Project && state.ProjectConfig?.Main is { Length: > 0 } mainRel &&
            state.RootDirectory is not null)
        {
            var mainPath = Path.GetFullPath(Path.Combine(state.RootDirectory, mainRel));
            if (File.Exists(mainPath))
            {
                await OpenFileAsync(mainPath);
            }
        }

        StatusBarMessage = $"工作区已打开：{state.RootDirectory}";
    }

    public void OnActiveDocumentTextChanged(DocumentTabViewModel tab)
    {
        if (tab.IsReadOnly) return;
        tab.IsDirty = true;
        tab.DocumentVersion++;
        _lspRequests.InvalidateDocument(LspClient.ToDocumentUri(tab.FilePath));
        _decorationsByFile.Remove(tab.FilePath);
        RecordNavigationEdit(
            tab.FilePath,
            Math.Max(1, tab.CaretLine),
            Math.Max(1, tab.CaretColumn),
            CaptureTabSelection(tab));
        DebugSession.InlineHintsByFile.Remove(tab.FilePath);
        if (ExecutionOutput.RunDiagnostic?.FilePath == tab.FilePath) ClearRunDiagnostic();
        if (tab.IsOld8File && tab.Diagnostics.Count > 0)
        {
            tab.ApplyLspDiagnostics([]);
            RebuildProblemsList();
            EditorDecorationsChanged?.Invoke();
        }
        UpdateStaleState();
        Profiler.CheckSourceHash(ComputeTextHash(tab.Document.Text));

        // 文档同步立即排队，不跟 AST 分析共用延迟；排队顺序保证服务端看到递增版本。
        if (tab.IsOld8File && _lspClient.IsRunning)
        {
            _ = SyncDocumentChangeAsync(tab.FilePath, tab.Document.Text, tab.DocumentVersion);
        }

        if (tab.IsStructuredDocument)
        {
            ScheduleLocalDocumentRefresh(tab);
        }

        _astDebounceCts?.Cancel();
        if (!tab.IsOld8File)
        {
            return;
        }

        _astDebounceCts = new CancellationTokenSource();
        var ct = _astDebounceCts.Token;
        var astVersion = tab.DocumentVersion;
        var astPath = tab.FilePath;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(180, ct);
                if (!_lspClient.IsRunning || ct.IsCancellationRequested)
                {
                    return;
                }

                var snapshot = await _lspClient.RequestAstAsync(
                    astPath,
                    astVersion,
                    preprocessorSignature: PreprocessorSymbolsText,
                    ct: ct);

                if (!ct.IsCancellationRequested)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (ActiveTab == tab && tab.DocumentVersion == astVersion && tab.IsOld8File)
                        {
                            Ast.ApplySnapshot(snapshot);
                        }
                    });
                }
            }
            catch (OperationCanceledException __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }
            catch (Exception ex)
            {
                AppendBuildLog($"[AST] 刷新失败：{ex.Message}");
            }
        }, ct);
    }

    private async Task SyncDocumentChangeAsync(string path, string text, int version)
    {
        try
        {
            await _lspClient.DidChangeAsync(path, text, version);
        }
        catch (Exception ex)
        {
            AppendBuildLog($"[LSP] 文档同步失败：{ex.Message}");
        }
    }

    [RelayCommand]
    public async Task SaveActiveDocumentAsync()
    {
        if (ActiveTab is null || ActiveTab.IsReadOnly) return;
        var tab = ActiveTab;
        if (tab.CheckExternalModification())
        {
            tab.LocalStatusMessage = "磁盘文件已被外部修改，已暂停保存；请重载磁盘版本或覆盖保存。";
            StatusBarMessage = $"{tab.Title} 存在外部修改冲突，草稿保留在缓冲区。";
            return;
        }

        try
        {
            var formatOutcome = await PrepareSaveFormattingAsync(tab);
            if (formatOutcome.Abort)
            {
                var abortMessage = formatOutcome.AbortMessage ?? "保存已中止；请重新保存。";
                tab.LocalStatusMessage = $"{abortMessage}（草稿保留在缓冲区）";
                StatusBarMessage = abortMessage;
                return;
            }

            await SaveTabAsync(tab);
            var skipReason = formatOutcome.SkipReason;
            tab.LocalStatusMessage = skipReason is null
                ? "已保存到磁盘。"
                : $"已保存到磁盘（已跳过格式化：{skipReason}）。";
            StatusBarMessage = skipReason is null
                ? $"已保存：{tab.Title}"
                : $"{tab.Title}：已保存（已跳过格式化：{skipReason}）";
        }
        catch (Exception ex)
        {
            tab.LocalStatusMessage = $"保存失败：{ex.Message}（缓冲区与草稿已保留）";
            StatusBarMessage = $"保存失败：{ex.Message}";
        }
    }

    /// <summary>
    /// 全部保存（快捷键由预设绑定表决定）：按标签顺序保存已修改文档；复用外部修改冲突检测，
    /// 遇到冲突/配置无效/保存失败立即停止，绝不强制覆盖，并在状态栏列出已保存、失败与未处理项。
    /// </summary>
    [RelayCommand]
    public async Task SaveAllAsync()
    {
        var dirtyTabs = OpenTabs.Where(t => t.IsDirty && !t.IsReadOnly).ToList();
        if (dirtyTabs.Count == 0)
        {
            StatusBarMessage = "没有未保存的文档";
            return;
        }

        var savedTitles = new List<string>();
        var formatSkips = new List<string>();
        string? failureTitle = null;
        string? failureKind = null;
        string? failureDetail = null;
        var unprocessed = new List<string>();

        for (var i = 0; i < dirtyTabs.Count; i++)
        {
            var tab = dirtyTabs[i];
            if (tab.IsProjectConfig && !ProjectConfigValidator.TryValidate(tab.Document.Text, out var configError))
            {
                tab.LocalStatusMessage = $"项目配置无法保存：{configError}";
                failureTitle = tab.Title;
                failureKind = "配置无效";
                failureDetail = configError;
                unprocessed.AddRange(dirtyTabs.Skip(i + 1).Select(t => t.Title));
                break;
            }

            if (tab.CheckExternalModification())
            {
                tab.LocalStatusMessage = "磁盘文件已被外部修改，已暂停批量保存；请重载或覆盖保存后重试。";
                failureTitle = tab.Title;
                failureKind = "外部修改冲突";
                failureDetail = "未强制覆盖，草稿保留在缓冲区";
                unprocessed.AddRange(dirtyTabs.Skip(i + 1).Select(t => t.Title));
                break;
            }

            try
            {
                var formatOutcome = await PrepareSaveFormattingAsync(tab);
                if (formatOutcome.Abort)
                {
                    tab.LocalStatusMessage = $"{formatOutcome.AbortMessage}（草稿保留在缓冲区）";
                    failureTitle = tab.Title;
                    failureKind = "保存中止";
                    failureDetail = formatOutcome.AbortMessage;
                    unprocessed.AddRange(dirtyTabs.Skip(i + 1).Select(t => t.Title));
                    break;
                }

                await SaveTabAsync(tab);
                if (formatOutcome.SkipReason is { } skipReason)
                {
                    tab.LocalStatusMessage = $"已保存到磁盘（已跳过格式化：{skipReason}）。";
                    formatSkips.Add($"{tab.Title}（{skipReason}）");
                }
                else
                {
                    tab.LocalStatusMessage = "已保存到磁盘。";
                }

                savedTitles.Add(tab.Title);
            }
            catch (Exception ex)
            {
                tab.LocalStatusMessage = $"保存失败：{ex.Message}（草稿保留在缓冲区）";
                failureTitle = tab.Title;
                failureKind = "保存失败";
                failureDetail = ex.Message;
                unprocessed.AddRange(dirtyTabs.Skip(i + 1).Select(t => t.Title));
                break;
            }
        }

        StatusBarMessage = FormatSaveAllStatus(savedTitles, failureTitle, failureKind, failureDetail, unprocessed, formatSkips);
    }

    private static string FormatSaveAllStatus(
        IReadOnlyList<string> savedTitles,
        string? failureTitle,
        string? failureKind,
        string? failureDetail,
        IReadOnlyList<string> unprocessed,
        IReadOnlyList<string>? formatSkips = null)
    {
        var savedPart = savedTitles.Count > 0
            ? $"已保存 {savedTitles.Count} 个文档（{string.Join("、", savedTitles)}）"
            : "";
        var skipPart = formatSkips is { Count: > 0 }
            ? $"；跳过格式化：{string.Join("、", formatSkips)}"
            : "";
        if (failureTitle is null)
        {
            return savedPart.Length == 0 ? "没有未保存的文档" : $"全部保存完成：{savedPart}{skipPart}";
        }

        var prefix = savedPart.Length == 0 ? "" : $"{savedPart}；";
        var detail = string.IsNullOrWhiteSpace(failureDetail) ? "" : $"：{failureDetail}";
        var pending = unprocessed.Count == 0 ? "无其他未处理文档" : $"未处理：{string.Join("、", unprocessed)}";
        return $"全部保存已停止：{prefix}{failureTitle} {failureKind}{detail}；{pending}{skipPart}";
    }

    /// <summary>放弃本地缓冲区，改用磁盘内容；Ctrl+Z 仍可恢复刚才的本地草稿。</summary>
    [RelayCommand]
    public async Task ReloadActiveDocumentAsync()
    {
        if (ActiveTab is not { IsReadOnly: false } tab) return;
        if (!File.Exists(tab.FilePath))
        {
            StatusBarMessage = $"磁盘文件不存在：{tab.FilePath}";
            return;
        }

        try
        {
            var text = await File.ReadAllTextAsync(tab.FilePath, Encoding.UTF8);
            tab.Document.Text = text;
            tab.MarkDiskContent(text);
            tab.LocalStatusMessage = "已重载磁盘版本；按 Ctrl+Z 可恢复刚才的本地草稿。";
            StatusBarMessage = $"{tab.Title}：已重载磁盘版本";
            RefreshLocalDocumentState(tab);
            RefreshFormAfterTextChange(tab);
        }
        catch (Exception ex)
        {
            StatusBarMessage = $"重载失败：{ex.Message}";
        }
    }

    [RelayCommand]
    public async Task ForceSaveActiveDocumentAsync()
    {
        if (ActiveTab is not { IsReadOnly: false } tab) return;
        try
        {
            await SaveTabAsync(tab);
            tab.LocalStatusMessage = "已覆盖磁盘文件。";
            StatusBarMessage = $"{tab.Title}：已覆盖保存";
        }
        catch (Exception ex)
        {
            tab.LocalStatusMessage = $"覆盖保存失败：{ex.Message}（缓冲区与草稿已保留）";
            StatusBarMessage = tab.LocalStatusMessage;
        }
    }

    /// <summary>
    /// 另存为新文件：内容写入目标路径后重建标签，旧 URI 关闭 LSP 注册，
    /// 新扩展名驱动重新分类（源码 / JSON / 环境文件）并按需登记到 LSP。
    /// </summary>
    [RelayCommand]
    public async Task SaveActiveDocumentAsAsync(string newPath)
    {
        if (ActiveTab is null || string.IsNullOrWhiteSpace(newPath)) return;

        var tab = ActiveTab;
        var fullPath = Path.GetFullPath(newPath);
        if (string.Equals(fullPath, tab.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            await SaveActiveDocumentAsync();
            return;
        }

        if (OpenTabs.Any(t => !ReferenceEquals(t, tab)
                              && string.Equals(t.FilePath, fullPath, StringComparison.OrdinalIgnoreCase)))
        {
            StatusBarMessage = $"另存失败：{fullPath} 已在另一个标签中打开。";
            return;
        }

        try
        {
            await AtomicFile.SaveAsync(fullPath, tab.Document.Text);
        }
        catch (Exception ex)
        {
            tab.LocalStatusMessage = $"另存失败：{ex.Message}（缓冲区仍保留在原标签）";
            StatusBarMessage = $"另存失败：{ex.Message}";
            return;
        }

        if (tab.IsOld8File && tab.IsLspOpened && _lspClient.IsRunning)
        {
            try
            {
                await _lspClient.DidCloseAsync(tab.FilePath);
            }
            catch (Exception __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }

            tab.IsLspOpened = false;
        }

        var replacement = new DocumentTabViewModel(
            fullPath,
            tab.Document.Text,
            workspaceRoot: _workspaceService.Current.RootDirectory);
        if (replacement.IsFormAvailable)
        {
            replacement.IsFormMode = tab.IsFormMode;
        }

        AttachTabBehaviors(replacement);
        var index = OpenTabs.IndexOf(tab);
        if (index >= 0)
        {
            OpenTabs[index] = replacement;
        }
        else
        {
            OpenTabs.Add(replacement);
        }

        ActiveTab = replacement;

        if (replacement.IsOld8File)
        {
            await EnsureLspStartedAsync(_workspaceService.Current.RootDirectory);
            if (_lspClient.IsRunning)
            {
                await _lspClient.DidOpenAsync(
                    replacement.FilePath,
                    replacement.Document.Text,
                    replacement.DocumentVersion);
                replacement.IsLspOpened = true;
            }

            await RefreshActiveDocumentIntelligenceAsync(replacement);
        }

        replacement.LocalStatusMessage = $"已另存为：{fullPath}";
        StatusBarMessage = replacement.LocalStatusMessage;
    }

    [RelayCommand]
    public async Task CloseTabAsync(DocumentTabViewModel? tab)
    {
        tab ??= ActiveTab;
        if (tab is null) return;

        if (tab.IsOld8File && tab.IsLspOpened && _lspClient.IsRunning)
        {
            try { await _lspClient.DidCloseAsync(tab.FilePath); } catch (Exception __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }
            tab.IsLspOpened = false;
        }

        InvalidateDocumentDecorations(tab.FilePath);
        var idx = OpenTabs.IndexOf(tab);
        OpenTabs.Remove(tab);
        if (ActiveTab == tab)
        {
            ActiveTab = OpenTabs.Count > 0 ? OpenTabs[Math.Clamp(idx - 1, 0, OpenTabs.Count - 1)] : null;
        }

        RebuildProblemsList();
        _ = RefreshProjectInspectionAfterBufferClosedAsync(tab);
    }

} 
