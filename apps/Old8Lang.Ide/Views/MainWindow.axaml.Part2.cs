using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using AvaloniaEdit.TextMate;
using IconPacks.Avalonia.Codicons;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Sessions;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Editor;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;
using TextMateSharp.Grammars;

namespace Old8Lang.Ide.Views;

partial class MainWindow
{
    private void OnUnifiedSearchOpened()
    {
        if (_vm is null) return;
        ResetShortcutSequence();
        CaptureFocusBeforeOverlay();
        HideHover();
        _completionWindow?.Close();
        SearchOverlay.FocusInput(AllowPopupTranslation());
    }

    private void OnUnifiedSearchClosed(bool accepted)
    {
        if (accepted)
        {
            _savedFocusBeforeOverlay = null;
            return;
        }

        RestoreFocusAfterOverlay();
    }

    private void FocusCodeEditor()
    {
        Dispatcher.UIThread.Post(FocusCodeEditorCore, DispatcherPriority.Input);
    }

    private void FocusCodeEditorCore()
    {
        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(CodeEditor.TextArea, NavigationMethod.Unspecified);
    }

    private void OnWindowTunnelTextInput(object? sender, TextInputEventArgs e)
    {
        var imeComposing = IsImeComposingActive();
        // 一旦有字符提交（含 IME 上屏），清除挂起状态，避免 Shift 切换中英文或输入标点误触双 Shift
        _isImeComposing = false;
        _doubleShiftDetector.Reset();
        ResetShortcutSequence();

        if (!imeComposing &&
            e.Text is { Length: 1 } text &&
            _vm?.ActiveTab is { IsReadOnly: false } &&
            CodeEditor.Document is { } document &&
            IsEditorFocused() &&
            EditPairingRules.ShouldSkipClosing(
                document.Text,
                CodeEditor.CaretOffset,
                text[0],
                !CodeEditor.TextArea.Selection.IsEmpty))
        {
            CodeEditor.CaretOffset = Math.Min(document.TextLength, CodeEditor.CaretOffset + 1);
            e.Handled = true;
        }
    }

