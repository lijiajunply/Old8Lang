using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Editor;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Views;

partial class MainWindow
{
    private void ApplyDocumentLanguage(DocumentTabViewModel? tab)
    {
        _textMateInstallation?.SetGrammar(tab?.Kind switch
        {
            IdeDocumentKind.Old8Source => Old8LangTextMateOptions.Old8LangScopeName,
            IdeDocumentKind.Json or IdeDocumentKind.ProjectConfig => "source.json",
            _ => null
        });

        var transformers = CodeEditor.TextArea.TextView.LineTransformers;
        var attached = transformers.Contains(_envColorizer);
        if (tab is { IsEnvFile: true })
        {
            _envColorizer.IsOld8EnvFormat = DocumentClassifier.IsOld8EnvFileName(Path.GetFileName(tab.FilePath));
            if (!attached)
            {
                transformers.Add(_envColorizer);
            }
        }
        else if (attached)
        {
            transformers.Remove(_envColorizer);
        }

        CodeEditor.TextArea.TextView.Redraw();
    }

    private void RefreshEditorDecorations()
    {
        if (_vm is null || _vm.ActiveTab is not { } tab || CodeEditor.Document is not { } document)
        {
            _overlayRenderer.Diagnostics = [];
            _overlayRenderer.BreakpointLines = [];
            _overlayRenderer.DebugStoppedLine = null;
            _overlayRenderer.Highlights = [];
            _inlineHintGenerator.Hints = [];
            _documentLinks = [];
            _semanticTokenColorizer.Enabled = false;
            _semanticTokenColorizer.Tokens = [];
            UpdateFoldings([]);
        }
        else
        {
            var settings = _vm.CurrentSettings.Editor;
            var caps = _vm.LspCapabilities;
            var snapshot = _vm.GetDecorationsForFile(tab.FilePath);
            if (snapshot is not null && !snapshot.Matches(tab.FilePath, tab.DocumentVersion))
            {
                snapshot = null;
            }

            _overlayRenderer.Diagnostics = [.. tab.Diagnostics];
            _overlayRenderer.BreakpointLines = [.. _vm.Debug.Breakpoints
                .Where(b => b.Enabled && string.Equals(b.FilePath, tab.FilePath, StringComparison.OrdinalIgnoreCase))
                .Select(b => b.Line)];

            _overlayRenderer.DebugStoppedLine =
                _vm.Debug.IsPaused &&
                _vm.Debug.SelectedFrame is { } frame &&
                string.Equals(frame.SourcePath, tab.FilePath, StringComparison.OrdinalIgnoreCase)
                    ? frame.Line
                    : null;
            _overlayRenderer.IsViewingHistoryFrame = _vm.Debug.IsViewingHistoryFrame;
            if (_vm.Profiler.IsEditorHeatmapEnabled && _vm.Profiler.CurrentReport is { CallTree: { Count: > 0 } callTree })
            {
                var totalMs = Math.Max(0.0001, callTree.Sum(n => n.SelfTimeMs));
                var heat = new Dictionary<int, double>();
                foreach (var node in callTree)
                {
                    if (node.Line > 0 && string.Equals(node.SourceFile, tab.FilePath, StringComparison.OrdinalIgnoreCase))
                    {
                        var r = node.SelfTimeMs / totalMs;
                        heat[node.Line] = heat.TryGetValue(node.Line, out var prev) ? Math.Max(prev, r) : r;
                    }
                }

                _overlayRenderer.ProfilerLineHeatRatios = heat;
            }
            else
            {
                _overlayRenderer.ProfilerLineHeatRatios = new Dictionary<int, double>();
            }
            _overlayRenderer.Highlights = snapshot is not null && settings.DocumentHighlights && caps.DocumentHighlights
                ? snapshot.Highlights
                : [];

            var entries = new List<InlayLabelEntry>();
            if (snapshot is not null && settings.ParameterHints || snapshot is not null && settings.InferredTypeHints)
            {
                foreach (var hint in snapshot.InlayHints)
                {
                    if (hint.Kind == 1 && !settings.ParameterHints) continue;
                    if (hint.Kind != 1 && !settings.InferredTypeHints) continue;
                    entries.Add(new InlayLabelEntry(
                        OffsetOfPosition(document, hint.Position),
                        hint.Label,
                        false,
                        hint.Kind == 1 ? 10 : 5));
                }
            }

            if (_vm.Debug.IsPaused)
            {
                entries.AddRange(_vm.GetDebugInlineHintsForFile(tab.FilePath)
                    .Select(hint => new InlayLabelEntry(hint.Offset, hint.Label, true, 100)));
            }

            _inlineHintGenerator.Hints = InlayHintComposer.Compose(entries, document.TextLength);

            var semanticEnabled = snapshot is not null && settings.SemanticTokens && caps.SemanticTokens;
            _semanticTokenColorizer.Enabled = semanticEnabled;
            _semanticTokenColorizer.HighContrast = _vm.HighContrastEnabled;
            _semanticTokenColorizer.Tokens = semanticEnabled ? snapshot!.SemanticTokens : [];

            _documentLinks = snapshot is not null && settings.DocumentLinks && caps.DocumentLinks
                ? snapshot.Links
                : [];

            UpdateFoldings(snapshot is not null && settings.Folding && caps.FoldingRanges
                ? snapshot.FoldingRanges
                : []);
        }

        CodeEditor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        CodeEditor.TextArea.TextView.Redraw();
        _ideMargin.InvalidateVisual();
    }

