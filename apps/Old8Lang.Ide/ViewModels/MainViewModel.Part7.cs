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
    public IReadOnlyList<(int Offset, string Label)> GetDebugInlineHintsForFile(string? filePath)
        => filePath is not null && _debugInlineHintsByFile.TryGetValue(filePath, out var hints)
            ? hints
            : [];

    public void InvalidateDebugInlineHintsForFile(string filePath)
    {
        if (_debugInlineHintsByFile.Remove(filePath))
        {
            EditorDecorationsChanged?.Invoke();
        }
    }

    // ==================== 语言服务命令 (E01-E12) ====================

    private sealed record FormatTarget(
        DocumentTabViewModel Tab,
        string FilePath,
        TextDocument Document,
        int Version,
        string Text,
        int TabSize,
        bool InsertSpaces);

    private sealed record FormatRequestResult(
        bool Failed,
        bool HasEdits,
        string? UpdatedText,
        string? Error);

    private sealed record SaveFormatOutcome(bool Abort, string? SkipReason = null, string? AbortMessage = null)
    {
        public static SaveFormatOutcome Proceed(string? skipReason = null) => new(false, skipReason);
        public static SaveFormatOutcome Stop(string message) => new(true, null, message);
    }

    private FormatTarget CaptureFormatTarget(DocumentTabViewModel tab)
    {
        var editor = CurrentSettings.Editor;
        return new FormatTarget(
            tab,
            tab.FilePath,
            tab.Document,
            tab.DocumentVersion,
            tab.Document.Text,
            editor.TabSize,
            editor.ConvertTabsToSpaces);
    }

    private bool IsFormatTargetCurrent(FormatTarget target, bool requireActive)
    {
        if (!OpenTabs.Contains(target.Tab)) return false;
        if (!ReferenceEquals(target.Tab.Document, target.Document)) return false;
        if (target.Tab.DocumentVersion != target.Version) return false;
        if (!string.Equals(target.Document.Text, target.Text, StringComparison.Ordinal)) return false;
        if (target.Tab.IsReadOnly) return false;
        if (requireActive && !ReferenceEquals(ActiveTab, target.Tab)) return false;
        return true;
    }

    private async Task<FormatRequestResult> RequestFormatEditsAsync(FormatTarget target, CancellationToken ct)
    {
        using var timeoutCts = new CancellationTokenSource(FormattingRequestTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        try
        {
            IReadOnlyList<LspTextEdit> edits;
            var requester = FormattingRequestOverride;
            if (requester is not null)
            {
                edits = await requester(target.FilePath, target.TabSize, target.InsertSpaces, linkedCts.Token);
            }
            else
            {
                edits = await _lspClient.RequestFormattingAsync(
                    target.FilePath,
                    target.TabSize,
                    target.InsertSpaces,
                    linkedCts.Token);
            }

            if (edits.Count == 0)
            {
                return new FormatRequestResult(false, false, target.Text, null);
            }

            if (!TextEditApplier.TryApplyEdits(target.Text, edits, out var updated, out var error))
            {
                return new FormatRequestResult(true, false, null, error ?? "格式化编辑无效。");
            }

            return new FormatRequestResult(false, true, updated, null);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            return new FormatRequestResult(true, false, null, "格式化请求超时");
        }
        catch (OperationCanceledException ex)
        {
            return new FormatRequestResult(true, false, null,
                string.IsNullOrWhiteSpace(ex.Message) ? "格式化请求已取消" : ex.Message);
        }
        catch (Exception ex)
        {
            return new FormatRequestResult(true, false, null, ex.Message);
        }
    }

    private bool TryApplyFormattedTarget(FormatTarget target, string updated, out string? error)
    {
        error = null;
        if (!OpenTabs.Contains(target.Tab) || !ReferenceEquals(target.Tab.Document, target.Document))
        {
            error = "目标文档已关闭或更换。";
            return false;
        }

        if (target.Tab.DocumentVersion != target.Version ||
            !string.Equals(target.Document.Text, target.Text, StringComparison.Ordinal))
        {
            error = "目标文档内容已变化。";
            return false;
        }

        if (target.Tab.IsReadOnly)
        {
            error = "目标文档为只读。";
            return false;
        }

        if (string.Equals(updated, target.Text, StringComparison.Ordinal))
        {
            return true;
        }

        var versionBefore = target.Tab.DocumentVersion;
        target.Document.UndoStack.StartUndoGroup();
        try
        {
            target.Document.Replace(0, target.Document.TextLength, updated);
        }
        finally
        {
            target.Document.UndoStack.EndUndoGroup();
        }

        if (target.Tab.DocumentVersion == versionBefore)
        {
            OnActiveDocumentTextChanged(target.Tab);
        }

        RefreshLocalDocumentState(target.Tab);
        return true;
    }

    private async Task<SaveFormatOutcome> PrepareSaveFormattingAsync(DocumentTabViewModel tab)
    {
        if (!CurrentSettings.Editor.FormatOnSave || !tab.IsOld8File)
        {
            return SaveFormatOutcome.Proceed();
        }

        if (!IsLspRequestAvailable)
        {
            return SaveFormatOutcome.Proceed("语言服务器未连接");
        }

        if (!OpenTabs.Contains(tab) || tab.IsReadOnly)
        {
            return SaveFormatOutcome.Stop("文档已关闭或只读，已停止本次保存；请重新保存。");
        }

        var target = CaptureFormatTarget(tab);
        if (ReferenceEquals(ActiveTab, tab))
        {
            FormattingStarted?.Invoke(tab);
        }

        var result = await RequestFormatEditsAsync(target, CancellationToken.None);
        if (result.Failed)
        {
            if (!IsFormatTargetCurrent(target, requireActive: false))
            {
                return SaveFormatOutcome.Stop("文档在格式化等待期间已更改、关闭或另存，已停止本次保存；请重新保存。");
            }

            if (tab.CheckExternalModification())
            {
                return SaveFormatOutcome.Stop("磁盘文件已被外部修改，已暂停保存；草稿保留在缓冲区。");
            }

            AppendBuildLog($"[FormatOnSave] 自动格式化失败，已继续保存：{result.Error}");
            return SaveFormatOutcome.Proceed(result.Error ?? "格式化失败");
        }

        if (!IsFormatTargetCurrent(target, requireActive: false))
        {
            return SaveFormatOutcome.Stop("文档在格式化等待期间已更改、关闭或另存，已停止本次保存；请重新保存。");
        }

        if (tab.CheckExternalModification())
        {
            return SaveFormatOutcome.Stop("磁盘文件已被外部修改，已暂停保存；草稿保留在缓冲区。");
        }

        if (!result.HasEdits || string.Equals(result.UpdatedText, target.Text, StringComparison.Ordinal))
        {
            return SaveFormatOutcome.Proceed();
        }

        if (!TryApplyFormattedTarget(target, result.UpdatedText!, out var applyError))
        {
            return SaveFormatOutcome.Proceed(applyError ?? "格式化结果无法应用");
        }

        if (tab.IsReadOnly)
        {
            return SaveFormatOutcome.Stop("文档已变为只读，已停止本次保存；请重新保存。");
        }

        if (!OpenTabs.Contains(tab) ||
            !ReferenceEquals(tab.Document, target.Document) ||
            !string.Equals(tab.Document.Text, result.UpdatedText, StringComparison.Ordinal))
        {
            return SaveFormatOutcome.Stop("文档在应用格式化后发生变化，已停止本次保存；请重新保存。");
        }

        if (tab.CheckExternalModification())
        {
            return SaveFormatOutcome.Stop("磁盘文件已被外部修改，已暂停保存；草稿保留在缓冲区。");
        }

        if (ReferenceEquals(ActiveTab, tab))
        {
            FormattingApplied?.Invoke(tab);
        }

        return SaveFormatOutcome.Proceed();
    }

    [RelayCommand]
    public async Task FormatActiveDocumentAsync()
    {
        if (ActiveTab is not { IsOld8File: true, IsReadOnly: false } tab) return;
        if (!IsLspRequestAvailable)
        {
            StatusBarMessage = "格式化失败：语言服务器未连接";
            return;
        }

        var target = CaptureFormatTarget(tab);
        FormattingStarted?.Invoke(tab);
        var result = await RequestFormatEditsAsync(target, CancellationToken.None);
        if (result.Failed)
        {
            StatusBarMessage = $"格式化失败：{result.Error}";
            return;
        }

        if (!IsFormatTargetCurrent(target, requireActive: true))
        {
            StatusBarMessage = "已丢弃过期的格式化结果。";
            return;
        }

        if (tab.CheckExternalModification())
        {
            tab.LocalStatusMessage = "磁盘文件已被外部修改，已暂停格式化；草稿保留在缓冲区。";
            StatusBarMessage = "磁盘文件已被外部修改，未应用格式化结果。";
            return;
        }

        if (!result.HasEdits || string.Equals(result.UpdatedText, target.Text, StringComparison.Ordinal))
        {
            StatusBarMessage = "文档无需格式化";
            return;
        }

        if (!TryApplyFormattedTarget(target, result.UpdatedText!, out var applyError))
        {
            StatusBarMessage = $"格式化失败：{applyError}";
            return;
        }

        FormattingApplied?.Invoke(tab);
        StatusBarMessage = "已格式化文档";
    }

    [RelayCommand]
    public async Task SearchInProjectAsync()
    {
        SearchMatches.Clear();
        if (string.IsNullOrWhiteSpace(SearchQuery)) return;
        var results = await _workspaceService.SearchTextAsync(SearchQuery);
        foreach (var r in results) SearchMatches.Add(r);
        StatusBarMessage = $"搜索 “{SearchQuery}” 找到 {SearchMatches.Count} 处匹配";
    }

    [RelayCommand]
    public async Task SearchWorkspaceSymbolsAsync()
    {
        WorkspaceSymbols.Clear();
        if (!_lspClient.IsRunning || string.IsNullOrWhiteSpace(WorkspaceSymbolQuery)) return;
        var results = await _lspClient.RequestWorkspaceSymbolsAsync(WorkspaceSymbolQuery);
        foreach (var r in results) WorkspaceSymbols.Add(r);
    }

    [RelayCommand]
    public async Task RefreshWorkspaceIndexStatusAsync()
    {
        if (!_lspClient.IsRunning)
        {
            WorkspaceIndexStatusText = "索引: 未连接";
            _workspaceIndexDetailText = "";
            _workspaceIndexIncomplete = false;
            Settings.RefreshWorkspaceIndexStatusText();
            return;
        }

        try
        {
            var status = await _lspClient.RequestWorkspaceIndexStatusAsync();
            WorkspaceIndexStatusText = WorkspaceIndexStatusFormatter.FormatBadge(status);
            _workspaceIndexDetailText = WorkspaceIndexStatusFormatter.FormatTooltip(status);
            _workspaceIndexIncomplete = !status.IsComplete;
            RefreshSettingsIndexStatusTooltip();
            Settings.RefreshWorkspaceIndexStatusText();
        }
        catch (Exception ex)
        {
            WorkspaceIndexStatusText = "索引: 状态不可用";
            _workspaceIndexDetailText = "";
            AppendBuildLog($"[LSP] 读取工作区索引状态失败：{ex.Message}");
            Settings.RefreshWorkspaceIndexStatusText();
        }
    }

    [RelayCommand]
    public async Task ShowWorkspaceIndexStatusAsync()
    {
        await RefreshWorkspaceIndexStatusAsync();
        if (!_lspClient.IsRunning)
        {
            StatusBarMessage = "Old8Lang 语言服务器未连接，无法读取工作区索引状态";
            return;
        }

        try
        {
            var status = await _lspClient.RequestWorkspaceIndexStatusAsync();
            WorkspaceIndexStatusText = WorkspaceIndexStatusFormatter.FormatBadge(status);
            StatusBarMessage = WorkspaceIndexStatusFormatter.FormatBadge(status);
            _workspaceIndexDetailText = WorkspaceIndexStatusFormatter.FormatTooltip(status);
            _workspaceIndexIncomplete = !status.IsComplete;
            RefreshSettingsIndexStatusTooltip();
            AppendBuildLog(WorkspaceIndexStatusFormatter.FormatTooltip(status).Replace("\n", " | "));
        }
        catch (Exception ex)
        {
            StatusBarMessage = $"读取工作区索引状态失败：{ex.Message}";
        }
    }

    [RelayCommand]
    public async Task ContinueWorkspaceIndexAsync()
    {
        if (!_lspClient.IsRunning)
        {
            StatusBarMessage = "Old8Lang 语言服务器未连接，无法继续索引工作区";
            return;
        }

        try
        {
            var status = await _lspClient.ContinueWorkspaceIndexingAsync();
            WorkspaceIndexStatusText = WorkspaceIndexStatusFormatter.FormatBadge(status);
            _workspaceIndexDetailText = WorkspaceIndexStatusFormatter.FormatTooltip(status);
            _workspaceIndexIncomplete = !status.IsComplete;
            RefreshSettingsIndexStatusTooltip();
            StatusBarMessage = $"索引预算已扩展到 {status.FileBudget}，当前已索引 {status.IndexedFileCount} 个文件";
            AppendBuildLog($"[LSP] 继续索引：{WorkspaceIndexStatusFormatter.FormatTooltip(status).Replace("\n", " | ")}");
        }
        catch (Exception ex)
        {
            StatusBarMessage = $"继续索引失败：{ex.Message}";
        }
        finally
        {
            Settings.RefreshWorkspaceIndexStatusText();
        }
    }

    [RelayCommand]
    public async Task RebuildWorkspaceIndexAsync()
    {
        if (!_lspClient.IsRunning)
        {
            StatusBarMessage = "Old8Lang 语言服务器未连接，无法重建工作区索引";
            return;
        }

        try
        {
            var status = await _lspClient.RebuildWorkspaceIndexAsync();
            WorkspaceIndexStatusText = WorkspaceIndexStatusFormatter.FormatBadge(status);
            _workspaceIndexDetailText = WorkspaceIndexStatusFormatter.FormatTooltip(status);
            _workspaceIndexIncomplete = !status.IsComplete;
            RefreshSettingsIndexStatusTooltip();
            StatusBarMessage = $"工作区索引已重建，共 {status.IndexedFileCount} 个文件";
            AppendBuildLog($"[LSP] 重建索引：{WorkspaceIndexStatusFormatter.FormatTooltip(status).Replace("\n", " | ")}");
        }
        catch (Exception ex)
        {
            StatusBarMessage = $"重建工作区索引失败：{ex.Message}";
        }
        finally
        {
            Settings.RefreshWorkspaceIndexStatusText();
        }
    }

    private void RefreshSettingsIndexStatusTooltip()
    {
        OnPropertyChanged(nameof(ServiceHealthTooltip));
    }

    [RelayCommand]
    public async Task RestartLspAsync()
    {
        var sourceTabs = OpenTabs.Where(t => t.IsOld8File && !t.IsReadOnly).ToList();
        if (sourceTabs.Count == 0)
        {
            LspStatusText = "LSP: 未启动（首次打开 .old8 时启动）";
            return;
        }

        foreach (var tab in OpenTabs)
        {
            tab.IsLspOpened = false;
        }

        OnLspStopped();
        await EnsureLspStartedAsync(_workspaceService.Current.RootDirectory, forceRestart: true);
        if (!_lspClient.IsRunning)
        {
            return;
        }

        foreach (var tab in sourceTabs)
        {
            await _lspClient.DidOpenAsync(tab.FilePath, tab.Document.Text, tab.DocumentVersion);
            tab.IsLspOpened = true;
        }

        await PushProjectConfigurationAsync();
        if (ActiveTab is not null)
        {
            await RefreshActiveDocumentIntelligenceAsync(ActiveTab);
            await RefreshDocumentDecorationsAsync(ActiveTab);
        }
    }

    [RelayCommand]
    public async Task RestartWorkerAsync()
    {
        await _workerClient.StartAsync(_workspaceService.Current.RootDirectory);
        WorkerStatusText = _workerClient.IsRunning ? "Worker: 运行中" : "Worker: 待命";
        AppendBuildLog("[Worker] 已重启 Tooling Worker。");
    }

    [RelayCommand]
    public void ToggleFormMode()
    {
        if (ActiveTab is { IsFormAvailable: true } tab)
        {
            tab.IsFormMode = !tab.IsFormMode;
        }
    }

    [RelayCommand]
    public void ToggleTheme()
    {
        if (Application.Current is null) return;
        ThemePreference = Application.Current.ActualThemeVariant == ThemeVariant.Dark
            ? UiThemePreference.Light
            : UiThemePreference.Dark;
    }

    public async Task<IReadOnlyList<LspCompletionItem>> RequestCompletionAsync(
        int line,
        int character,
        int triggerKind = 1,
        string? triggerCharacter = null,
        CancellationToken ct = default)
        => (await RequestCompletionListAsync(
            line, character, triggerKind, triggerCharacter, ct)).Items;

    public async Task<LspCompletionList> RequestCompletionListAsync(
        int line,
        int character,
        int triggerKind = 1,
        string? triggerCharacter = null,
        CancellationToken ct = default)
    {
        var outcome = await RequestCompletionOutcomeAsync(line, character, triggerKind, triggerCharacter, ct);
        return new LspCompletionList(outcome.Items, outcome.IsIncomplete);
    }

} 