    private bool IsEditorFocused()
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
        return focused is not null &&
               (focused == CodeEditor || focused.GetSelfAndVisualAncestors().Contains(CodeEditor));
    }

    private void OnWindowTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null) return;

        var isImeKey = e.Key is Key.ImeProcessed or Key.DeadCharProcessed;
        if (isImeKey)
        {
            _isImeComposing = true;
            _lastImeKeyDownAt = DateTimeOffset.UtcNow;
            _completionTimer.Stop();
            _completionCts?.Cancel();
            _completionWindow?.Close();
            _doubleShiftDetector.Reset();
            ResetShortcutSequence();
            return;
        }

        if (!e.Handled &&
            ResolveShortcutFocus() == ShortcutFocusKind.Editor &&
            (e.Key == Key.Apps ||
             (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift)))
        {
            _pendingEditorContextOffset = null;
            HideHover();
            if (_editorContextMenu is { } menu)
            {
                PopulateEditorContextMenu(menu);
                _skipNextEditorContextMenuPopulation = true;
                menu.Open(CodeEditor);
                _skipNextEditorContextMenuPopulation = false;
            }

            e.Handled = true;
            return;
        }

        if (!e.Handled &&
            e.Key == Key.Tab &&
            _snippetPlaceholderSession is { IsActive: true } snippetSession &&
            _completionWindow is null &&
            _vm.ActiveTab is { IsReadOnly: false } &&
            ResolveShortcutFocus() == ShortcutFocusKind.Editor)
        {
            var navigation = snippetSession.Move(
                CodeEditor.CaretOffset,
                backward: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            if (navigation.Handled)
            {
                e.Handled = true;
                if (navigation.SelectionLength > 0)
                {
                    CodeEditor.Select(navigation.SelectionStart, navigation.SelectionLength);
                }
                else
                {
                    CodeEditor.CaretOffset = Math.Clamp(
                        navigation.SelectionStart,
                        0,
                        CodeEditor.Document?.TextLength ?? 0);
                }

                if (navigation.Ended)
                {
                    _snippetPlaceholderSession = null;
                }

                return;
            }
        }

        var isShift = e.Key is Key.LeftShift or Key.RightShift;
        var hasNonShiftModifiers =
            e.KeyModifiers.HasFlag(KeyModifiers.Control) ||
            e.KeyModifiers.HasFlag(KeyModifiers.Meta) ||
            e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        // 真实到达的 Cmd/Ctrl/Alt 组合键说明当前不在 IME 组合拦截中（组合时 mac/Windows 会把按键掩码为 ImeProcessed），
        // 清除粘性的组合标志，避免取消组合后快捷键被长期误拦；同时保留 1 秒时间窗作为兜底。
        if (hasNonShiftModifiers && !isShift)
        {
            _isImeComposing = false;
        }

        var imeComposing = IsImeComposingActive();
        _doubleShiftDetector.OnKeyDown(isShift, hasNonShiftModifiers, imeComposing, DateTimeOffset.UtcNow);

        // 统一快捷键分发：精确修饰键匹配、焦点策略、连续按键与重复按键均在 ShortcutDispatcher 中处理。
        var isRepeat = !_pressedKeys.Add(e.Key);
        var ideKey = ShortcutKeyMapper.MapKey(e.Key);
        if (ideKey != IdeKey.None)
        {
            var ideModifiers = ShortcutKeyMapper.MapModifiers(e.KeyModifiers);

            // macOS 上由原生菜单接管的组合从窗口分发排除，避免与菜单重复触发；菜单走同一命令入口。
            // 小键盘数字不参与排除：若 AppKit 未把 NumPad 匹配为菜单 keyEquivalent，仍由窗口分发承接。
            var isNumPadKey = e.Key is Key.NumPad0 or Key.NumPad1 or Key.NumPad2 or Key.NumPad3 or Key.NumPad4
                or Key.NumPad5 or Key.NumPad6 or Key.NumPad7 or Key.NumPad8 or Key.NumPad9;
            if (OperatingSystem.IsMacOS() &&
                !isNumPadKey &&
                _nativeMenuGestureKeys.Contains(CanonicalShortcutKey(ideKey, ideModifiers)))
            {
                ResetShortcutSequence();
                _doubleShiftDetector.Reset();
                return;
            }

            var dispatchContext = new ShortcutDispatchContext(
                Preset: _vm.ShortcutPreset,
                Platform: ShortcutFormatting.DetectCurrentPlatform(),
                Focus: ResolveShortcutFocus(),
                IsHandled: e.Handled,
                IsImeComposing: imeComposing,
                CommandContext: _vm.BuildCommandContext(),
                Now: DateTimeOffset.UtcNow);
            var keyEvent = new ShortcutKeyEvent(
                ideKey,
                ideModifiers,
                IsRepeat: isRepeat,
                IsImeOrDeadKey: isImeKey);
            var result = _shortcutDispatcher.Dispatch(keyEvent, dispatchContext);
            ApplyShortcutDispatchResult(result, e);
            if (result.Handled)
            {
                _doubleShiftDetector.Reset();
                return;
            }
        }

        // Esc 分层消费：补全/悬停 → 菜单浮层 → 新建项目浮层 → 搜索浮层 → 工具面板焦点返回编辑器
        if (e.Key == Key.Escape && !e.Handled)
        {
            _snippetPlaceholderSession = null;
            if (_vm.NewProject.IsOpen)
            {
                _vm.NewProject.Close();
                e.Handled = true;
                return;
            }

            var action = EscapeLayerResolver.Resolve(BuildEscapeLayerState());
            switch (action)
            {
                case EscapeAction.CloseCompletionOrHover:
                    _completionTimer.Stop();
                    _completionCts?.Cancel();
                    if (_completionWindow is not null)
                    {
                        _completionWindow.Close();
                        _completionWindow = null;
                    }
                    else
                    {
                        HideHover();
                    }

                    e.Handled = true;
                    break;

                case EscapeAction.ClosePopupMenu:
                    // 由菜单/Flyout 自身处理关闭，本次不再向更低层传递
                    break;

                case EscapeAction.CloseSettingsOverlay:
                    _vm.Settings.Close();
                    e.Handled = true;
                    break;

                case EscapeAction.CloseSearchOverlay:
                    _vm.UnifiedSearch.CancelAndClose();
                    e.Handled = true;
                    break;

                case EscapeAction.ReturnFocusToEditor:
                    FocusCodeEditorCore();
                    e.Handled = true;
                    break;
            }
        }

        if (!e.Handled &&
            e.Key is Key.Back or Key.Delete &&
            _vm.ActiveTab is { IsOld8File: true } &&
            ResolveShortcutFocus() == ShortcutFocusKind.Editor)
        {
            if (_completionWindow is not null && !_vm.ActiveTab.IsReadOnly)
            {
                RestartCompletionTimer();
            }

            ScheduleSignatureHelpRefresh();
        }
    }

    private void OnWindowTunnelKeyUp(object? sender, KeyEventArgs e)
    {
        if (_vm is null) return;
        _pressedKeys.Remove(e.Key);
        if (e.Key is Key.ImeProcessed or Key.DeadCharProcessed)
        {
            _isImeComposing = false;
            _doubleShiftDetector.Reset();
            return;
        }

        var isShift = e.Key is Key.LeftShift or Key.RightShift;
        if (_doubleShiftDetector.OnKeyUp(isShift, IsImeComposingActive(), DateTimeOffset.UtcNow))
        {
            if (!_vm.UnifiedSearch.IsOpen)
            {
                _vm.OpenUnifiedSearch();
                e.Handled = true;
            }
        }
    }

    private bool IsImeComposingActive() =>
        _isImeComposing && DateTimeOffset.UtcNow - _lastImeKeyDownAt < TimeSpan.FromSeconds(1);

    private EscapeLayerState BuildEscapeLayerState()
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
        var hasPopupMenu = focused is not null &&
                           focused.GetSelfAndVisualAncestors().Any(v =>
                               v is MenuItem or Popup ||
                               v.GetType().Name.Contains("PopupRoot", StringComparison.Ordinal));
        var inEditor = focused is not null &&
                       (focused == CodeEditor || focused.GetSelfAndVisualAncestors().Contains(CodeEditor));
        var inToolPanel = focused is not null && !inEditor &&
                          (focused.GetSelfAndVisualAncestors().Contains(LeftNavigatorPanel) ||
                           focused.GetSelfAndVisualAncestors().Contains(RightInspectorPanel) ||
                           focused.GetSelfAndVisualAncestors().Contains(BottomDebugAreaPanel));

        return new EscapeLayerState(
            HasCompletionOrHover: _completionWindow is not null || _completionRequestPending ||
                                  _completionTimer.IsEnabled || _hoverPopup is { IsOpen: true },
            HasOpenPopupMenu: hasPopupMenu,
            HasSearchOverlay: _vm?.UnifiedSearch.IsOpen == true,
            IsFocusInToolPanel: inToolPanel,
            IsFocusInEditor: inEditor,
            HasSettingsOverlay: _vm?.Settings.IsOpen == true);
    }

    private void OnLayoutResetRequested() => ApplyWorkspaceLayout();

    private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        HideHover();
        if (!_workspaceLayoutInitialized) return;
        ApplyWorkspaceLayout();
    }

    private void OnWindowGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (!_workspaceLayoutInitialized || _vm is null) return;
        if (_lastLayoutPlan is null) return;
        // 只有焦点在检查器/窗口宽度变化会影响临时折叠判断时才重算
        if (_lastLayoutPlan.ShowRight)
        {
            var prefs = _vm.BuildUiPreferences();
            var plan = LayoutRules.Compute(Bounds.Width, Bounds.Height, prefs, IsRightInspectorFocused());
            if (plan.ShowRight != _lastLayoutPlan.ShowRight || plan.UseToolbarOverflow != _lastLayoutPlan.UseToolbarOverflow)
            {
                ApplyWorkspaceLayout();
            }
        }
    }

    private void ApplyWorkspaceLayout()
    {
        if (_vm is null || MainWorkspaceGrid is null || CenterAreaGrid is null) return;

        var width = Bounds.Width > 0 ? Bounds.Width : Width;
        var height = Bounds.Height > 0 ? Bounds.Height : Height;
        var prefs = _vm.BuildUiPreferences();
        var plan = LayoutRules.Compute(width, height, prefs, IsRightInspectorFocused());
        _lastLayoutPlan = plan;

        TitleToolbar.SetOverflow(plan.UseToolbarOverflow);
        TitleToolbar.SetRightInspectorTemporarilyCollapsed(plan.RightTemporarilyCollapsed);

        var leftColumn = MainWorkspaceGrid.ColumnDefinitions[0];
        var rightColumn = MainWorkspaceGrid.ColumnDefinitions[4];

        LeftNavigatorPanel.IsVisible = plan.ShowLeft;
        LeftSplitter.IsVisible = plan.ShowLeft;
        leftColumn.MinWidth = plan.ShowLeft ? LayoutRules.MinLeftWidth : 0;
        leftColumn.MaxWidth = plan.ShowLeft ? LayoutRules.MaxLeftWidth : double.PositiveInfinity;
        leftColumn.Width = new GridLength(plan.LeftWidth, GridUnitType.Pixel);

        RightInspectorPanel.IsVisible = plan.ShowRight;
        RightSplitter.IsVisible = plan.ShowRight;
        rightColumn.MinWidth = plan.ShowRight ? LayoutRules.MinRightWidth : 0;
        rightColumn.MaxWidth = plan.ShowRight ? LayoutRules.MaxRightWidth : double.PositiveInfinity;
        rightColumn.Width = new GridLength(plan.RightWidth, GridUnitType.Pixel);

        var bottomRow = CenterAreaGrid.RowDefinitions[2];
        var metrics = LayoutRules.GetDensityMetrics(prefs.Density, _vm.UseIslandsLayout);
        var centerHeight = CenterAreaGrid.Bounds.Height > 0
            ? CenterAreaGrid.Bounds.Height
            : Math.Max(0, height - metrics.ToolbarHeight - metrics.StatusBarMinHeight);
        BottomDebugAreaPanel.IsVisible = plan.ShowBottom;
        BottomSplitter.IsVisible = plan.ShowBottom;
        bottomRow.MinHeight = plan.ShowBottom ? LayoutRules.MinBottomHeight : 0;
        bottomRow.MaxHeight = plan.ShowBottom
            ? Math.Max(LayoutRules.MinBottomHeight, centerHeight - LayoutRules.MinEditorHeight)
            : double.PositiveInfinity;
        bottomRow.Height = new GridLength(plan.BottomHeight, GridUnitType.Pixel);

        ExtendClientAreaTitleBarHeightHint = metrics.ToolbarHeight;
    }

    private async void OnCopyTabRelativePathClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        if (sender is MenuItem { DataContext: DocumentTabViewModel tab })
        {
            var rel = _vm.GetRelativePath(tab);
            if (Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(rel);
                _vm.StatusBarMessage = $"已复制相对路径：{rel}";
            }
        }
    }

    private bool IsRightInspectorFocused()
    {
        if (!RightInspectorPanel.IsVisible) return false;
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
        if (focused is null) return false;
        return focused == RightInspectorPanel ||
               focused.GetSelfAndVisualAncestors().Contains(RightInspectorPanel);
    }

    private void OnSplitterDragStarted(object? sender, VectorEventArgs e)
    {
        if (_vm is null || _lastLayoutPlan is not { } plan) return;
        if (ReferenceEquals(sender, LeftSplitter) && plan.ShowLeft)
        {
            leftColumnConstraint(plan, out var min, out var max);
            MainWorkspaceGrid.ColumnDefinitions[0].MinWidth = min;
            MainWorkspaceGrid.ColumnDefinitions[0].MaxWidth = max;
        }
        else if (ReferenceEquals(sender, RightSplitter) && plan.ShowRight)
        {
            rightColumnConstraint(plan, out var min, out var max);
            MainWorkspaceGrid.ColumnDefinitions[4].MinWidth = min;
            MainWorkspaceGrid.ColumnDefinitions[4].MaxWidth = max;
        }
        else if (ReferenceEquals(sender, BottomSplitter) && plan.ShowBottom)
        {
            var centerHeight = CenterAreaGrid.Bounds.Height > 0 ? CenterAreaGrid.Bounds.Height : Bounds.Height;
            CenterAreaGrid.RowDefinitions[2].MinHeight = LayoutRules.MinBottomHeight;
            CenterAreaGrid.RowDefinitions[2].MaxHeight = Math.Max(LayoutRules.MinBottomHeight, centerHeight - LayoutRules.MinEditorHeight);
        }
    }

    private void leftColumnConstraint(WorkspaceLayoutPlan plan, out double min, out double max)
    {
        var right = plan.ShowRight ? MainWorkspaceGrid.ColumnDefinitions[4].ActualWidth : 0;
        var maxByWindow = Bounds.Width
            - (plan.ShowRight ? LayoutRules.SplitterHit + right : 0)
            - LayoutRules.SplitterHit
            - LayoutRules.MinEditorWidth;
        min = LayoutRules.MinLeftWidth;
        max = Math.Max(LayoutRules.MinLeftWidth, Math.Min(LayoutRules.MaxLeftWidth, maxByWindow));
    }

    private void rightColumnConstraint(WorkspaceLayoutPlan plan, out double min, out double max)
    {
        var left = plan.ShowLeft ? MainWorkspaceGrid.ColumnDefinitions[0].ActualWidth : 0;
        var maxByWindow = Bounds.Width
            - (plan.ShowLeft ? LayoutRules.SplitterHit + left : 0)
            - LayoutRules.SplitterHit
            - LayoutRules.MinEditorWidth;
        min = LayoutRules.MinRightWidth;
        max = Math.Max(LayoutRules.MinRightWidth, Math.Min(LayoutRules.MaxRightWidth, maxByWindow));
    }

    private void OnSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            CapturePaneSizeForSplitter(sender);
            ApplyWorkspaceLayout();
        }, DispatcherPriority.Background);
    }

    private void OnSplitterKeyUp(object? sender, KeyEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            CapturePaneSizeForSplitter(sender);
            ApplyWorkspaceLayout();
        }, DispatcherPriority.Background);
    }

    private void CapturePaneSizeForSplitter(object? splitter)
    {
        if (_vm is null || _lastLayoutPlan is not { } plan) return;
        if (ReferenceEquals(splitter, LeftSplitter) && plan.ShowLeft)
        {
            var width = MainWorkspaceGrid.ColumnDefinitions[0].ActualWidth;
            if (width > 0) _vm.LeftPaneWidth = LayoutRules.ClampLeftWidth(width);
        }
        else if (ReferenceEquals(splitter, RightSplitter) && plan.ShowRight)
        {
            var width = MainWorkspaceGrid.ColumnDefinitions[4].ActualWidth;
            if (width > 0) _vm.RightPaneWidth = LayoutRules.ClampRightWidth(width);
        }
        else if (ReferenceEquals(splitter, BottomSplitter) && plan.ShowBottom)
        {
            var height = CenterAreaGrid.RowDefinitions[2].ActualHeight;
            if (height > 0) _vm.BottomPaneHeight = LayoutRules.ClampBottomHeight(height);
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is Border or Grid or StackPanel or TextBlock)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Border or Grid)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
    }

    private void BindActiveDocument(DocumentTabViewModel? tab)
    {
        HideHover();
        CancelSignatureHelp();
        if (_snippetPlaceholderDocument is not null)
        {
            _snippetPlaceholderDocument.Changed -= OnSnippetPlaceholderDocumentChanged;
        }

        _snippetPlaceholderDocument = null;
        _snippetPlaceholderSession = null;
        _completionCts?.Cancel();
        _completionWasIncomplete = false;
        _completionTimer.Stop();
        _completionWindow?.Close();
        _completionWindow = null;

        _suppressTextChanged = true;
        try
        {
            if (tab is null)
            {
                CodeEditor.Document = new TextDocument();
                CodeEditor.IsReadOnly = true;
            }
            else
            {
                CodeEditor.Document = tab.Document;
                CodeEditor.IsReadOnly = tab.IsReadOnly;
            }
        }
        finally
        {
            _suppressTextChanged = false;
        }

        ApplyDocumentLanguage(tab);
        ResetFoldingManagerForDocument();
        _snippetPlaceholderDocument = CodeEditor.Document;
        if (_snippetPlaceholderDocument is not null)
        {
            _snippetPlaceholderDocument.Changed += OnSnippetPlaceholderDocumentChanged;
        }

        if (_vm is not null)
        {
            ApplyEditorSettings(_vm.CurrentSettings);
        }

        RefreshEditorDecorations();
    }

} 