    private static int OffsetOfPosition(TextDocument document, LspPosition position)
    {
        if (document.LineCount <= 0) return 0;
        var lineNumber = Math.Clamp(position.Line + 1, 1, document.LineCount);
        var line = document.GetLineByNumber(lineNumber);
        return Math.Clamp(line.Offset + Math.Max(0, position.Character), line.Offset, line.EndOffset);
    }

    /// <summary>
    /// 折叠边栏必须始终存在且宽度固定：折叠区为空时只清空折叠段，不能卸载 FoldingManager，
    /// 否则边栏宽度消失会让整段代码在打字时左右跳动。
    /// </summary>
    private void UpdateFoldings(IReadOnlyList<LspFoldingRange> ranges)
    {
        var document = CodeEditor.Document;
        if (document is null)
        {
            return;
        }

        _foldingManager ??= FoldingManager.Install(CodeEditor.TextArea);
        var signature = string.Join(";", ranges.Select(r => $"{r.StartLine}:{r.EndLine}"));
        if (signature == _foldingSignature) return;
        _foldingSignature = signature;

        var foldings = new List<NewFolding>();
        foreach (var range in ranges)
        {
            var startLine = Math.Clamp(range.StartLine + 1, 1, document.LineCount);
            var endLine = Math.Clamp(range.EndLine + 1, 1, document.LineCount);
            if (endLine <= startLine) continue;
            var start = document.GetLineByNumber(startLine).Offset;
            var end = document.GetLineByNumber(endLine).EndOffset;
            if (end > start)
            {
                foldings.Add(new NewFolding(start, end) { Name = $"… {endLine - startLine + 1} 行" });
            }
        }

        _foldingManager.UpdateFoldings(foldings, -1);
    }

    private void ResetFoldingManagerForDocument()
    {
        if (_foldingManager is not null)
        {
            FoldingManager.Uninstall(_foldingManager);
            _foldingManager = null;
        }

        _foldingSignature = "";
        // 立即为当前文档重新安装，保证折叠边栏在切页后仍保持固定宽度。
        _foldingManager = FoldingManager.Install(CodeEditor.TextArea);
    }

    private void OnEditorPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        HideHover();
        if (_vm?.ActiveTab is null || CodeEditor.Document is not { } document) return;
        var textView = CodeEditor.TextArea.TextView;
        var position = textView.GetPosition(e.GetPosition(textView) + textView.ScrollOffset);
        if (position is null) return;
        var pointerOffset = OffsetOfPosition(
            document,
            new LspPosition(position.Value.Line - 1, position.Value.Column - 1));
        if (pointerOffset < 0) return;

        if (e.GetCurrentPoint(textView).Properties.IsRightButtonPressed)
        {
            var (anchor, active, hasSelection) = CaptureSelection();
            var target = EditorContextSelectionResolver.ResolveRightClick(
                pointerOffset,
                anchor,
                active,
                hasSelection,
                document.TextLength);
            RestoreSelection(target.Anchor, target.Active, target.HasSelection);
            _pendingEditorContextOffset = pointerOffset;
            return;
        }

        _pendingEditorContextOffset = null;

