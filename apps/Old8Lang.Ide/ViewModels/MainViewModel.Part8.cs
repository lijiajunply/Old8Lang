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
    public async Task<CompletionRequestOutcome> RequestCompletionOutcomeAsync(
        int line,
        int character,
        int triggerKind = 1,
        string? triggerCharacter = null,
        CancellationToken ct = default)
    {
        if (ActiveTab is null || !ActiveTab.IsOld8File || !_lspClient.IsRunning)
        {
            return CompletionRequestOutcome.NotReady;
        }

        try
        {
            var list = await _lspClient.RequestCompletionListAsync(
                ActiveTab.FilePath, line, character, triggerKind, triggerCharacter, ct);
            return CompletionRequestOutcome.Success(list);
        }
        catch (OperationCanceledException)
        {
            return CompletionRequestOutcome.Canceled;
        }
        catch
        {
            return CompletionRequestOutcome.Failed;
        }
    }

    /// <summary>
    /// 悬停查询：只对已同步的 .old8 文档发起，返回包含 Markdown 与范围的完整结果；不可用时返回 null。
    /// </summary>
    public async Task<LspHoverResult?> RequestHoverAsync(int line, int character, CancellationToken ct = default)
    {
        if (ActiveTab is null || !ActiveTab.IsOld8File || !_lspClient.IsRunning) return null;
        try
        {
            return await _lspClient.RequestHoverAsync(ActiveTab.FilePath, line, character, ct);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 悬停查询：只对已同步的 .old8 文档发起，返回 Markdown 文本；不可用时返回 null。
    /// </summary>
    public async Task<string?> RequestHoverTextAsync(int line, int character, CancellationToken ct = default)
    {
        var hover = await RequestHoverAsync(line, character, ct);
        return hover?.MarkdownContent;
    }

    public async Task UpdateHoverAsync(int line, int character)
    {
        if (ActiveTab is not { IsOld8File: true } || !_lspClient.IsRunning) return;
        try
        {
            var hover = await _lspClient.RequestHoverAsync(ActiveTab.FilePath, line, character);
            HoverInfoText = hover?.MarkdownContent ?? "";
        }
        catch (Exception __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }
    }

    public async Task<LspSignatureHelpResult?> RequestSignatureHelpAsync(
        int line,
        int character,
        CancellationToken cancellationToken = default)
    {
        if (ActiveTab is not { IsOld8File: true } tab || !_lspClient.IsRunning)
        {
            return null;
        }

        var requestPath = tab.FilePath;
        var requestVersion = tab.DocumentVersion;
        var (ticket, requestToken) = BeginLspRequest("signatureHelp", requestPath, requestVersion);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, requestToken);
        try
        {
            var result = await _lspClient.RequestSignatureHelpAsync(
                requestPath,
                line,
                character,
                linked.Token);
            return IsLspRequestCurrent(ticket, requestPath, requestVersion) ? result : null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            CompleteLspRequest(ticket);
        }
    }

    public void ApplySignatureHelp(LspSignatureHelpResult? result)
    {
        var presentation = SignatureHelpFormatter.Present(result);
        SignatureHelpText = presentation.AccessibleText;
        SignatureHelpPrefix = presentation.Prefix;
        SignatureHelpActiveParameter = presentation.ActiveParameter;
        SignatureHelpSuffix = presentation.Suffix;
        SignatureHelpParameterLabel = presentation.ParameterLabel;
    }

    public void ClearSignatureHelp() => ApplySignatureHelp(null);

    public async Task GoToDefinitionAsync(int line, int character)
    {
        if (ActiveTab is not { IsOld8File: true } tab || !_lspClient.IsRunning) return;
        var requestPath = tab.FilePath;
        var requestVersion = tab.DocumentVersion;
        var (ticket, token) = BeginLspRequest("definition", requestPath, requestVersion);
        IReadOnlyList<LspLocation> locs;
        try
        {
            locs = await _lspClient.RequestDefinitionAsync(requestPath, line, character, token);
            if (!IsLspRequestCurrent(ticket, requestPath, requestVersion)) return;
        }
        catch
        {
            return;
        }
        finally
        {
            CompleteLspRequest(ticket);
        }

        var candidates = GetDefinitionLocations(locs);
            // 定义去重并排除空白路径，保持服务端顺序。
        candidates = candidates
            .Where(item => !string.IsNullOrWhiteSpace(item.FilePath))
            .GroupBy(item => $"{item.FilePath.ToUpperInvariant()}|{item.Line}|{item.Column}")
            .Select(group => group.First())
            .ToList();
        if (candidates.Count == 0)
        {
            StatusBarMessage = "未找到符号定义";
            return;
        }

        var chosen = candidates[0];
        if (candidates.Count > 1 && ChooseNavigationLocationAsync is not null)
        {
            var selected = await ChooseNavigationLocationAsync(candidates);
            if (selected is null)
            {
                StatusBarMessage = "已取消选择定义";
                return;
            }

            chosen = selected;
        }

        await NavigateToHistoryLocationAsync(chosen);
        if (candidates.Count > 1)
        {
            StatusBarMessage = $"找到 {candidates.Count} 处定义，已跳转到 {Path.GetFileName(chosen.FilePath)}:{chosen.Line}";
        }
    }

    public LspLocation? SymbolDeclaration { get; private set; }
    [ObservableProperty]
    private string _referenceSummaryText = "";
    [ObservableProperty]
    private bool _referencesIndexIncomplete;
    [ObservableProperty]
    private int _referenceTotalCount;

    public async Task FindReferencesAsync(int line, int character)
    {
        if (ActiveTab is not { IsOld8File: true } tab || !_lspClient.IsRunning) return;
        var requestPath = tab.FilePath;
        var requestVersion = tab.DocumentVersion;
        References.Clear();
        ReferenceSummaryText = "";
        ReferencesIndexIncomplete = false;
        ReferenceTotalCount = 0;
        SymbolDeclaration = null;

        IReadOnlyList<LspLocation> references;
        IReadOnlyList<LspLocation> definitions = [];
        var (ticket, token) = BeginLspRequest("references", requestPath, requestVersion);
        var (defTicket, defToken) = BeginLspRequest("definition", requestPath, requestVersion);
        try
        {
            definitions = await _lspClient.RequestDefinitionAsync(requestPath, line, character, defToken);
            references = await _lspClient.RequestReferencesAsync(
                requestPath, line, character, includeDeclaration: false, token);
            if (!IsLspRequestCurrent(ticket, requestPath, requestVersion)) return;
        }
        catch
        {
            return;
        }
        finally
        {
            CompleteLspRequest(ticket);
            CompleteLspRequest(defTicket);
        }

        var declarationLocation = definitions.FirstOrDefault();
        if (declarationLocation is not null)
        {
            SymbolDeclaration = declarationLocation;
        }

        static string Key(LspLocation loc) =>
            $"{loc.Uri}|{loc.Range.Start.Line}|{loc.Range.Start.Character}|{loc.Range.End.Line}|{loc.Range.End.Character}";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var declarationKey = declarationLocation is null ? null : Key(declarationLocation);
        var openDocument = OpenTabs.FirstOrDefault(t =>
            string.Equals(t.FilePath, requestPath, StringComparison.OrdinalIgnoreCase));
        foreach (var location in references)
        {
            var key = Key(location);
            if (!seen.Add(key)) continue;
            if (declarationKey is not null && string.Equals(key, declarationKey, StringComparison.Ordinal)) continue;
            var path = LspClient.FromDocumentUri(location.Uri);
            var snippet = ReadReferenceSnippet(path, location.Range.Start.Line);
            References.Add(new ReferenceItemViewModel(
                path,
                Path.GetFileName(path),
                location.Range.Start.Line + 1,
                location.Range.Start.Character + 1,
                $"{Path.GetFileName(path)}:{location.Range.Start.Line + 1}:{location.Range.Start.Character + 1}",
                IsDeclaration: false,
                EndLine: location.Range.End.Line + 1,
                EndColumn: location.Range.End.Character + 1,
                ContextSnippet: snippet));
        }

        ReferenceTotalCount = References.Count;
        ReferencesIndexIncomplete = WorkspaceIndexStatusText.Contains("未完成", StringComparison.Ordinal) ||
                                    WorkspaceIndexStatusText.Contains("预算", StringComparison.Ordinal) ||
                                    WorkspaceIndexStatusText.Contains("截断", StringComparison.Ordinal);
        ReferenceSummaryText = ReferencesIndexIncomplete
            ? $"已找到 {References.Count} 处引用，仍有文件未检查"
            : References.Count == 0 && declarationLocation is null
                ? "未找到符号定义或引用"
                : $"找到 {References.Count} 处引用" + (declarationLocation is null ? "" : "（声明另设跳转入口）");
        StatusBarMessage = ReferenceSummaryText;
        OnPropertyChanged(nameof(SymbolDeclaration));
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 6;
    }

    [RelayCommand]
    public async Task JumpToDeclarationAsync()
    {
        if (SymbolDeclaration is not { } declaration)
        {
            StatusBarMessage = "请先查找引用以确定声明位置";
            return;
        }

        var path = LspClient.FromDocumentUri(declaration.Uri);
        var selection = new NavigationSelection(
            declaration.Range.Start.Line + 1,
            declaration.Range.Start.Character + 1,
            declaration.Range.End.Line + 1,
            declaration.Range.End.Character + 1);
        await NavigateToHistoryLocationAsync(new NavigationLocation(
            path,
            declaration.Range.Start.Line + 1,
            declaration.Range.Start.Character + 1,
            selection));
    }

    public async Task OpenReferenceAsync(ReferenceItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Line <= 0) return;
        var selection = item.EndLine > 0
            ? new NavigationSelection(item.Line, item.Column, item.EndLine, Math.Max(1, item.EndColumn))
            : null;
        await NavigateToHistoryLocationAsync(new NavigationLocation(item.FilePath, item.Line, Math.Max(1, item.Column), selection));
    }

    private static string? ReadReferenceSnippet(string filePath, int zeroBasedLine)
    {
        try
        {
            if (!File.Exists(filePath)) return null;
            var lines = File.ReadLines(filePath).Skip(Math.Max(0, zeroBasedLine)).Take(1).ToList();
            if (lines.Count == 0) return null;
            var text = lines[0].Trim();
            return text.Length <= 120 ? text : text[..120] + "…";
        }
        catch
        {
            return null;
        }
    }

    private static NavigationSelection? CaptureTabSelection(DocumentTabViewModel tab)
        => tab.CaretLine > 0 && tab.CaretColumn > 0
            ? new NavigationSelection(tab.CaretLine, tab.CaretColumn, tab.CaretLine, tab.CaretColumn)
            : null;

    /// <summary>最近一次 ApplyWorkspaceEditSafelyAsync 的结构化结果，供状态展示与测试断言。</summary>
    public WorkspaceEditApplyResult? LastWorkspaceEditResult { get; private set; }

    public async Task<bool> ApplyWorkspaceEditSafelyAsync(LspWorkspaceEdit edit)
    {
        WorkspaceEditApplyResult result;
        try
        {
            var coordinator = new WorkspaceEditCoordinator(new MainViewModelWorkspaceEditBackend(this))
            {
                ConfirmPreviewAsync = ConfirmWorkspaceEditAsync
            };
            result = await coordinator.ApplyAsync(edit);
        }
        catch (Exception ex)
        {
            var affected = edit.EffectiveDocumentChanges
                .Select(change => LspClient.FromDocumentUri(change.Uri))
                .ToList();
            result = WorkspaceEditApplyResult.Rejected(
                $"应用工作区编辑异常：{ex.Message}。已中止，请检查相关文件。",
                affectedFiles: affected);
        }

        LastWorkspaceEditResult = result;
        StatusBarMessage = result.Message;
        return result.Success;
    }

    public async Task<IReadOnlyList<LspCodeAction>> RequestCodeActionsAsync(
        LspRange range,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? only = null)
    {
        var tab = ActiveTab;
        if (tab is not { IsOld8File: true } || !IsLspRequestAvailable)
        {
            return [];
        }

        var diagnostics = tab.Diagnostics
            .Where(diagnostic => Overlaps(diagnostic.Range, range))
            .ToList();
        try
        {
            var requester = CodeActionRequestOverride;
            if (requester is not null)
            {
                return await requester(tab.FilePath, range, diagnostics, only, cancellationToken);
            }

            return await _lspClient.RequestCodeActionsAsync(
                tab.FilePath,
                range,
                diagnostics,
                cancellationToken,
                only);
        }
        catch (OperationCanceledException)
        {
            return [];
        }
        catch (Exception ex)
        {
            StatusBarMessage = $"获取代码操作失败：{ex.Message}";
            return [];
        }
    }

    private static bool Overlaps(LspRange diagnostic, LspRange range)
    {
        static bool Before(LspPosition left, LspPosition right) =>
            left.Line < right.Line || (left.Line == right.Line && left.Character < right.Character);
        static bool IsSinglePoint(LspRange candidate) =>
            candidate.Start.Line == candidate.End.Line && candidate.Start.Character == candidate.End.Character;

        if (IsSinglePoint(range))
        {
            return !Before(range.Start, diagnostic.Start) && !Before(diagnostic.End, range.Start);
        }

        return !Before(diagnostic.End, range.Start) && !Before(range.End, diagnostic.Start);
    }

    public async Task<bool> RenameSymbolAsync(int line, int character, string newName)
    {
        if (ActiveTab is not { IsOld8File: true } || !_lspClient.IsRunning || string.IsNullOrWhiteSpace(newName)) return false;
        var edit = await _lspClient.RequestRenameAsync(ActiveTab.FilePath, line, character, newName.Trim());
        if (edit is null)
        {
            StatusBarMessage = "当前位置不支持重命名";
            return false;
        }

        var ok = await ApplyWorkspaceEditSafelyAsync(edit);
        if (ok) StatusBarMessage = $"已重命名为 {newName}（影响 {edit.AffectedFileCount} 个文件）";
        return ok;
    }

    private DocumentTabViewModel? FindOpenTabByPath(string path)
    {
        var fullPath = path;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch
        {
            // 非法路径按原文比较，交由后端返回目标不存在。
        }

        return OpenTabs.FirstOrDefault(tab =>
            string.Equals(tab.FilePath, fullPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(tab.FilePath, path, StringComparison.OrdinalIgnoreCase));
    }

    private void SetOpenTabText(DocumentTabViewModel tab, string text, bool? restoreDirty)
    {
        var versionBefore = tab.DocumentVersion;
        tab.Document.Text = text;
        if (tab.DocumentVersion == versionBefore)
        {
            // 无界面宿主/非活动标签不会触发编辑器 TextChanged，需要手动同步版本与 LSP。
            OnActiveDocumentTextChanged(tab);
        }
        else
        {
            tab.IsDirty = true;
        }

        if (restoreDirty is { } dirty)
        {
            tab.IsDirty = dirty;
        }

        RefreshLocalDocumentState(tab);
    }

    private sealed class MainViewModelWorkspaceEditBackend(MainViewModel owner) : IWorkspaceEditBackend
    {
        public async Task<WorkspaceEditTargetSnapshot> CaptureAsync(string uri, CancellationToken cancellationToken)
        {
            var path = LspClient.FromDocumentUri(uri);
            var openTab = owner.FindOpenTabByPath(path);
            if (openTab is not null)
            {
                return new WorkspaceEditTargetSnapshot(
                    uri,
                    openTab.FilePath,
                    true,
                    true,
                    openTab.IsReadOnly,
                    openTab.IsDirty,
                    openTab.Document.Text,
                    openTab.DocumentVersion,
                    openTab.CheckExternalModification());
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(path);
            }
            catch
            {
                fullPath = path;
            }

            if (!File.Exists(fullPath))
            {
                return new WorkspaceEditTargetSnapshot(
                    uri,
                    fullPath,
                    false,
                    false,
                    false,
                    false,
                    "",
                    null,
                    false);
            }

            var text = await File.ReadAllTextAsync(fullPath, Encoding.UTF8, cancellationToken);
            var isReadOnly = false;
            try
            {
                isReadOnly = new FileInfo(fullPath).IsReadOnly;
            }
            catch
            {
                isReadOnly = true;
            }

            return new WorkspaceEditTargetSnapshot(
                uri,
                fullPath,
                false,
                true,
                isReadOnly,
                false,
                text,
                null,
                false);
        }

        public Task ApplyOpenDocumentAsync(string uri, string updatedText, CancellationToken cancellationToken)
        {
            var tab = owner.FindOpenTabByPath(LspClient.FromDocumentUri(uri))
                      ?? throw new InvalidOperationException($"目标文档已不在打开的标签中：{uri}");
            owner.SetOpenTabText(tab, updatedText, restoreDirty: null);
            return Task.CompletedTask;
        }

        public Task WriteDiskAsync(string filePath, string updatedText, CancellationToken cancellationToken)
            => AtomicFile.SaveAsync(filePath, updatedText, cancellationToken);

        public Task RestoreOpenDocumentAsync(
            string uri,
            string originalText,
            bool originalIsDirty,
            CancellationToken cancellationToken)
        {
            var tab = owner.FindOpenTabByPath(LspClient.FromDocumentUri(uri))
                      ?? throw new InvalidOperationException($"目标文档已不在打开的标签中：{uri}");
            owner.SetOpenTabText(tab, originalText, originalIsDirty);
            return Task.CompletedTask;
        }

        public Task RestoreDiskAsync(string filePath, string originalText, CancellationToken cancellationToken)
            => AtomicFile.SaveAsync(filePath, originalText, cancellationToken);

        public Task RefreshAsync(string uri, CancellationToken cancellationToken)
        {
            var tab = owner.FindOpenTabByPath(LspClient.FromDocumentUri(uri));
            if (tab is not null)
            {
                tab.CheckExternalModification();
                if (tab.HasExternalConflict)
                {
                    tab.LocalStatusMessage = "检测到外部修改冲突，已中止编辑并刷新状态；草稿保留在缓冲区。";
                }

                if (ReferenceEquals(tab, owner.ActiveTab))
                {
                    owner.RefreshLocalDocumentState(tab);
                }
            }

            return Task.CompletedTask;
        }
    }

} 
