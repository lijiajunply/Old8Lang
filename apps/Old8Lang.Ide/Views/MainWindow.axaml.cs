using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.TextMate;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Editor;
using Old8Lang.Ide.Services;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Ide.Views.Shell;
using TextMateSharp.Grammars;

namespace Old8Lang.Ide.Views;

public partial class MainWindow : Window
{
    private readonly EditorOverlayRenderer _overlayRenderer = new();
    private readonly IdeModalService _modalService;
    internal IdeModalService ModalService => _modalService;
    private readonly InlineHintElementGenerator _inlineHintGenerator = new();
    private readonly IReadOnlyList<Old8Snippet> _snippets = Old8SnippetLoader.LoadSnippets();
    private readonly IdeMargin _ideMargin = new();
    private readonly EnvLineColorizer _envColorizer = new();
    private readonly SemanticTokenColorizer _semanticTokenColorizer = new();
    private readonly DispatcherTimer _decorationRefreshTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private FoldingManager? _foldingManager;
    private IReadOnlyList<LspDocumentLink> _documentLinks = [];
    private string _foldingSignature = "";
    private readonly DispatcherTimer _completionTimer = new() { Interval = TimeSpan.FromMilliseconds(70) };
    private readonly CompletionHistoryPreference _completionHistory = new();
    private readonly DispatcherTimer _signatureRefreshTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private TextMate.Installation? _textMateInstallation;
    private CompletionWindow? _completionWindow;
    private CancellationTokenSource? _completionCts;
    private bool _completionRequestPending;
    private long _completionRequestId;
    private bool _completionWasIncomplete;
    private SnippetPlaceholderSession? _snippetPlaceholderSession;
    private TextDocument? _snippetPlaceholderDocument;
    private readonly ContextMenu? _editorContextMenu;
    private int? _pendingEditorContextOffset;
    private CancellationTokenSource? _editorContextCodeActionsCts;
    private readonly CodeActionMenuRequestGate _editorContextCodeActionGate = new();
    private CancellationTokenSource? _signatureCts;
    private long _signatureRequestId;
    private CancellationTokenSource? _hoverCts;
    private CancellationTokenSource? _hoverCloseCts;
    private Popup? _hoverPopup;
    private Control? _hoverPopupContent;
    private LspRange? _activeHoverRange;
    private bool _suppressTextChanged;
    private MainViewModel? _vm;
    private readonly IdePanelInteractionCoordinator _panelInteractions = new();
    private int _hoverLine = -1;
    private int _hoverColumn = -1;
    private WorkspaceLayoutPlan? _lastLayoutPlan;
    private bool _workspaceLayoutInitialized;
    private bool _suppressEditorContextMenu;
    private bool _skipNextEditorContextMenuPopulation;
    private readonly DoubleShiftDetector _doubleShiftDetector = new();
    private readonly ShortcutDispatcher _shortcutDispatcher;
    private readonly DispatcherTimer _shortcutSequenceTimer = new();
    private readonly HashSet<Key> _pressedKeys = new();
    private readonly HashSet<string> _nativeMenuGestureKeys = new(StringComparer.Ordinal);
    private NativeMenu? _nativeMenuRoot;
    private DateTimeOffset _lastImeKeyDownAt;
    private bool _isImeComposing;
    private FocusSnapshot? _savedFocusBeforeOverlay;
    private FileTreeNode? _contextMenuTargetNode;

    private sealed record FocusSnapshot(
        IInputElement? FocusedElement,
        DocumentTabViewModel? ActiveTab,
        int CaretOffset,
        int SelectionAnchor,
        int SelectionActive,
        bool HasSelection);

    private sealed record FormattingViewSnapshot(
        DocumentTabViewModel Tab,
        TextDocument Document,
        int Anchor,
        int Active,
        bool HasSelection,
        int CaretLine,
        int CaretColumn);

    private sealed record CodeActionChoice(LspCodeAction? Action, string? Header = null)
    {
        public bool IsHeader => Action is null;
        public bool IsExecutable => Action?.IsExecutable == true;

        public string DisplayTitle => Header ?? (Action!.IsDisabled
            ? $"{Action.Title}（不可用）"
            : Action.Edit is null
                ? $"{Action.Title}（无可应用编辑）"
                : Action.Title);

        public string UnavailableReason => Action is null
            ? ""
            : Action.DisabledReason
              ?? (Action.Edit is null ? "该操作没有可应用的编辑，当前客户端未注册对应的命令执行入口。" : "");
    }