        if (_documentLinks.Count == 0) return;
        var modifiers = e.KeyModifiers;
        if (!modifiers.HasFlag(KeyModifiers.Control) && !modifiers.HasFlag(KeyModifiers.Meta)) return;
        foreach (var link in _documentLinks)
        {
            if (string.IsNullOrWhiteSpace(link.Target)) continue;
            var start = OffsetOfPosition(document, link.Range.Start);
            var end = OffsetOfPosition(document, link.Range.End);
            if (pointerOffset < start || pointerOffset > Math.Max(start, end)) continue;
            e.Handled = true;
            _ = OpenDocumentLinkAsync(link.Target);
            return;
        }
    }

    private void OnEditorContextMenuOpening(object? sender, CancelEventArgs e)
    {
        if (sender is not ContextMenu menu || _vm?.ActiveTab is null || CodeEditor.Document is null)
        {
            _pendingEditorContextOffset = null;
            e.Cancel = true;
            return;
        }

        if (_suppressEditorContextMenu)
        {
            _suppressEditorContextMenu = false;
            _pendingEditorContextOffset = null;
            e.Cancel = true;
            return;
        }

        if (_skipNextEditorContextMenuPopulation && ReferenceEquals(menu, _editorContextMenu))
        {
            _skipNextEditorContextMenuPopulation = false;
            return;
        }

        PopulateEditorContextMenu(menu);
    }

    private void PopulateEditorContextMenu(ContextMenu menu)
    {
        if (_vm?.ActiveTab is not { } tab || CodeEditor.Document is not { } document)
        {
            return;
        }

        _ideMargin.CloseMenus();
        ResetShortcutSequence();
        HideHover();
        _completionTimer.Stop();
        _completionCts?.Cancel();
        _editorContextCodeActionsCts?.Cancel();
        _editorContextCodeActionsCts = null;
        _editorContextCodeActionGate.Invalidate();
        if (_completionWindow is not null)
        {
            _completionWindow.Close();
            _completionWindow = null;
        }

        menu.Items.Clear();
        var documentVersion = document.Version;
        var targetOffset = _pendingEditorContextOffset ??
                           ClampDocumentOffset(CodeEditor.Document, CodeEditor.CaretOffset);
        _pendingEditorContextOffset = null;
        var hasSymbolTarget = EditorContextSymbolTarget.TryGetIdentifierRange(
            CodeEditor.Document.Text,
            targetOffset,
            out _,
            out _);
        var (_, _, hasSelection) = CaptureSelection();
        var runAvailability = tab.IsOld8File
            ? new EditorContextRunAvailability(hasSelection, File.Exists(tab.FilePath))
            : null;
        var native = new EditorNativeEditAvailability(
            CodeEditor.CanUndo,
            CodeEditor.CanRedo,
            CodeEditor.CanCut,
            CodeEditor.CanCopy,
            CodeEditor.CanPaste,
            CodeEditor.CanDelete,
            CodeEditor.CanSelectAll);
        var groups = EditorContextMenuModel.Build(
            _vm.CommandRegistry,
            _vm.BuildCommandContext(),
            native,
            includeSourceCommands: tab.IsOld8File,
            hasSymbolTarget: hasSymbolTarget,
            runAvailability: runAvailability);
        foreach (var group in groups)
        {
            if (menu.Items.Count > 0)
            {
                menu.Items.Add(new Separator());
            }

            foreach (var item in group.Items)
            {
                var header = item.CanExecute || string.IsNullOrWhiteSpace(item.DisabledReason)
                    ? item.Header
                    : $"{item.Header}（{item.DisabledReason}）";
                var menuItem = new MenuItem
                {
                    Header = header,
                    IsEnabled = item.CanExecute
                };
                ApplyEditorContextMenuShortcut(menuItem, item.ShortcutHint);
                var command = item;
                menuItem.Click += async (_, _) =>
                    await ExecuteEditorContextMenuCommandAsync(
                        command,
                        targetOffset,
                        document,
                        documentVersion);
                menu.Items.Add(menuItem);
            }
        }

        if (tab.IsOld8File)
        {
            if (menu.Items.Count > 0)
            {
                menu.Items.Add(new Separator());
            }

            var codeActionsItem = new MenuItem { Header = "代码操作" };
            SetEditorContextCodeActionsState(codeActionsItem, "正在获取代码操作…");
            menu.Items.Add(codeActionsItem);
            var cts = new CancellationTokenSource();
            _editorContextCodeActionsCts = cts;
            var generation = _editorContextCodeActionGate.Begin();
            var range = CaptureLspSelectionRange();
            // 首帧先显示菜单，再异步取代码操作，避免语言服务序列化影响本地打开延迟。
            Dispatcher.UIThread.Post(() =>
            {
                if (cts.IsCancellationRequested || !_editorContextCodeActionGate.IsCurrent(generation))
                {
                    return;
                }

                _ = LoadEditorContextCodeActionsAsync(
                    codeActionsItem,
                    menu,
                    _vm,
                    tab,
                    document,
                    documentVersion,
                    tab.DocumentVersion,
                    range,
                    generation,
                    cts.Token);
            }, DispatcherPriority.Background);
        }
    }

    private static void SetEditorContextCodeActionsState(MenuItem codeActionsItem, string message)
    {
        codeActionsItem.Items.Clear();
        codeActionsItem.Items.Add(new MenuItem { Header = message, IsEnabled = false });
    }

    private bool IsEditorContextCodeActionRequestCurrent(
        long generation,
        CancellationToken token,
        MainViewModel vm,
        ContextMenu menu,
        DocumentTabViewModel tab,
        TextDocument document,
        object documentVersion,
        int tabVersion)
    {
        return !token.IsCancellationRequested &&
               _editorContextCodeActionGate.IsCurrent(generation) &&
               ReferenceEquals(_vm, vm) &&
               ReferenceEquals(_editorContextMenu, menu) &&
               ReferenceEquals(CodeEditor.Document, document) &&
               ReferenceEquals(_vm?.ActiveTab, tab) &&
               tab.DocumentVersion == tabVersion &&
               Equals(document.Version, documentVersion);
    }

    private async Task LoadEditorContextCodeActionsAsync(
        MenuItem codeActionsItem,
        ContextMenu menu,
        MainViewModel vm,
        DocumentTabViewModel tab,
        TextDocument document,
        object documentVersion,
        int tabVersion,
        LspRange range,
        long generation,
        CancellationToken token)
    {
        if (!vm.IsLspRequestAvailable)
        {
            if (IsEditorContextCodeActionRequestCurrent(
                    generation, token, vm, menu, tab, document, documentVersion, tabVersion))
            {
                SetEditorContextCodeActionsState(
                    codeActionsItem,
                    CodeActionMenuBuilder.DescribeEmptyState(lspAvailable: false, stillChecking: false));
            }

            return;
        }

        var actions = await vm.RequestCodeActionsAsync(range, token);
        if (!IsEditorContextCodeActionRequestCurrent(
                generation, token, vm, menu, tab, document, documentVersion, tabVersion))
        {
            return;
        }

        if (actions.Count == 0)
        {
            SetEditorContextCodeActionsState(
                codeActionsItem,
                CodeActionMenuBuilder.DescribeEmptyState(
                    lspAvailable: true,
                    stillChecking: vm.IsLspStillChecking));
            return;
        }

        codeActionsItem.Items.Clear();
        foreach (var group in CodeActionMenuBuilder.Group(actions))
        {
            if (codeActionsItem.Items.Count > 0)
            {
                codeActionsItem.Items.Add(new Separator());
            }

            codeActionsItem.Items.Add(new MenuItem { Header = group.Title, IsEnabled = false });
            foreach (var action in group.Actions)
            {
                var executable = action.IsExecutable;
                var reason = action.DisabledReason ??
                             (action.Edit is null
                                 ? "该操作没有可应用的编辑，当前客户端未注册对应的命令执行入口。"
                                 : null);
                var header = action.IsDisabled
                    ? $"{action.Title}（不可用）"
                    : action.Edit is null
                        ? $"{action.Title}（无可应用编辑）"
                        : action.Title;
                var actionItem = new MenuItem
                {
                    Header = header,
                    IsEnabled = executable
                };
                if (!executable && !string.IsNullOrWhiteSpace(reason))
                {
                    ToolTip.SetTip(actionItem, reason);
                }

                var chosen = action;
                actionItem.Click += async (_, _) =>
                    await ApplyEditorContextCodeActionAsync(
                        chosen,
                        vm,
                        tab,
                        document,
                        documentVersion,
                        tabVersion,
                        range);
                codeActionsItem.Items.Add(actionItem);
            }
        }
    }

    private async Task ApplyEditorContextCodeActionAsync(
        LspCodeAction action,
        MainViewModel vm,
        DocumentTabViewModel tab,
        TextDocument document,
        object documentVersion,
        int tabVersion,
        LspRange range)
    {
        if (!ReferenceEquals(_vm, vm) ||
            !ReferenceEquals(vm.ActiveTab, tab) ||
            !ReferenceEquals(CodeEditor.Document, document) ||
            tab.DocumentVersion != tabVersion ||
            !Equals(document.Version, documentVersion))
        {
            vm.StatusBarMessage = "文档已变化，已取消应用代码操作。";
            return;
        }

        if (!RangesEqual(CaptureLspSelectionRange(), range))
        {
            vm.StatusBarMessage = "选区已变化，已取消应用代码操作。";
            return;
        }

        if (action.IsDisabled)
        {
            vm.StatusBarMessage = $"代码操作「{action.Title}」不可用：{action.DisabledReason}";
            return;
        }

        if (action.Edit is null)
        {
            vm.StatusBarMessage = $"代码操作「{action.Title}」没有可应用的编辑或已注册的命令执行入口。";
            return;
        }

        await vm.ApplyWorkspaceEditSafelyAsync(action.Edit);
    }

} 