    private FormattingViewSnapshot? _formattingViewSnapshot;

    public MainWindow()
    {
        InitializeComponent();
        _modalService = new IdeModalService(this, ModalOverlayHost);
        WelcomeTab.OpenFileRequested += OnOpenFileClicked;
        WelcomeTab.OpenFolderRequested += OnOpenFolderClicked;

        _shortcutDispatcher = new ShortcutDispatcher(ShortcutBindingTable.Default, ResolveShortcutTitle);
        _shortcutSequenceTimer.Interval = TimeSpan.FromMilliseconds(_shortcutDispatcher.SequenceTimeoutMs);
        _shortcutSequenceTimer.Tick += OnShortcutSequenceTimerTick;

        TitleToolbar.SetTrafficLightSpacerWidth(OperatingSystem.IsMacOS() ? 76 : 8);
        TitleToolbar.OpenFileRequested += OnOpenFileClicked;
        TitleToolbar.OpenFolderRequested += OnOpenFolderClicked;
        TitleToolbar.TitleBarDragRequested += OnTitleBarPointerPressed;
        TitleToolbar.TitleBarDoubleTapRequested += OnTitleBarDoubleTapped;

        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        SizeChanged += OnWindowSizeChanged;
        AddHandler(GotFocusEvent, OnWindowGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnWindowTunnelKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyUpEvent, OnWindowTunnelKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(TextInputEvent, OnWindowTunnelTextInput, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => ResetShortcutSequence(), RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += (_, _) =>
        {
            _doubleShiftDetector.OnFocusLost();
            ResetShortcutSequence();
            _pressedKeys.Clear();
            _isImeComposing = false;
            _completionTimer.Stop();
            _completionCts?.Cancel();
            _completionWindow?.Close();
            HideHover();
        };
        foreach (var splitter in new[] { LeftSplitter, RightSplitter, BottomSplitter })
        {
            splitter.AddHandler(Thumb.DragStartedEvent, OnSplitterDragStarted);
            splitter.AddHandler(Thumb.DragCompletedEvent, OnSplitterDragCompleted);
        }

        OpenTabsListBox.AddHandler(PointerPressedEvent, OnTabBarPointerPressed, RoutingStrategies.Tunnel);
        ProjectFileTree.AddHandler(PointerPressedEvent, OnFileTreePointerPressed, RoutingStrategies.Tunnel);

        CodeEditor.TextArea.TextView.BackgroundRenderers.Add(_overlayRenderer);
        CodeEditor.TextArea.TextView.ElementGenerators.Add(_inlineHintGenerator);
        CodeEditor.TextArea.LeftMargins.Insert(0, _ideMargin);
        CodeEditor.TextArea.AddHandler(
            InputElement.PointerPressedEvent,
            OnEditorPointerPressedTunnel,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        CodeEditor.TextArea.AddHandler(
            InputElement.PointerMovedEvent,
            OnEditorPointerMovedTunnel,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        CodeEditor.TextArea.AddHandler(
            InputElement.PointerExitedEvent,
            OnEditorPointerExitedTunnel,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        CodeEditor.TextChanged += OnEditorTextChanged;
        CodeEditor.TextArea.TextEntered += OnEditorTextEntered;
        CodeEditor.TextArea.Caret.PositionChanged += OnCaretPositionChanged;
        CodeEditor.TextArea.TextView.ScrollOffsetChanged += OnEditorScrollOffsetChanged;
        CodeEditor.TextArea.TextView.PointerMoved += OnEditorPointerMoved;
        CodeEditor.TextArea.TextView.PointerExited += OnEditorPointerExited;
        CodeEditor.TextArea.TextView.PointerPressed += (_, _) => HideHover();
        _completionTimer.Tick += OnCompletionTimerTick;
        _signatureRefreshTimer.Tick += OnSignatureRefreshTimerTick;
        _decorationRefreshTimer.Tick += OnDecorationRefreshTimerTick;
        CodeEditor.TextArea.TextView.LineTransformers.Add(_semanticTokenColorizer);
        CodeEditor.TextArea.TextView.PointerPressed += OnEditorPointerPressed;
        ConfigureMargin();
        _editorContextMenu = new ContextMenu();
        _editorContextMenu.Opening += OnEditorContextMenuOpening;
        _editorContextMenu.Closed += (_, _) =>
        {
            _pendingEditorContextOffset = null;
            _editorContextCodeActionsCts?.Cancel();
            _editorContextCodeActionsCts = null;
            _editorContextCodeActionGate.Invalidate();
        };
        CodeEditor.ContextMenu = _editorContextMenu;

        Deactivated += (_, _) => _vm?.MaskSensitiveForms();

        InstallTextMate();
    }

    private void OnOpenProfilerReportTabRequested(string entryPath, string modeLabel)
    {
        if (_vm is null) return;
        var tabPath = $"[profiler]::{entryPath}::{modeLabel}";
        var existing = _vm.OpenTabs.FirstOrDefault(t => string.Equals(t.FilePath, tabPath, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (existing.CustomTabContent is ProfilerReportTabView existingView)
            {
                existingView.SyncCharts();
            }

            _vm.ActiveTab = existing;
            return;
        }

        var view = new ProfilerReportTabView { DataContext = _vm.Profiler };
        view.NavigateToSourceRequested += async (file, line) =>
        {
            if (_vm is not null && File.Exists(file))
            {
                await _vm.JumpToSourceAsync(file, line);
            }
        };
        view.SyncCharts();

        var tab = new DocumentTabViewModel(
            tabPath,
            "",
            isReadOnly: true,
            tabKind: DocumentTabKind.ProfilerReport,
            customTitle: $"分析: {Path.GetFileName(entryPath)} ({modeLabel})")
        {
            CustomTabContent = view
        };
        _vm.OpenTabs.Add(tab);
        _vm.ActiveTab = tab;
    }

    private void OnOpenRefactorPreviewTabRequested(Core.Lsp.RefactorPlan plan)
    {
        if (_vm is null) return;
        var tabPath = $"[refactor]::{plan.PlanId}";
        var view = new RefactorPreviewTabView();
        view.LoadPlan(plan);

        var tab = new DocumentTabViewModel(
            tabPath,
            "",
            isReadOnly: true,
            tabKind: DocumentTabKind.RefactorPreview,
            customTitle: $"重构预览: {plan.Title}")
        {
            CustomTabContent = view
        };

        view.CancelRequested += () => _vm?.CloseTabCommand.Execute(tab);
        view.ApplyRequested += (_, selectedEditIds) =>
        {
            _modalService.Notify("重构预览", $"已确认应用 {selectedEditIds.Count} 处重构编辑。");
            _vm?.CloseTabCommand.Execute(tab);
        };

        _vm.OpenTabs.Add(tab);
        _vm.ActiveTab = tab;
    }

    private void OnStripeNavFilesClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        _vm?.ToggleLeftNavTab(0);
    }

    private void OnStripeNavOutlineClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        _vm?.ToggleLeftNavTab(1);
    }

    private void OnStripeNavSearchClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        _vm?.ToggleLeftNavTab(2);
    }

    private void OnStripeNavDebugConfigClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        _vm?.ToggleLeftNavTab(3);
    }

    private void OnStripeNavDebugClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        _vm.ShowDebugWorkbenchPanel();
    }

    private void OnDismissExceptionCardClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is not null)
        {
            _vm.Debug.ExceptionSummary = "";
        }
    }

    private void OnStripeRightAstClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        if (_vm.IsRightInspectorVisible && _vm.RightTabIndex == 0)
        {
            _vm.IsRightInspectorVisible = false;
            return;
        }

        _vm.RightTabIndex = 0;
        _vm.IsRightInspectorVisible = true;
    }

    private void OnStripeRightVmClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        if (_vm.IsRightInspectorVisible && _vm.RightTabIndex == 1)
        {
            _vm.IsRightInspectorVisible = false;
            return;
        }

        _vm.RightTabIndex = 1;
        _vm.IsRightInspectorVisible = true;
    }

    private void OnStripeRightIlClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        if (_vm.IsRightInspectorVisible && _vm.RightTabIndex == 2)
        {
            _vm.IsRightInspectorVisible = false;
            return;
        }

        _vm.RightTabIndex = 2;
        _vm.IsRightInspectorVisible = true;
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        ApplyTextMateTheme();
        if (_vm is { HighContrastEnabled: true })
        {
            Services.IdeAppearance.ApplyHighContrast(Application.Current, true, ActualThemeVariant);
        }

        if (_vm is not null)
        {
            _ideMargin.IsHighContrast = _vm.HighContrastEnabled;
        }

        _ideMargin.InvalidateVisual();
    }

    private void InstallTextMate()
    {
        var theme = GetCurrentTextMateTheme();
        var options = new Old8LangTextMateOptions(theme);
        _textMateInstallation = CodeEditor.InstallTextMate(options);
        _textMateInstallation.SetGrammar(Old8LangTextMateOptions.Old8LangScopeName);
    }

    private void ApplyTextMateTheme()
    {
        if (_textMateInstallation is null) return;
        var theme = GetCurrentTextMateTheme();
        var options = new Old8LangTextMateOptions(theme);
        _textMateInstallation.SetTheme(options.GetDefaultTheme());
    }

    private ThemeName GetCurrentTextMateTheme()
    {
        var variant = ActualThemeVariant ?? Application.Current?.ActualThemeVariant;
        return variant == ThemeVariant.Light ? ThemeName.LightPlus : ThemeName.DarkPlus;
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        _vm = vm;
        vm.PropertyChanged += OnViewModelPropertyChanged;
        vm.NavigateToLocationRequested += OnNavigateToLocation;
        vm.OpenProfilerReportTabRequested += OnOpenProfilerReportTabRequested;
        vm.OpenRefactorPreviewTabRequested += OnOpenRefactorPreviewTabRequested;
        vm.NavigationRestoreRequested += OnNavigationRestore;
        vm.ChooseNavigationLocationAsync = ChooseNavigationLocationAsync;
        vm.EditorDecorationsChanged += RefreshEditorDecorations;
        vm.ConfirmSaveAndRunAsync = ConfirmSaveAndRunAsync;
        vm.ConfirmSaveDirtyFilesAsync = ConfirmSaveDirtyFilesAsync;
        vm.ConfirmWorkspaceEditAsync = ConfirmWorkspaceEditAsync;
        vm.ChooseDebugBackendForIlAsync = ChooseDebugBackendForIlAsync;
        vm.LayoutResetRequested += OnLayoutResetRequested;
        vm.FocusEditorRequested += FocusCodeEditor;
        vm.OpenFileDialogRequested += () => OnOpenFileClicked(this, new RoutedEventArgs());
        vm.OpenFolderDialogRequested += () => OnOpenFolderClicked(this, new RoutedEventArgs());
        vm.SaveAsDialogRequested += () => OnSaveAsClicked(this, new RoutedEventArgs());
        vm.ToggleCommentRequested += ToggleLineComment;
        vm.CommentLinesRequested += CommentSelectedLines;
        vm.UncommentLinesRequested += UncommentSelectedLines;
        vm.CompleteRequested += OnCompleteRequested;
        vm.RunSelectionInSessionRequested += OnRunSelectionInSessionRequested;
        vm.RenameSymbolRequested += OnRenameSymbolRequested;
        vm.ChangeSignatureImpactRequested += OnChangeSignatureImpactRequested;
        vm.ContextActionsRequested += OnContextActionsRequested;
        vm.FormattingStarted += OnFormattingStarted;
        vm.FormattingApplied += OnFormattingApplied;
        vm.FindRequested += ShowFindPanel;
        vm.ReplaceRequested += ShowReplacePanel;
        vm.GoToLineRequested += OnGoToLineRequested;
        vm.ShortcutPresetChanged += OnShortcutPresetChanged;
        vm.UnifiedSearch.Opened += OnUnifiedSearchOpened;
        vm.UnifiedSearch.Closed += OnUnifiedSearchClosed;
        vm.Settings.Opened += OnSettingsOverlayOpened;
        vm.Settings.Closed += OnSettingsOverlayClosed;
        vm.Settings.CompletionHistoryClearRequested += OnCompletionHistoryClearRequested;
        vm.NewProject.Opened += OnNewProjectOverlayOpened;
        vm.NewProject.Closed += OnNewProjectOverlayClosed;
        vm.NewProject.BrowseParentDirectoryRequested += OnBrowseNewProjectParentDirectoryRequested;
        vm.SettingsApplied += OnSettingsApplied;
        _doubleShiftDetector.IsEnabled = vm.DoubleShiftSearchEnabled;
        _doubleShiftDetector.Threshold = TimeSpan.FromMilliseconds(vm.DoubleShiftWindowMs);
        ResetShortcutSequence();

        await vm.InitializeAsync();
        Services.IdeAppearance.Apply(
            Application.Current,
            vm.ThemePreference,
            vm.DensityPreference,
            vm.HighContrastEnabled,
            vm.MotionPreference,
            this,
            vm.UseIslandsLayout,
            vm.EnableWindowTransparency);
        ApplyEditorSettings(vm.CurrentSettings);
        RebuildNativeMenu();
        _workspaceLayoutInitialized = true;
        ApplyWorkspaceLayout();
    }

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        ResetShortcutSequence();
        _pressedKeys.Clear();
        _isImeComposing = false;
        HideHover();
        _completionTimer.Stop();
        _completionCts?.Cancel();
        if (_vm is not null)
        {
            await _vm.DisposeAsync();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;
        if (e.PropertyName == nameof(MainViewModel.ActiveTab))
        {
            ResetShortcutSequence();
            BindActiveDocument(_vm.ActiveTab);
        }
        else if (e.PropertyName is nameof(MainViewModel.IsLeftSidebarVisible)
                 or nameof(MainViewModel.IsRightInspectorVisible)
                 or nameof(MainViewModel.IsBottomDebugAreaVisible)
                 or nameof(MainViewModel.DensityPreference)
                 or nameof(MainViewModel.UseIslandsLayout))
        {
            ApplyWorkspaceLayout();
        }
        else if (e.PropertyName is nameof(MainViewModel.DoubleShiftSearchEnabled)
                 or nameof(MainViewModel.DoubleShiftWindowMs))
        {
            _doubleShiftDetector.IsEnabled = _vm.DoubleShiftSearchEnabled;
            _doubleShiftDetector.Threshold = TimeSpan.FromMilliseconds(_vm.DoubleShiftWindowMs);
        }
        else if (e.PropertyName is nameof(MainViewModel.HighContrastEnabled)
                 or nameof(MainViewModel.MotionPreference)
                 or nameof(MainViewModel.ThemePreference)
                 or nameof(MainViewModel.EnableWindowTransparency))
        {
            Services.IdeAppearance.Apply(
                Application.Current,
                _vm.ThemePreference,
                _vm.DensityPreference,
                _vm.HighContrastEnabled,
                _vm.MotionPreference,
                this,
                _vm.UseIslandsLayout,
                _vm.EnableWindowTransparency);
            _ideMargin.IsHighContrast = _vm.HighContrastEnabled;
            _ideMargin.InvalidateVisual();
        }
    }

    private void OnSettingsApplied(IdeSettings settings)
    {
        _doubleShiftDetector.IsEnabled = settings.Navigation.DoubleShiftSearchEnabled;
        _doubleShiftDetector.Threshold = TimeSpan.FromMilliseconds(settings.Navigation.DoubleShiftWindowMs);
        Services.IdeAppearance.Apply(
            Application.Current,
            settings.Appearance.Theme,
            settings.Appearance.Density,
            settings.Appearance.HighContrast,
            settings.Appearance.Motion,
            this,
            settings.Appearance.UseIslandsLayout,
            settings.Appearance.EnableWindowTransparency);
        ApplyEditorSettings(settings);
        if (_workspaceLayoutInitialized)
        {
            ApplyWorkspaceLayout();
        }
    }

    private void ApplyEditorSettings(IdeSettings settings)
    {
        var editor = settings.Editor;
        CodeEditor.FontSize = editor.FontSize;
        if (!string.IsNullOrWhiteSpace(editor.FontFamily))
        {
            CodeEditor.FontFamily = new FontFamily(editor.FontFamily);
        }
        else if (Application.Current?.TryFindResource("Typography.CodeFontFamily", ActualThemeVariant, out var res) == true &&
                 res is FontFamily defaultFont)
        {
            CodeEditor.FontFamily = defaultFont;
        }

        CodeEditor.WordWrap = editor.WordWrap;
        CodeEditor.ShowLineNumbers = editor.ShowLineNumbers;
        CodeEditor.Options.IndentationSize = editor.TabSize;
        CodeEditor.Options.ConvertTabsToSpaces = editor.ConvertTabsToSpaces;
        CodeEditor.Options.ShowSpaces = editor.ShowWhitespace;
        CodeEditor.Options.ShowTabs = editor.ShowWhitespace;
        _ideMargin.IsHighContrast = settings.Appearance.HighContrast;
        _ideMargin.InvalidateVisual();
        _completionHistory.SetEnabled(editor.CompletionHistory);
    }

    private bool AllowPopupTranslation()
    {
        if (_vm is null) return true;
        var reduced = MotionRules.ResolveReducedMotion(_vm.MotionPreference, Services.IdeAppearance.SystemAccessibility.ReduceMotion);
        return MotionRules.GetMetrics(reduced).AllowPopupTranslation;
    }

    private void OnSettingsOverlayOpened()
    {
        if (_vm is null) return;
        ResetShortcutSequence();
        CaptureFocusBeforeOverlay();
        HideHover();
        _completionWindow?.Close();
        SettingsOverlay.FocusSearchInput(AllowPopupTranslation());
    }

    private void OnSettingsOverlayClosed()
    {
        RestoreFocusAfterOverlay();
    }

    private void OnCompletionHistoryClearRequested()
    {
        _completionHistory.Clear();
        if (_vm is not null)
        {
            _vm.StatusBarMessage = "已清除本会话的补全接受历史";
        }
    }

    private void OnNewProjectOverlayOpened()
    {
        if (_vm is null) return;
        ResetShortcutSequence();
        CaptureFocusBeforeOverlay();
        HideHover();
        _completionWindow?.Close();
        NewProjectOverlay.FocusNameInput(AllowPopupTranslation());
    }

    private void OnNewProjectOverlayClosed()
    {
        RestoreFocusAfterOverlay();
    }

    private async void OnBrowseNewProjectParentDirectoryRequested()
    {
        if (_vm is null) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择项目存放目录",
            AllowMultiple = false
        });
        var folder = folders.FirstOrDefault();
        var path = folder?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            _vm.NewProject.SetParentDirectory(path);
        }
    }

    private void CaptureFocusBeforeOverlay()
    {
        if (_vm is null) return;
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        var (anchor, active, hasSelection) = CaptureSelection();
        _savedFocusBeforeOverlay = new FocusSnapshot(
            FocusedElement: focused,
            ActiveTab: _vm.ActiveTab,
            CaretOffset: CodeEditor.CaretOffset,
            SelectionAnchor: anchor,
            SelectionActive: active,
            HasSelection: hasSelection);
    }

    /// <summary>
    /// 捕获选区时保留方向：SimpleSelection 的 StartPosition 是锚点、EndPosition 是活动端（光标端）。
    /// 空选区不能读取 StartPosition/EndPosition（为 (0,0)），直接用光标偏移。
    /// </summary>
    private (int Anchor, int Active, bool HasSelection) CaptureSelection()
    {
        if (CodeEditor.Document is not { } document)
        {
            return (CodeEditor.CaretOffset, CodeEditor.CaretOffset, false);
        }

        var selection = CodeEditor.TextArea.Selection;
        if (selection.IsEmpty)
        {
            var caret = ClampDocumentOffset(document, CodeEditor.CaretOffset);
            return (caret, caret, false);
        }

        var anchor = ClampDocumentOffset(document, document.GetOffset(selection.StartPosition.Location));
        var active = ClampDocumentOffset(document, document.GetOffset(selection.EndPosition.Location));
        return (anchor, active, true);
    }

    private void RestoreSelection(int anchor, int active, bool hasSelection)
    {
        if (CodeEditor.Document is not { } document) return;
        var newAnchor = ClampDocumentOffset(document, anchor);
        var newActive = ClampDocumentOffset(document, active);
        if (!hasSelection || newAnchor == newActive)
        {
            CodeEditor.TextArea.ClearSelection();
            CodeEditor.TextArea.Caret.Offset = newActive;
            return;
        }

        // Selection.Create 不排序：传入 (锚点, 活动端) 保留选区方向；光标放到活动端，避免异步选区校验清空选区。
        CodeEditor.TextArea.Selection = Selection.Create(CodeEditor.TextArea, newAnchor, newActive);
        CodeEditor.TextArea.Caret.Offset = newActive;
    }

    private void RestoreFocusAfterOverlay()
    {
        var snapshot = _savedFocusBeforeOverlay;
        _savedFocusBeforeOverlay = null;
        if (snapshot is null || _vm is null) return;

        Dispatcher.UIThread.Post(() =>
        {
            if (snapshot.ActiveTab is not null && _vm.OpenTabs.Contains(snapshot.ActiveTab))
            {
                _vm.ActiveTab = snapshot.ActiveTab;
            }

            if (CodeEditor.Document is { } doc)
            {
                var max = doc.TextLength;
                CodeEditor.CaretOffset = Math.Clamp(snapshot.CaretOffset, 0, max);
                RestoreSelection(snapshot.SelectionAnchor, snapshot.SelectionActive, snapshot.HasSelection);
            }

            if (snapshot.FocusedElement is Control { IsVisible: true, IsEffectivelyEnabled: true } control)
            {
                TopLevel.GetTopLevel(this)?.FocusManager?.Focus(control);
            }
            else
            {
                FocusCodeEditorCore();
            }
        }, DispatcherPriority.Input);
    }

}
