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

public partial class MainWindow : Window
{
    private static readonly IBrush HoverBackground = new SolidColorBrush(Color.Parse("#F01E1E22"));
    private static readonly IBrush HoverForeground = new SolidColorBrush(Color.Parse("#FFE6E6EA"));
    private static readonly IBrush HoverBorder = new SolidColorBrush(Color.Parse("#FF3C3C42"));

    private readonly EditorOverlayRenderer _overlayRenderer = new();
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
    private ContextMenu? _editorContextMenu;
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
        HierarchyTree.AddHandler(TreeViewItem.ExpandedEvent, OnHierarchyNodeExpanded);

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
                TopLevel.GetTopLevel(this)?.FocusManager?.Focus(control, NavigationMethod.Unspecified);
            }
            else
            {
                FocusCodeEditorCore();
            }
        }, DispatcherPriority.Input);
    }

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

            _overlayRenderer.Diagnostics = tab.Diagnostics.ToArray();
            _overlayRenderer.BreakpointLines = _vm.Debug.Breakpoints
                .Where(b => b.Enabled && string.Equals(b.FilePath, tab.FilePath, StringComparison.OrdinalIgnoreCase))
                .Select(b => b.Line)
                .ToHashSet();

            _overlayRenderer.DebugStoppedLine =
                _vm.Debug.IsPaused &&
                _vm.Debug.SelectedFrame is { } frame &&
                string.Equals(frame.SourcePath, tab.FilePath, StringComparison.OrdinalIgnoreCase)
                    ? frame.Line
                    : null;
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

        CodeEditor.TextArea.TextView.InvalidateLayer(AvaloniaEdit.Rendering.KnownLayer.Selection);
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

    private static readonly Dictionary<string, KeyGesture?> ShortcutGestureCache = new(StringComparer.Ordinal);

    private static void ApplyEditorContextMenuShortcut(MenuItem menuItem, string? hint)
    {
        if (string.IsNullOrWhiteSpace(hint))
        {
            return;
        }

        if (!ShortcutGestureCache.TryGetValue(hint, out var gesture))
        {
            try
            {
                gesture = KeyGesture.Parse(hint);
            }
            catch (Exception)
            {
                gesture = null;
            }

            ShortcutGestureCache[hint] = gesture;
        }

        if (gesture is not null)
        {
            menuItem.InputGesture = gesture;
        }
        else
        {
            menuItem.Header = $"{menuItem.Header}    {hint}";
        }
    }

    private async Task ExecuteEditorContextMenuCommandAsync(
        EditorContextMenuItem item,
        int targetOffset,
        TextDocument contextDocument,
        object contextVersion)
    {
        if (item.Command is EditorContextMenuCommand.GoToDefinition
                or EditorContextMenuCommand.FindReferences
                or EditorContextMenuCommand.RenameSymbol
                or EditorContextMenuCommand.ShowQuickDocumentation
                or EditorContextMenuCommand.RunSelectionInSession
                or EditorContextMenuCommand.RunCurrentFile
                or EditorContextMenuCommand.DebugCurrentFile &&
            (!ReferenceEquals(CodeEditor.Document, contextDocument) ||
             !Equals(contextDocument.Version, contextVersion)))
        {
            if (_vm is not null)
            {
                _vm.StatusBarMessage = "文档已变化，请重新打开右键菜单。";
            }

            return;
        }

        switch (item.Command)
        {
            case EditorContextMenuCommand.Undo:
                CodeEditor.Undo();
                break;
            case EditorContextMenuCommand.Redo:
                CodeEditor.Redo();
                break;
            case EditorContextMenuCommand.Cut:
                CodeEditor.Cut();
                break;
            case EditorContextMenuCommand.Copy:
                CodeEditor.Copy();
                break;
            case EditorContextMenuCommand.Paste:
                CodeEditor.Paste();
                break;
            case EditorContextMenuCommand.Delete:
                CodeEditor.Delete();
                break;
            case EditorContextMenuCommand.SelectAll:
                CodeEditor.SelectAll();
                break;
            case EditorContextMenuCommand.RunRegisteredCommand:
                if (_vm is not null && !string.IsNullOrWhiteSpace(item.CommandId))
                {
                    await _vm.ExecuteCommandAsync(item.CommandId);
                }

                break;
            case EditorContextMenuCommand.GoToDefinition:
            case EditorContextMenuCommand.FindReferences:
            case EditorContextMenuCommand.RenameSymbol:
                if (_vm?.ActiveTab is not { IsOld8File: true } tab ||
                    !ReferenceEquals(contextDocument, tab.Document))
                {
                    break;
                }

                var offset = ClampDocumentOffset(contextDocument, targetOffset);
                var location = contextDocument.GetLocation(offset);
                if (item.Command == EditorContextMenuCommand.GoToDefinition)
                {
                    await _vm.GoToDefinitionAsync(Math.Max(0, location.Line - 1), Math.Max(0, location.Column - 1));
                }
                else if (item.Command == EditorContextMenuCommand.FindReferences)
                {
                    await _vm.FindReferencesAsync(Math.Max(0, location.Line - 1), Math.Max(0, location.Column - 1));
                }
                else
                {
                    await RenameSymbolAtOffsetAsync(offset);
                }

                break;
            case EditorContextMenuCommand.ShowQuickDocumentation:
                await ShowQuickDocumentationAtOffsetAsync(targetOffset, contextDocument, contextVersion);
                break;
            case EditorContextMenuCommand.RunSelectionInSession:
                if (_vm?.ActiveTab is not { IsOld8File: true, IsFormMode: false } runTab ||
                    !ReferenceEquals(runTab.Document, contextDocument) ||
                    CodeEditor.TextArea.Selection.IsEmpty)
                {
                    break;
                }

                FocusCodeEditorCore();
                _vm.RunSelectionInSession();
                return;
            case EditorContextMenuCommand.RunCurrentFile:
                if (_vm?.ActiveTab is not { IsOld8File: true, IsFormMode: false } fileRunTab ||
                    !ReferenceEquals(fileRunTab.Document, contextDocument) ||
                    !File.Exists(fileRunTab.FilePath))
                {
                    break;
                }

                FocusCodeEditorCore();
                await _vm.RunFileAsync(fileRunTab.FilePath);
                return;
            case EditorContextMenuCommand.DebugCurrentFile:
                if (_vm?.ActiveTab is not { IsOld8File: true, IsFormMode: false } fileDebugTab ||
                    !ReferenceEquals(fileDebugTab.Document, contextDocument) ||
                    !File.Exists(fileDebugTab.FilePath))
                {
                    break;
                }

                FocusCodeEditorCore();
                await _vm.DebugFileAsync(fileDebugTab.FilePath);
                return;
        }

        FocusCodeEditorCore();
    }

    private async Task ShowQuickDocumentationAtOffsetAsync(
        int targetOffset,
        TextDocument contextDocument,
        object contextVersion)
    {
        if (_vm?.ActiveTab is not { IsOld8File: true } tab ||
            !ReferenceEquals(CodeEditor.Document, contextDocument) ||
            !Equals(contextDocument.Version, contextVersion))
        {
            return;
        }

        var offset = ClampDocumentOffset(contextDocument, targetOffset);
        var location = contextDocument.GetLocation(offset);
        var hover = await _vm.RequestHoverAsync(
            Math.Max(0, location.Line - 1),
            Math.Max(0, location.Column - 1));
        if (_vm.ActiveTab != tab ||
            !ReferenceEquals(CodeEditor.Document, contextDocument) ||
            !Equals(contextDocument.Version, contextVersion))
        {
            return;
        }

        if (hover is null || string.IsNullOrWhiteSpace(hover.MarkdownContent))
        {
            _vm.StatusBarMessage = "当前位置没有可用的快速文档";
            return;
        }

        _hoverLine = location.Line;
        _hoverColumn = location.Column;
        var lineText = location.Line >= 1 && location.Line <= contextDocument.LineCount
            ? contextDocument.GetText(contextDocument.GetLineByNumber(location.Line))
            : null;
        _activeHoverRange = EditorHoverHelper.ResolveEffectiveRange(
            hover.Range,
            lineText,
            location.Line - 1,
            location.Column - 1);
        ShowHoverPopup(hover.MarkdownContent, location.Line, location.Column);
    }

    private async Task OpenDocumentLinkAsync(string target)
    {
        try
        {
            if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                if (_vm is not null && File.Exists(uri.LocalPath))
                {
                    await _vm.OpenFileAsync(uri.LocalPath);
                    return;
                }
            }

            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            if (_vm is not null) _vm.StatusBarMessage = $"无法打开链接：{ex.Message}";
        }
    }

    private void ScheduleDecorationRefresh()
    {
        if (_vm?.ActiveTab is not { IsOld8File: true } || !_vm.LspCapabilities.HasAny) return;
        _decorationRefreshTimer.Stop();
        _decorationRefreshTimer.Start();
    }

    private void OnDecorationRefreshTimerTick(object? sender, EventArgs e)
    {
        _decorationRefreshTimer.Stop();
        if (_vm?.ActiveTab is not { IsOld8File: true } tab) return;
        var range = GetVisibleRange();
        _ = _vm.RefreshDocumentDecorationsAsync(tab, range);
    }

    private VisibleRange? GetVisibleRange()
    {
        if (CodeEditor.Document is not { } document) return null;
        var textView = CodeEditor.TextArea.TextView;
        if (!textView.VisualLinesValid || textView.VisualLines.Count == 0) return null;
        var first = textView.VisualLines[0].FirstDocumentLine.LineNumber - 1;
        var last = textView.VisualLines[^1].LastDocumentLine.LineNumber - 1;
        return LspVisibleRange.FromViewport(first, last, document.LineCount);
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        HideHover();
        if (_suppressTextChanged || _vm?.ActiveTab is null) return;
        _vm.OnActiveDocumentTextChanged(_vm.ActiveTab);
    }

    private void OnSnippetPlaceholderDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        if (_snippetPlaceholderSession is null ||
            !ReferenceEquals(sender, _snippetPlaceholderDocument))
        {
            return;
        }

        if (!_snippetPlaceholderSession.OnDocumentChanged(
                e.Offset,
                e.RemovalLength,
                e.InsertionLength))
        {
            _snippetPlaceholderSession = null;
        }
    }

    private void BeginSnippetPlaceholderSession(SnippetExpander.Result expansion, int offset)
    {
        _snippetPlaceholderSession = SnippetPlaceholderSession.FromExpansion(
            expansion,
            offset,
            offset + expansion.CaretOffset);
        if (_snippetPlaceholderSession is not null &&
            _snippetPlaceholderSession.TryGetCurrentRange(out var start, out var length))
        {
            CodeEditor.Select(start, length);
        }
    }

    private async void OnEditorTextEntered(object? sender, TextInputEventArgs e)
    {
        if (_vm?.ActiveTab is null || string.IsNullOrEmpty(e.Text)) return;

        // 自动闭合的右符号已在光标后时，输入同字符只越过它，不再插入第二个。
        var skipAutoClose = false;
        if (e.Text.Length == 1 &&
            EditPairingRules.IsClosingCharacter(e.Text[0]) &&
            CodeEditor.Document is { } pairedDocument &&
            CodeEditor.CaretOffset > 0 &&
            CodeEditor.CaretOffset < pairedDocument.TextLength &&
            pairedDocument.GetCharAt(CodeEditor.CaretOffset) == e.Text[0] &&
            pairedDocument.GetCharAt(CodeEditor.CaretOffset - 1) == e.Text[0])
        {
            pairedDocument.Remove(CodeEditor.CaretOffset, 1);
            skipAutoClose = true;
        }

        // 自动闭合括号与引号 (E01)
        var closing = !skipAutoClose && e.Text.Length == 1
            ? EditPairingRules.GetAutoClosingCharacter(e.Text[0])
            : null;
        if (closing is not null)
        {
            var offset = CodeEditor.CaretOffset;
            CodeEditor.Document.Insert(offset, closing.Value.ToString());
            CodeEditor.CaretOffset = offset;
        }

        if (e.Text is "(" or "," or ")" && _vm.ActiveTab.IsOld8File)
        {
            var loc = CodeEditor.Document.GetLocation(CodeEditor.CaretOffset);
            if (e.Text is "(" or ",")
            {
                _ = _vm.UpdateHoverAsync(loc.Line - 1, loc.Column - 1);
            }

            await UpdateSignatureHelpAsync(loc.Line - 1, loc.Column - 1);
            return;
        }

        if (_vm.ActiveTab.IsJson)
        {
            if (!_vm.ActiveTab.IsReadOnly &&
                (e.Text == "\"" || (e.Text.Length == 1 && (char.IsLetterOrDigit(e.Text[0]) || e.Text[0] is '_' or '-'))))
            {
                RestartCompletionTimer();
            }

            return;
        }

        if (!_vm.ActiveTab.IsOld8File || _vm.ActiveTab.IsReadOnly) return;

        if (e.Text == ".")
        {
            if (_snippetPlaceholderSession is { IsActive: true })
            {
                return;
            }

            if (CodeEditor.Document is { } document &&
                (Old8EditContext.IsDecimalPoint(document.Text, CodeEditor.CaretOffset) ||
                 Old8EditContext.IsInCommentOrString(document.Text, CodeEditor.CaretOffset)))
            {
                return;
            }

            _completionTimer.Stop();
            await ShowCompletionAsync(includeSnippets: false, triggerKind: 2, triggerCharacter: ".");
            return;
        }

        if (e.Text.All(Old8EditContext.IsIdentifierPart))
        {
            RestartCompletionTimer();
        }
    }

    private void RestartCompletionTimer()
    {
        if (_snippetPlaceholderSession is { IsActive: true })
        {
            return;
        }

        _completionTimer.Stop();
        _completionTimer.Start();
    }

    private async Task UpdateSignatureHelpAsync(int line, int character)
    {
        if (_vm?.ActiveTab is not { IsOld8File: true } tab || CodeEditor.Document is not { } document)
        {
            return;
        }

        _signatureRefreshTimer.Stop();
        _signatureCts?.Cancel();
        var cts = new CancellationTokenSource();
        _signatureCts = cts;
        var requestId = ++_signatureRequestId;
        var tabVersion = tab.DocumentVersion;
        var documentVersion = document.Version;
        try
        {
            var result = await _vm.RequestSignatureHelpAsync(line, character, cts.Token);
            if (cts.IsCancellationRequested ||
                requestId != _signatureRequestId ||
                _vm.ActiveTab != tab ||
                tab.DocumentVersion != tabVersion ||
                !ReferenceEquals(CodeEditor.Document, document) ||
                !Equals(document.Version, documentVersion))
            {
                return;
            }

            _vm.ApplySignatureHelp(result);
            UpdateSignatureBarPlacement();
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_signatureCts, cts))
            {
                _signatureCts = null;
            }
        }
    }

    private void CancelSignatureHelp()
    {
        _signatureRefreshTimer.Stop();
        _signatureCts?.Cancel();
        _signatureCts = null;
        _signatureRequestId++;
        if (_vm is not null)
        {
            _vm.ClearSignatureHelp();
        }
    }

    private void ScheduleSignatureHelpRefresh()
    {
        _signatureRefreshTimer.Stop();
        _signatureRefreshTimer.Start();
    }

    private async void OnSignatureRefreshTimerTick(object? sender, EventArgs e)
    {
        _signatureRefreshTimer.Stop();
        if (_vm?.ActiveTab is not { IsOld8File: true } || CodeEditor.Document is null)
        {
            return;
        }

        var caret = CodeEditor.TextArea.Caret.Location;
        await UpdateSignatureHelpAsync(Math.Max(0, caret.Line - 1), Math.Max(0, caret.Column - 1));
    }

    private async void OnCompletionTimerTick(object? sender, EventArgs e)
    {
        _completionTimer.Stop();
        if (_snippetPlaceholderSession is { IsActive: true }) return;
        if (_vm?.ActiveTab is not { IsReadOnly: false } tab) return;
        if (CodeEditor.Document is not { } document) return;

        if (tab.IsJson)
        {
            if (_completionWindow is not null) return;
            var (_, jsonPrefix) = GetJsonPropertyPrefix(document.Text, CodeEditor.CaretOffset);
            if (jsonPrefix.Length > 0)
            {
                ShowJsonCompletion();
            }

            return;
        }

        if (!tab.IsOld8File) return;
        if (Old8EditContext.IsInCommentOrString(document.Text, CodeEditor.CaretOffset))
        {
            return;
        }

        var prefix = Old8EditContext.GetIdentifierPrefix(document.Text, CodeEditor.CaretOffset);
        if (prefix.Text.Length == 0)
        {
            if (_completionWindow is not null)
            {
                if (Old8EditContext.IsAfterMemberAccessDot(document.Text, CodeEditor.CaretOffset))
                {
                    await ShowCompletionAsync(includeSnippets: false, triggerKind: 1);
                }
                else
                {
                    // 退格删空普通标识符前缀后不再保留上一轮候选，避免旧列表继续吸附或闪回。
                    _completionWindow.Close();
                    _completionWindow = null;
                }
            }

            return;
        }

        await ShowCompletionAsync(includeSnippets: false, triggerKind: 1);
    }

    /// <summary>
    /// 项目 JSON 的本地补全：按当前所在对象层级给出字段，值位置给出布尔/空值与常见枚举；
    /// 普通 JSON 只提示结构符号，不猜业务字段。字符串值内部只给引号包裹的枚举，接受后吞掉自动闭合的引号。
    /// </summary>
    private void ShowJsonCompletion()
    {
        if (_vm?.ActiveTab is not { IsJson: true } tab) return;
        if (CodeEditor.Document is not { } document) return;

        var text = document.Text;
        var caret = CodeEditor.CaretOffset;
        var (start, _) = GetJsonPropertyPrefix(text, caret);
        IReadOnlyList<JsonCompletionCandidate> candidates;
        var startOffset = start;
        var quotedKey = false;
        var trailingRemoval = 0;

        if (IsInsideJsonString(text, caret))
        {
            var openingQuote = FindJsonStringOpeningQuote(text, start);
            if (openingQuote < 0) return;

            if (IsJsonStringValue(text, openingQuote))
            {
                candidates = JsonCompletionProvider.GetStringValueCandidates(text, openingQuote, tab.IsProjectConfig);
                startOffset = openingQuote;
                // 候选自带引号，接受后要吞掉当前字符串剩余部分（含自动闭合的引号）。
                trailingRemoval = JsonCompletionProvider.GetTrailingStringRemovalLength(text, caret);
            }
            else
            {
                // 字段名内部：从开引号处按属性位置取候选，只保留属性。
                quotedKey = true;
                candidates = JsonCompletionProvider.GetCandidates(text, openingQuote, tab.IsProjectConfig)
                    .Where(c => c.IsProperty)
                    .ToArray();
                // 属性候选自带闭引号（main":），同样要吞掉自动闭合或光标后残留的闭引号。
                trailingRemoval = JsonCompletionProvider.GetTrailingStringRemovalLength(text, caret);
            }
        }
        else
        {
            candidates = JsonCompletionProvider.GetCandidates(text, caret, tab.IsProjectConfig);
        }

        if (candidates.Count == 0)
        {
            _completionWindow?.Close();
            _completionWindow = null;
            return;
        }

        HideHover();
        _completionWindow?.Close();
        var window = new CompletionWindow(CodeEditor.TextArea)
        {
            StartOffset = startOffset
        };
        ConfigureCompletionWindowGlass(window);

        foreach (var candidate in candidates)
        {
            var insertText = quotedKey ? candidate.InsertText.TrimStart('"') : candidate.InsertText;
            window.CompletionList.CompletionData.Add(
                new Old8CompletionData(candidate.Label, insertText, candidate.Detail, trailingRemoval: trailingRemoval));
        }

        _completionWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_completionWindow, window))
            {
                _completionWindow = null;
            }
        };
        window.Show();
    }

    /// <summary>为补全浮层的 PopupRoot 启用原生毛玻璃透明层级（若系统或设置允许透明）。</summary>
    private static void ConfigureCompletionWindowGlass(CompletionWindow window)
    {
        window.Opened += (_, _) =>
        {
            if (TopLevel.GetTopLevel(window.CompletionList) is PopupRoot popupRoot)
            {
                popupRoot.Background = Brushes.Transparent;
                popupRoot.TransparencyLevelHint =
                [
                    WindowTransparencyLevel.AcrylicBlur,
                    WindowTransparencyLevel.Blur,
                    WindowTransparencyLevel.Transparent
                ];
            }
        };
    }

    /// <summary>从字符串内容起点向左找到未转义的开引号；找不到返回 -1。</summary>
    private static int FindJsonStringOpeningQuote(string text, int contentStart)
    {
        var lineStart = text.LastIndexOf('\n', Math.Max(0, contentStart - 1)) + 1;
        for (var i = contentStart - 1; i >= lineStart; i--)
        {
            if (text[i] == '"' && (i == 0 || text[i - 1] != '\\'))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>开引号前一个非空白字符是冒号时，该字符串是对象值而不是字段名。</summary>
    private static bool IsJsonStringValue(string text, int openingQuote)
    {
        for (var i = openingQuote - 1; i >= 0; i--)
        {
            if (char.IsWhiteSpace(text[i])) continue;
            return text[i] == ':';
        }

        return false;
    }

    private static (int StartOffset, string Text) GetJsonPropertyPrefix(string text, int offset)
    {
        var end = Math.Clamp(offset, 0, text.Length);
        var start = end;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] is '_' or '-' or '$'))
        {
            start--;
        }

        return (start, text[start..end]);
    }

    private static bool IsInsideJsonString(string text, int offset)
    {
        var lineStart = text.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        var quotes = 0;
        for (var i = lineStart; i < offset; i++)
        {
            if (text[i] == '"' && (i == 0 || text[i - 1] != '\\'))
            {
                quotes++;
            }
        }

        return quotes % 2 == 1;
    }

    private async Task ShowCompletionAsync(bool includeSnippets, int triggerKind = 1, string? triggerCharacter = null)
    {
        ResetShortcutSequence();
        if (_vm?.ActiveTab is not { IsReadOnly: false } tab) return;
        if (tab.IsJson)
        {
            ShowJsonCompletion();
            return;
        }

        if (!tab.IsOld8File) return;
        if (CodeEditor.Document is not { } document) return;
        if (Old8EditContext.IsInCommentOrString(document.Text, CodeEditor.CaretOffset)) return;

        HideHover();
        var caretOffset = CodeEditor.CaretOffset;
        var location = document.GetLocation(caretOffset);
        var version = document.Version;
        var prefix = Old8EditContext.GetIdentifierPrefix(document.Text, caretOffset);
        var memberAccess = Old8EditContext.IsAfterMemberAccessDot(document.Text, caretOffset);

        if (_completionWindow is { } staleWindow &&
            !ReferenceEquals(staleWindow.TextArea.Document, document))
        {
            _completionWindow = null;
            staleWindow.Close();
        }

        _completionCts?.Cancel();
        var cts = new CancellationTokenSource();
        _completionCts = cts;
        var requestId = ++_completionRequestId;
        _completionRequestPending = true;
        var requestTriggerKind = triggerKind == 1 &&
                                 !includeSnippets &&
                                 _completionWasIncomplete &&
                                 _completionWindow is not null
            ? 3
            : triggerKind;

        CompletionRequestOutcome completion;
        try
        {
            completion = await _vm.RequestCompletionOutcomeAsync(
                location.Line - 1,
                location.Column - 1,
                requestTriggerKind,
                triggerCharacter,
                cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (ReferenceEquals(_completionCts, cts)) _completionRequestPending = false;
        }

        if (cts.IsCancellationRequested || requestId != _completionRequestId ||
            CodeEditor.Document != document || document.Version != version ||
            CodeEditor.CaretOffset != caretOffset)
        {
            return;
        }

        if (completion.Status != CompletionRequestStatus.Success)
        {
            _completionWasIncomplete = false;
            if (completion.Status == CompletionRequestStatus.Canceled)
            {
                return;
            }

            _completionWindow?.Close();
            var failureMessage = CompletionStatusPresenter.ForOutcome(completion, manual: includeSnippets);
            if (!string.IsNullOrWhiteSpace(failureMessage))
            {
                _vm.StatusBarMessage = failureMessage;
            }

            return;
        }

        var items = CompletionCandidatePolicy.Filter(completion.Items, includeSnippets);
        if (items.Count == 0 && !includeSnippets)
        {
            _completionWasIncomplete = false;
            _completionWindow?.Close();
            return;
        }

        if (items.Count == 0 && includeSnippets && (memberAccess || _snippets.Count == 0))
        {
            _completionWasIncomplete = false;
            _completionWindow?.Close();
            _vm.StatusBarMessage = CompletionStatusPresenter.NoResultMessage;
            return;
        }

        _completionWasIncomplete = completion.IsIncomplete;
        var window = _completionWindow;
        var reusedWindow = window is not null;
        string? selectedText = null;
        string? selectedDescription = null;
        if (window is not null)
        {
            var selected = window.CompletionList.SelectedItem;
            selectedText = selected?.Text;
            selectedDescription = selected?.Description?.ToString();
            window.StartOffset = prefix.StartOffset;
            window.EndOffset = caretOffset;
        }
        else
        {
            window = new CompletionWindow(CodeEditor.TextArea)
            {
                StartOffset = prefix.StartOffset
            };
            ConfigureCompletionWindowGlass(window);
            window.AddHandler(KeyDownEvent, OnCompletionWindowKeyDown, RoutingStrategies.Tunnel);
        }

        var data = window.CompletionList.CompletionData;
        data.Clear();
        var snapshot = new CompletionEditSnapshot(
            document.Text,
            version,
            caretOffset,
            prefix.StartOffset,
            prefix.Text);
        _completionHistory.SetScope(_vm.WorkspaceRootDirectory);

        var orderedItems = CompletionItemOrdering.Order(items);
        if (includeSnippets && !memberAccess)
        {
            orderedItems = CompletionCandidatePolicy.RemoveLocalSnippetDuplicates(
                orderedItems,
                _snippets.Select(snippet => snippet.Prefix));
        }

        foreach (var item in orderedItems)
        {
            var insertText = item.TextEdit?.NewText ?? item.InsertText ?? item.Label;
            var labelDetails = CompletionItemOrdering.ReadLabelDetails(item);
            var detailParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(item.Detail)) detailParts.Add(item.Detail);
            if (!labelDetails.IsEmpty) detailParts.Add(labelDetails.DisplayText);
            if (item.InsertTextFormat == 2) detailParts.Add("片段");
            var description = string.Join(" · ", detailParts);
            var historyKey = CompletionHistoryPreference.BuildKey(item.Label, description);
            data.Add(new Old8CompletionData(
                item.Label,
                insertText,
                description,
                item.TextEdit,
                item.InsertTextFormat == 2,
                additionalTextEdits: item.AdditionalTextEdits,
                reportStatus: message =>
                {
                    if (_vm is not null)
                    {
                        _vm.StatusBarMessage = message;
                    }
                },
                snapshot: snapshot,
                priority: _completionHistory.PriorityFor(historyKey),
                onAccepted: () => _completionHistory.Record(historyKey),
                snippetAccepted: BeginSnippetPlaceholderSession,
                kind: item.Kind ?? 0,
                documentation: CompletionItemOrdering.ReadDocumentationText(item)));
        }

        if (includeSnippets && !memberAccess)
        {
            foreach (var snip in _snippets)
            {
                data.Add(new Old8CompletionData(
                    snip.Prefix,
                    snip.Body,
                    $"[片段] {snip.Description}",
                    null,
                    isSnippet: true,
                    snapshot: snapshot,
                    snippetAccepted: BeginSnippetPlaceholderSession,
                    kind: CompletionCandidatePolicy.SnippetKind,
                    documentation: snip.Description));
            }
        }

        if (data.Count == 0)
        {
            window.Close();
            return;
        }

        if (reusedWindow)
        {
            RefreshCompletionFilter(window, prefix.Text, selectedText, selectedDescription);
            return;
        }

        _completionWindow = window;
        window.Closed += (_, _) => OnCompletionWindowClosed(window);
        window.Show();
        RefreshCompletionFilter(window, prefix.Text, selectedText, selectedDescription);
    }

    private void OnCompletionWindowClosed(CompletionWindow window)
    {
        if (!ReferenceEquals(_completionWindow, window))
        {
            return;
        }

        _completionWindow = null;
        _completionRequestPending = false;
        _completionWasIncomplete = false;
        _completionCts?.Cancel();
        _completionRequestId++;
    }

    private void RefreshCompletionFilter(
        CompletionWindow window,
        string query,
        string? selectedText,
        string? selectedDescription)
    {
        var list = window.CompletionList;
        // CompletionList 会缓存上一次查询；先写入一个不匹配的哨兵，确保同一前缀也能重新过滤。
        list.SelectItem("\u0001");
        list.SelectItem(query);
        if (selectedText is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(_completionWindow, window))
            {
                return;
            }

            var restored = list.CurrentList.FirstOrDefault(item =>
                item.Text == selectedText &&
                (selectedDescription is null || item.Description?.ToString() == selectedDescription));
            if (restored is not null)
            {
                list.SelectedItem = restored;
            }
        }, DispatcherPriority.Loaded);
    }

    private void OnCompletionWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not CompletionWindow window ||
            !ReferenceEquals(_completionWindow, window))
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            var list = window.CompletionList;
            if (!CompletionAcceptancePolicy.ShouldAcceptEnter(list.CurrentList.Count))
            {
                window.Close();
                CodeEditor.TextArea.PerformTextInput("\n");
                return;
            }

            AcceptSelectedCompletion(window, e);
            return;
        }

        if (e.Key == Key.Tab)
        {
            e.Handled = true;
            if (window.CompletionList.CurrentList.Count > 0)
            {
                AcceptSelectedCompletion(window, e);
            }

            return;
        }
    }

    private static void AcceptSelectedCompletion(CompletionWindow window, KeyEventArgs e)
    {
        var list = window.CompletionList;
        if (CompletionAcceptancePolicy.ShouldSelectFirstItem(list.SelectedItem is not null))
        {
            list.SelectedItem = list.CurrentList[0];
        }

        list.RequestInsertion(e);
    }

    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        if (_vm?.ActiveTab is null) return;
        if (_snippetPlaceholderSession is not null &&
            !_snippetPlaceholderSession.ContainsCaret(CodeEditor.CaretOffset))
        {
            _snippetPlaceholderSession = null;
        }

        var loc = CodeEditor.TextArea.Caret.Location;
        _vm.ActiveTab.CaretLine = loc.Line;
        _vm.ActiveTab.CaretColumn = loc.Column;
        _vm.UpdateCaretContext(loc.Line, loc.Column);
        if (!string.IsNullOrEmpty(_vm.SignatureHelpText))
        {
            ScheduleSignatureHelpRefresh();
            UpdateSignatureBarPlacement();
        }

        ScheduleDecorationRefresh();
    }

    /// <summary>
    /// 签名栏为固定高度覆盖浮层：优先放在光标所在区域的对侧（光标偏下时置顶，否则置底），
    /// 为光标附近的补全列表留出空间，且不触发编辑器布局变化。
    /// </summary>
    private void UpdateSignatureBarPlacement()
    {
        if (_vm is null || string.IsNullOrEmpty(_vm.SignatureHelpText))
        {
            return;
        }

        var textView = CodeEditor.TextArea.TextView;
        var viewportHeight = textView.Bounds.Height;
        if (viewportHeight <= 0)
        {
            return;
        }

        double caretTop;
        try
        {
            var position = new TextViewPosition(
                CodeEditor.TextArea.Caret.Line,
                CodeEditor.TextArea.Caret.Column);
            caretTop = textView.GetVisualPosition(position, VisualYPosition.LineTop).Y - textView.VerticalOffset;
        }
        catch
        {
            caretTop = 0;
        }

        var alignment = caretTop > viewportHeight * 0.55
            ? Avalonia.Layout.VerticalAlignment.Top
            : Avalonia.Layout.VerticalAlignment.Bottom;
        if (SignatureHelpBar.VerticalAlignment != alignment)
        {
            SignatureHelpBar.VerticalAlignment = alignment;
        }
    }

    private void OnEditorScrollOffsetChanged(object? sender, EventArgs e)
    {
        HideHover();
        _ideMargin.InvalidateVisual();
        UpdateSignatureBarPlacement();
        ScheduleDecorationRefresh();
    }

    private void OnEditorPointerExited(object? sender, PointerEventArgs e) => ScheduleHoverClose();

    private void OnEditorPointerMoved(object? sender, PointerEventArgs e)
    {
        CancelScheduledHoverClose();

        if (_vm?.ActiveTab is not { IsOld8File: true, IsReadOnly: false })
        {
            HideHover();
            return;
        }

        if (_completionWindow is not null)
        {
            HideHover();
            return;
        }

        var textView = CodeEditor.TextArea.TextView;
        // GetPosition 使用文档坐标，必须叠加当前滚动偏移才能命中可见行。
        var position = textView.GetPosition(e.GetPosition(textView) + textView.ScrollOffset);
        if (position is null)
        {
            HideHover();
            return;
        }

        if (_hoverPopup is { IsOpen: true } &&
            EditorHoverHelper.ContainsPosition(_activeHoverRange, position.Value.Line - 1, position.Value.Column - 1))
        {
            return;
        }

        if (position.Value.Line == _hoverLine && position.Value.Column == _hoverColumn)
        {
            return;
        }

        HideHover();
        _hoverLine = position.Value.Line;
        _hoverColumn = position.Value.Column;
        var cts = new CancellationTokenSource();
        _hoverCts = cts;
        _ = ShowHoverAfterDelayAsync(position.Value.Line, position.Value.Column, cts.Token);
    }

    private async Task ShowHoverAfterDelayAsync(int line, int column, CancellationToken token)
    {
        try
        {
            await Task.Delay(350, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested || _vm is null) return;

        if (_vm.ActiveTab is { } tab &&
            EditorHoverHelper.DiagnosticAt(tab.Diagnostics, line - 1, column - 1) is { } diagnostic)
        {
            if (_completionWindow is not null || !CodeEditor.TextArea.TextView.IsPointerOver) return;
            _activeHoverRange = diagnostic.Range;
            var level = diagnostic.Severity switch { 2 => "警告", 3 or 4 => "提示", _ => "错误" };
            ShowHoverPopup($"{level} · {diagnostic.Message}", line, column, diagnostic);
            return;
        }

        var hover = await _vm.RequestHoverAsync(line - 1, column - 1, token);
        if (token.IsCancellationRequested || hover is null || string.IsNullOrWhiteSpace(hover.MarkdownContent)) return;
        if (_hoverLine != line || _hoverColumn != column) return;
        if (_completionWindow is not null || !CodeEditor.TextArea.TextView.IsPointerOver) return;

        var lineText = line >= 1 && line <= CodeEditor.Document.LineCount
            ? CodeEditor.Document.GetText(CodeEditor.Document.GetLineByNumber(line))
            : null;
        _activeHoverRange = EditorHoverHelper.ResolveEffectiveRange(hover.Range, lineText, line - 1, column - 1);

        ShowHoverPopup(hover.MarkdownContent, line, column);
    }

    private void ShowHoverPopup(string markdown, int line, int column, LspDiagnostic? diagnostic = null)
    {
        // 保留 _hoverLine/_hoverColumn/_activeHoverRange：同一符号上的鼠标微动不应关闭并延迟重开悬浮。
        CloseHoverPopup();

        var textView = CodeEditor.TextArea.TextView;
        textView.EnsureVisualLines();

        var anchorColumn = _activeHoverRange is not null && _activeHoverRange.Start.Line == line - 1
            ? Math.Max(1, _activeHoverRange.Start.Character + 1)
            : column;
        var anchorPos = new TextViewPosition(line, anchorColumn);
        var lineTop = textView.GetVisualPosition(anchorPos, VisualYPosition.LineTop) - textView.ScrollOffset;
        var lineBottom = textView.GetVisualPosition(anchorPos, VisualYPosition.LineBottom) - textView.ScrollOffset;
        var lineHeight = Math.Max(lineBottom.Y - lineTop.Y, textView.DefaultLineHeight);

        if (lineBottom.Y < 0 || lineTop.Y > textView.Bounds.Height)
        {
            return;
        }

        // 上下各留 6px 缓冲，确保向下弹出或自动向上翻转时均不覆盖当前行与鼠标指针，避免 PointerExited 闪烁循环。
        var anchorRect = new Rect(Math.Max(0, lineTop.X), lineTop.Y, 1, lineHeight)
            .Inflate(new Thickness(0, 6));

        var text = new TextBlock
        {
            Text = markdown,
            FontSize = 12,
            FontFamily = new FontFamily("SF Mono, Menlo, JetBrains Mono, Cascadia Code, Consolas, monospace"),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 420,
            MaxHeight = 240,
            Foreground = HoverForeground
        };

        var border = new Border
        {
            Background = HoverBackground,
            BorderBrush = HoverBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(9, 7),
            Child = text
        };
        if (diagnostic is not null && _vm?.ActiveTab is { } sourceTab)
        {
            var version = sourceTab.DocumentVersion;
            var actionHint = _vm?.GetShortcutHint(IdeCommandRegistry.EditContextActions);
            var fix = new Button
            {
                Content = string.IsNullOrWhiteSpace(actionHint)
                    ? "查看修复操作"
                    : $"查看修复操作  ({actionHint})",
                FontSize = 12
            };
            fix.Click += async (_, _) =>
            {
                HideHover();
                if (_vm?.ActiveTab != sourceTab || version != sourceTab.DocumentVersion ||
                    !sourceTab.Diagnostics.Contains(diagnostic)) return;
                await ShowCodeActionsAsync(diagnostic.Range, fixesOnly: true);
            };
            border.Child = null;
            border.Child = new StackPanel { Spacing = 6, Children = { text, fix } };
        }
        border.PointerEntered += (_, _) => CancelScheduledHoverClose();
        border.PointerExited += (_, _) => ScheduleHoverClose();
        _hoverPopupContent = border;

        _hoverPopup = new Popup
        {
            PlacementTarget = textView,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            PlacementRect = anchorRect,
            IsLightDismissEnabled = false,
            Child = border
        };
        _hoverPopup.Open();
    }

    private void ScheduleHoverClose()
    {
        CancelScheduledHoverClose();
        if (_hoverPopup is not { IsOpen: true } && _hoverCts is null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _hoverCloseCts = cts;
        _ = CloseHoverAfterGracePeriodAsync(cts.Token);
    }

    private async Task CloseHoverAfterGracePeriodAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(100, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested) return;
        if (CodeEditor.TextArea.TextView.IsPointerOver || _hoverPopupContent?.IsPointerOver == true)
        {
            return;
        }

        HideHover();
    }

    private void CancelScheduledHoverClose()
    {
        _hoverCloseCts?.Cancel();
        _hoverCloseCts = null;
    }

    private void HideHover()
    {
        CloseHoverPopup();
        _hoverLine = -1;
        _hoverColumn = -1;
        _activeHoverRange = null;
    }

    private void CloseHoverPopup()
    {
        CancelScheduledHoverClose();
        _hoverCts?.Cancel();
        _hoverCts = null;
        _hoverPopup?.Close();
        _hoverPopup = null;
        _hoverPopupContent = null;
    }

    // ==================== 统一快捷键分发与命令入口 ====================

    private string ResolveShortcutTitle(string commandId)
    {
        var registry = _vm?.CommandRegistry;
        return registry?.Find(commandId)?.Title ?? commandId;
    }

    private static string CanonicalShortcutKey(IdeKey key, IdeKeyModifiers modifiers) =>
        $"{(int)key}:{(int)modifiers}";

    private static KeyGesture? BuildKeyGesture(ShortcutGesture step)
    {
        var key = ShortcutKeyMapper.ToAvaloniaKey(step.Key);
        if (key == Key.None) return null;
        return new KeyGesture(key, ShortcutKeyMapper.ToAvaloniaModifiers(step.Modifiers));
    }

    /// <summary>由焦点、浮层、补全与文本输入控件推导快捷键分发上下文。</summary>
    private ShortcutFocusKind ResolveShortcutFocus()
    {
        if (_vm is null) return ShortcutFocusKind.Popup;
        // 悬停文档不抢焦点、属纯阅读提示，不能把常规快捷键整体判为 Popup 而失效；
        // 仅补全弹窗按 Popup 处理，菜单/下拉项由下方焦点祖先判定覆盖。
        if (_completionWindow is not null)
        {
            return ShortcutFocusKind.Popup;
        }

        if (_vm.Settings.IsOpen || _vm.UnifiedSearch.IsOpen || _vm.NewProject.IsOpen)
        {
            return ShortcutFocusKind.Overlay;
        }

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (focused is null) return ShortcutFocusKind.UiControl;

        var visualAncestors = focused is Visual visual
            ? visual.GetSelfAndVisualAncestors().ToList()
            : [];
        var logicalAncestors = focused is ILogical logical
            ? logical.GetSelfAndLogicalAncestors().ToList()
            : [];

        // 弹出层：桌面 PopupRoot 是独立 TopLevel；Overlay 模式为 OverlayPopupHost；
        // 菜单项与 ComboBox 下拉项可能只在逻辑祖先里关联到 Popup/ComboBox。
        if ((focused is Visual focusedVisual && TopLevel.GetTopLevel(focusedVisual) is PopupRoot) ||
            visualAncestors.Any(a => a is PopupRoot or OverlayPopupHost or Popup or MenuItem or ComboBoxItem) ||
            logicalAncestors.Any(a => a is Popup or MenuItem or ComboBoxItem))
        {
            return ShortcutFocusKind.Popup;
        }

        // 局部输入控件优先：搜索框、终端输入、表单输入与设置搜索框都先按文本输入处理。
        // 编辑器内 SearchPanel 的搜索/替换框是 TextArea 的视觉子节点，必须先于编辑器正文判定。
        if (visualAncestors.Any(a => a is TextBox or ComboBox or NumericUpDown or AutoCompleteBox) ||
            logicalAncestors.Any(a => a is TextBox or ComboBox or NumericUpDown or AutoCompleteBox))
        {
            return ShortcutFocusKind.TextInput;
        }

        if (focused is TextArea || visualAncestors.Contains(CodeEditor) || visualAncestors.Any(a => a is TextArea))
        {
            return ShortcutFocusKind.Editor;
        }

        return ShortcutFocusKind.UiControl;
    }

    private void ApplyShortcutDispatchResult(ShortcutDispatchResult result, KeyEventArgs e)
    {
        if (_vm is null) return;
        switch (result.Kind)
        {
            case ShortcutDispatchKind.PassThrough:
                if (!_shortcutDispatcher.HasPendingSequence)
                {
                    StopShortcutSequenceTimer();
                }

                if (result.StatusMessage is not null)
                {
                    _vm.SetShortcutHint(null);
                    _vm.StatusBarMessage = result.StatusMessage;
                }
                else if (!_shortcutDispatcher.HasPendingSequence)
                {
                    // 若等待状态因焦点/输入法变化被清空，同步收起残留的序列提示。
                    _vm.SetShortcutHint(null);
                }

                break;

            case ShortcutDispatchKind.Swallow:
                e.Handled = true;
                if (_shortcutDispatcher.HasPendingSequence)
                {
                    // 序列等待期间忽略重复前缀键，保留等待状态与提示。
                    break;
                }

                StopShortcutSequenceTimer();
                _vm.SetShortcutHint(null);
                if (result.StatusMessage is not null)
                {
                    _vm.StatusBarMessage = result.StatusMessage;
                }

                break;

            case ShortcutDispatchKind.Execute:
                // 命中即同步消费事件，再异步执行；禁用原因由统一注册表给出且不降级。
                e.Handled = true;
                StopShortcutSequenceTimer();
                _vm.SetShortcutHint(null);
                HideHover();
                var notice = result.StatusMessage;
                if (notice is not null)
                {
                    _vm.StatusBarMessage = notice;
                }

                if (!string.IsNullOrWhiteSpace(result.CommandId))
                {
                    _ = ExecuteShortcutCommandAsync(result.CommandId!, notice);
                }

                break;

            case ShortcutDispatchKind.SequenceWaiting:
                e.Handled = true;
                _vm.SetShortcutHint(result.StatusMessage);
                StartShortcutSequenceTimer();
                break;
        }
    }

    private async Task ExecuteShortcutCommandAsync(string commandId, string? notice = null)
    {
        if (_vm is null) return;
        try
        {
            await _vm.ExecuteShortcutCommandAsync(commandId);
        }
        catch (Exception ex)
        {
            _vm.StatusBarMessage = $"快捷键执行失败：{ex.Message}";
        }

        if (notice is not null)
        {
            var after = _vm.StatusBarMessage;
            if (!string.Equals(after, notice, StringComparison.Ordinal))
            {
                _vm.StatusBarMessage = string.IsNullOrWhiteSpace(after) ? notice : $"{notice}；{after}";
            }
        }
    }

    private void StartShortcutSequenceTimer()
    {
        _shortcutSequenceTimer.Stop();
        _shortcutSequenceTimer.Interval = TimeSpan.FromMilliseconds(_shortcutDispatcher.SequenceTimeoutMs);
        _shortcutSequenceTimer.Start();
    }

    private void StopShortcutSequenceTimer() => _shortcutSequenceTimer.Stop();

    private void OnShortcutSequenceTimerTick(object? sender, EventArgs e)
    {
        _shortcutSequenceTimer.Stop();
        var notice = _shortcutDispatcher.ExpireIfNeeded(DateTimeOffset.UtcNow);
        if (notice is null)
        {
            // 计时器偶发提前触发：仍处于等待则继续计时；否则收起可能残留的提示。
            if (_shortcutDispatcher.HasPendingSequence)
            {
                _shortcutSequenceTimer.Start();
            }
            else
            {
                _vm?.SetShortcutHint(null);
            }

            return;
        }

        if (_vm is null) return;
        _vm.SetShortcutHint(null);
        _vm.StatusBarMessage = notice;
    }

    private void ResetShortcutSequence()
    {
        _shortcutDispatcher.Reset();
        StopShortcutSequenceTimer();
        _vm?.SetShortcutHint(null);
    }

    private void OnShortcutPresetChanged(ShortcutPreset preset)
    {
        ResetShortcutSequence();
        RebuildNativeMenu();
    }

    private static readonly (string Header, string?[] Entries)[] NativeMenuLayout =
    [
        ("文件",
        [
            IdeCommandRegistry.FileNewProject, null,
            IdeCommandRegistry.FileOpen, IdeCommandRegistry.FileOpenFolder, null,
            IdeCommandRegistry.FileSave, IdeCommandRegistry.FileSaveAll, IdeCommandRegistry.FileSaveAs, null,
            IdeCommandRegistry.FileCloseTab
        ]),
        ("编辑",
        [
            IdeCommandRegistry.EditFind, IdeCommandRegistry.EditReplace, IdeCommandRegistry.EditGoToLine, null,
            IdeCommandRegistry.EditCommentLines, IdeCommandRegistry.EditUncommentLines,
            IdeCommandRegistry.EditToggleComment, IdeCommandRegistry.EditFormat, null,
            IdeCommandRegistry.EditGoToDefinition, IdeCommandRegistry.EditFindReferences, IdeCommandRegistry.EditRename,
            IdeCommandRegistry.EditChangeSignatureImpact, null,
            IdeCommandRegistry.EditContextActions, IdeCommandRegistry.EditComplete
        ]),
        ("视图",
        [
            IdeCommandRegistry.SearchEverywhere, IdeCommandRegistry.SearchCommands, IdeCommandRegistry.SearchInProject, null,
            IdeCommandRegistry.ViewShowProblems, IdeCommandRegistry.ViewNextProblem, IdeCommandRegistry.ViewPreviousProblem,
            IdeCommandRegistry.ViewShowOutput, null,
            IdeCommandRegistry.ViewToggleLeftSidebar, IdeCommandRegistry.ViewToggleNavFiles,
            IdeCommandRegistry.ViewToggleNavOutline, IdeCommandRegistry.ViewToggleNavSearch,
            IdeCommandRegistry.ViewToggleNavDebug, IdeCommandRegistry.ViewToggleBottomArea,
            IdeCommandRegistry.ViewToggleRightInspector, null,
            IdeCommandRegistry.AppOpenSettings, IdeCommandRegistry.ViewResetLayout
        ]),
        ("运行",
        [
            IdeCommandRegistry.RunStart, IdeCommandRegistry.RunStop, IdeCommandRegistry.BuildStart,
            IdeCommandRegistry.RunSyntaxCheck, IdeCommandRegistry.RunProfile,
            IdeCommandRegistry.RunProjectEntry, IdeCommandRegistry.RunLastScript
        ]),
        ("调试",
        [
            ShortcutBindingTable.DebugStartOrContinueCommandId, IdeCommandRegistry.DebugStop, null,
            IdeCommandRegistry.DebugStepOver, IdeCommandRegistry.DebugStepIn, IdeCommandRegistry.DebugStepOut, null,
            IdeCommandRegistry.DebugToggleBreakpoint, IdeCommandRegistry.DebugPause
        ])
    ];

    /// <summary>
    /// 按当前预设/平台重建 macOS 原生菜单：标题与快捷键从统一注册表和绑定表派生，
    /// 菜单项走同一命令入口；接管全局单步组合的菜单项加入排除集合，避免与窗口重复触发。
    /// 只挂载一次根 NativeMenu，之后原地清空/重填同一个根的 Items（Avalonia 12.2.1 在 macOS 上
    /// 替换根 NativeMenu 会因 exporter 仍持有旧实例而抛异常）。
    /// </summary>
    private void RebuildNativeMenu()
    {
        if (_vm is null) return;
        _nativeMenuGestureKeys.Clear();
        var root = _nativeMenuRoot ?? NativeMenu.GetMenu(this);
        var attach = root is null;
        root ??= new NativeMenu();
        root.Items.Clear();
        foreach (var (header, entries) in NativeMenuLayout)
        {
            var submenu = new NativeMenu();
            foreach (var entry in entries)
            {
                if (string.IsNullOrEmpty(entry))
                {
                    submenu.Items.Add(new NativeMenuItemSeparator());
                    continue;
                }

                submenu.Items.Add(CreateNativeMenuItem(entry));
            }

            root.Items.Add(new NativeMenuItem(header) { Menu = submenu });
        }

        _nativeMenuRoot = root;
        if (attach)
        {
            NativeMenu.SetMenu(this, root);
        }
    }

    private NativeMenuItem CreateNativeMenuItem(string commandId)
    {
        var preset = _vm?.ShortcutPreset ?? ShortcutPreset.VSCode;
        var platform = ShortcutFormatting.DetectCurrentPlatform();
        var table = ShortcutBindingTable.Default;
        var title = (string.Equals(commandId, ShortcutBindingTable.DebugStartOrContinueCommandId, StringComparison.Ordinal)
                        ? null
                        : _vm?.CommandRegistry.Find(commandId)?.Title)
                    ?? ShortcutBindingTable.GetCommandDisplayTitle(commandId)
                    ?? commandId;
        var bindings = table.GetBindingsForCommand(commandId, preset, platform);
        var primary = bindings.FirstOrDefault(b => b.IsPrimaryHint) ?? bindings.FirstOrDefault();
        var hint = table.GetHint(commandId, preset, platform);
        var header = title;
        KeyGesture? gesture = null;

        // 全局单步键位由原生菜单接管（仅 macOS，菜单作为系统快捷键/功能键的可见入口）；
        // 编辑器作用域与连续按键不设为菜单快捷键，仍由窗口分发按焦点策略处理。
        if (OperatingSystem.IsMacOS() &&
            primary is not null &&
            !primary.IsSequence &&
            primary.Scope == ShortcutScope.Global &&
            primary.Platform == platform)
        {
            gesture = BuildKeyGesture(primary.Steps[0]);
            if (gesture is not null)
            {
                _nativeMenuGestureKeys.Add(CanonicalShortcutKey(primary.Steps[0].Key, primary.Steps[0].Modifiers));
            }
        }

        if (gesture is null && !string.IsNullOrWhiteSpace(hint))
        {
            header = $"{title} ({hint})";
        }

        var item = new NativeMenuItem(header) { Gesture = gesture };
        item.Click += async (_, _) =>
        {
            if (_vm is null) return;
            try
            {
                await _vm.ExecuteShortcutCommandAsync(commandId);
            }
            catch (Exception ex)
            {
                _vm.StatusBarMessage = $"菜单命令执行失败：{ex.Message}";
            }
        };
        return item;
    }

    private async void OnContextActionsRequested()
    {
        if (_vm is null || _vm.ActiveTab is not { IsOld8File: true } || CodeEditor.Document is not { } document)
        {
            _vm?.OpenContextActions();
            return;
        }

        var (anchor, active, hasSelection) = CaptureSelection();
        var start = hasSelection ? Math.Min(anchor, active) : CodeEditor.CaretOffset;
        var end = hasSelection ? Math.Max(anchor, active) : CodeEditor.CaretOffset;
        var startLine = document.GetLineByOffset(start);
        var endLine = document.GetLineByOffset(end);
        var range = new LspRange(
            new LspPosition(startLine.LineNumber - 1, start - startLine.Offset),
            new LspPosition(endLine.LineNumber - 1, end - endLine.Offset));
        await ShowCodeActionsAsync(range);
    }

    private async Task ShowCodeActionsAsync(LspRange range, bool fixesOnly = false)
    {
        if (_vm is null || _vm.ActiveTab is not { IsOld8File: true } tab || CodeEditor.Document is not { } document) return;
        if (!_vm.IsLspRequestAvailable)
        {
            _vm.StatusBarMessage = CodeActionMenuBuilder.DescribeEmptyState(lspAvailable: false, stillChecking: false);
            return;
        }

        var version = tab.DocumentVersion;
        var requestRange = fixesOnly ? range : CaptureLspSelectionRange();
        IReadOnlyList<string>? only = fixesOnly ? ["quickfix"] : null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            _vm.StatusBarMessage = "正在获取代码操作…";
            var actions = await _vm.RequestCodeActionsAsync(requestRange, only: only);
            if (_vm.ActiveTab != tab || tab.DocumentVersion != version || CodeEditor.Document != document)
            {
                return;
            }

            if (!fixesOnly)
            {
                var liveRange = CaptureLspSelectionRange();
                if (!RangesEqual(liveRange, requestRange))
                {
                    requestRange = liveRange;
                    continue;
                }
            }

            if (fixesOnly)
            {
                actions = actions.Where(action => action.Kind == "quickfix").ToArray();
            }

            if (actions.Count == 0)
            {
                _vm.StatusBarMessage = CodeActionMenuBuilder.DescribeEmptyState(
                    lspAvailable: true,
                    stillChecking: _vm.IsLspStillChecking);
                return;
            }

            var dialogSelection = CaptureSelection();
            var sentRange = requestRange;
            var chosen = await ShowContextActionsDialogAsync(actions);
            if (chosen is null)
            {
                if (_vm.ActiveTab == tab && tab.DocumentVersion == version && CodeEditor.Document == document)
                {
                    RestoreSelection(dialogSelection.Anchor, dialogSelection.Active, dialogSelection.HasSelection);
                    FocusCodeEditor();
                }

                return;
            }

            if (_vm.ActiveTab != tab || tab.DocumentVersion != version || CodeEditor.Document != document)
            {
                _vm.StatusBarMessage = "文档已变化，已取消应用代码操作。";
                return;
            }

            if (!fixesOnly && !RangesEqual(CaptureLspSelectionRange(), sentRange))
            {
                requestRange = CaptureLspSelectionRange();
                continue;
            }

            if (chosen.IsDisabled)
            {
                _vm.StatusBarMessage = $"代码操作「{chosen.Title}」不可用：{chosen.DisabledReason}";
                return;
            }

            if (chosen.Edit is null)
            {
                _vm.StatusBarMessage = $"代码操作「{chosen.Title}」没有可应用的编辑或已注册的命令执行入口。";
                return;
            }

            await _vm.ApplyWorkspaceEditSafelyAsync(chosen.Edit);
            return;
        }

        _vm.StatusBarMessage = "选区持续变化，已取消代码操作。";
    }

    private LspRange CaptureLspSelectionRange()
    {
        var document = CodeEditor.Document;
        var (anchor, active, hasSelection) = CaptureSelection();
        var start = hasSelection ? Math.Min(anchor, active) : CodeEditor.CaretOffset;
        var end = hasSelection ? Math.Max(anchor, active) : CodeEditor.CaretOffset;
        if (document is not null)
        {
            start = ClampDocumentOffset(document, start);
            end = ClampDocumentOffset(document, end);
            var startLine = document.GetLineByOffset(start);
            var endLine = document.GetLineByOffset(end);
            return new LspRange(
                new LspPosition(startLine.LineNumber - 1, start - startLine.Offset),
                new LspPosition(endLine.LineNumber - 1, end - endLine.Offset));
        }

        return new LspRange(new LspPosition(0, 0), new LspPosition(0, 0));
    }

    private static bool RangesEqual(LspRange left, LspRange right)
        => left.Start.Line == right.Start.Line &&
           left.Start.Character == right.Start.Character &&
           left.End.Line == right.End.Line &&
           left.End.Character == right.End.Character;

    private async Task<LspCodeAction?> ShowContextActionsDialogAsync(IReadOnlyList<LspCodeAction> actions)
    {
        var dialog = new Window
        {
            Title = "代码操作",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };
        var choices = new List<CodeActionChoice>();
        foreach (var group in CodeActionMenuBuilder.Group(actions))
        {
            choices.Add(new CodeActionChoice(null, group.Title));
            choices.AddRange(group.Actions.Select(action => new CodeActionChoice(action)));
        }

        var list = new ListBox
        {
            ItemsSource = choices,
            MaxHeight = 300,
            ItemTemplate = new FuncDataTemplate<CodeActionChoice>((choice, _) =>
            {
                var text = new TextBlock
                {
                    Text = choice?.DisplayTitle ?? "",
                    FontSize = 13
                };
                if (choice?.IsHeader == true)
                {
                    text.FontWeight = FontWeight.SemiBold;
                    text.Margin = new Thickness(0, 6, 0, 2);
                }

                return text;
            })
        };
        var reasonText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };
        var applyButton = new Button { Content = "应用", IsDefault = true, MinWidth = 84 };
        var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };

        CodeActionChoice? CurrentChoice()
            => list.SelectedIndex >= 0 && list.SelectedIndex < choices.Count
                ? choices[list.SelectedIndex]
                : null;

        void RefreshSelectionState()
        {
            var choice = CurrentChoice();
            var executable = choice?.IsExecutable == true;
            applyButton.IsEnabled = executable;
            reasonText.Text = choice is null
                ? ""
                : executable
                    ? ""
                    : $"不可用：{choice.UnavailableReason}";
            reasonText.IsVisible = !string.IsNullOrWhiteSpace(reasonText.Text);
        }

        void Accept()
        {
            var choice = CurrentChoice();
            if (choice is null || choice.IsHeader) return;
            if (!choice.IsExecutable)
            {
                RefreshSelectionState();
                return;
            }

            dialog.Close(choice.Action);
        }

        var skippingHeader = false;
        applyButton.Click += (_, _) => Accept();
        cancelButton.Click += (_, _) => dialog.Close((LspCodeAction?)null);
        list.SelectionChanged += (_, _) =>
        {
            if (skippingHeader) return;
            var choice = CurrentChoice();
            if (choice is { IsHeader: true })
            {
                var index = list.SelectedIndex;
                var target = -1;
                for (var i = index + 1; i < choices.Count; i++)
                {
                    if (choices[i].IsHeader) continue;
                    target = i;
                    break;
                }

                if (target < 0)
                {
                    for (var i = index - 1; i >= 0; i--)
                    {
                        if (choices[i].IsHeader) continue;
                        target = i;
                        break;
                    }
                }

                if (target >= 0)
                {
                    skippingHeader = true;
                    list.SelectedIndex = target;
                    skippingHeader = false;
                    return;
                }
            }

            RefreshSelectionState();
        };
        list.DoubleTapped += (_, _) => Accept();
        void HandleKey(KeyEventArgs args)
        {
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                Accept();
            }
            else if (args.Key == Key.Escape)
            {
                args.Handled = true;
                dialog.Close((LspCodeAction?)null);
            }
        }

        list.KeyDown += (_, args) => HandleKey(args);
        dialog.KeyDown += (_, args) => HandleKey(args);

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = "选择要应用的 LSP 代码操作：", TextWrapping = TextWrapping.Wrap },
                list,
                reasonText,
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Children = { applyButton, cancelButton }
                }
            }
        };

        var preferredIndex = choices.FindIndex(choice => !choice.IsHeader && choice.IsExecutable);
        if (preferredIndex < 0) preferredIndex = choices.FindIndex(choice => !choice.IsHeader);
        list.SelectedIndex = preferredIndex;
        RefreshSelectionState();
        dialog.Opened += (_, _) =>
        {
            list.Focus();
            RefreshSelectionState();
        };
        return await dialog.ShowDialog<LspCodeAction?>(this);
    }

    private void OnFormattingStarted(DocumentTabViewModel tab)
    {
        if (_vm?.ActiveTab != tab || CodeEditor.Document != tab.Document) return;
        var (anchor, active, hasSelection) = CaptureSelection();
        var caret = CodeEditor.TextArea.Caret.Location;
        _formattingViewSnapshot = new FormattingViewSnapshot(
            tab,
            tab.Document,
            anchor,
            active,
            hasSelection,
            caret.Line,
            caret.Column);
    }

    private void OnFormattingApplied(DocumentTabViewModel tab)
    {
        var snapshot = _formattingViewSnapshot;
        if (snapshot is null || !ReferenceEquals(snapshot.Tab, tab) || !ReferenceEquals(snapshot.Document, tab.Document))
        {
            return;
        }

        _formattingViewSnapshot = null;
        if (_vm?.ActiveTab != tab || CodeEditor.Document != tab.Document)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_vm?.ActiveTab != tab || CodeEditor.Document != snapshot.Document)
            {
                return;
            }

            var maxOffset = snapshot.Document.TextLength;
            var anchor = Math.Clamp(snapshot.Anchor, 0, maxOffset);
            var active = Math.Clamp(snapshot.Active, 0, maxOffset);
            RestoreSelection(anchor, active, snapshot.HasSelection && anchor != active);
            var line = Math.Clamp(snapshot.CaretLine, 1, Math.Max(1, snapshot.Document.LineCount));
            var column = Math.Max(1, snapshot.CaretColumn);
            CodeEditor.ScrollTo(line, column);
        });
    }

    private async void OnRenameSymbolRequested()
    {
        var currentName = !CodeEditor.TextArea.Selection.IsEmpty
            ? CodeEditor.TextArea.Selection.GetText()
            : null;
        await RenameSymbolAtOffsetAsync(CodeEditor.CaretOffset, currentName);
    }

    private async Task RenameSymbolAtOffsetAsync(int targetOffset, string? currentName = null)
    {
        if (_vm is null || _vm.ActiveTab is null || CodeEditor.Document is not { } document) return;
        if (_vm.ActiveTab.IsFormMode || !_vm.ActiveTab.IsOld8File)
        {
            _vm.StatusBarMessage = "重命名仅支持 .old8 源码文档。";
            return;
        }

        if (!_vm.ActiveTab.IsReadOnly && CodeEditor.IsReadOnly)
        {
            _vm.StatusBarMessage = "当前文档为只读，无法重命名。";
            return;
        }

        var offset = ClampDocumentOffset(document, targetOffset);
        var location = document.GetLocation(offset);
        if (currentName is null &&
            EditorContextSymbolTarget.TryGetIdentifierRange(document.Text, offset, out var nameStart, out var nameLength))
        {
            currentName = document.GetText(nameStart, nameLength);
        }

        var tab = _vm.ActiveTab;
        var version = document.Version;
        var newName = await ShowRenameSymbolDialogAsync(currentName);
        if (string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        if (_vm.ActiveTab != tab ||
            !ReferenceEquals(CodeEditor.Document, document) ||
            document.Version != version)
        {
            _vm.StatusBarMessage = "文档在重命名期间已变化，已取消。";
            return;
        }

        await _vm.RenameSymbolAsync(
            Math.Max(0, location.Line - 1),
            Math.Max(0, location.Column - 1),
            newName.Trim());
    }

    private async Task<string?> ShowRenameSymbolDialogAsync(string? currentName)
    {
        var dialog = new Window
        {
            Title = "重命名符号",
            Width = 380,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };

        var input = new TextBox
        {
            Text = currentName?.Trim() ?? string.Empty,
            FontSize = 13,
            PlaceholderText = "新名称"
        };
        var error = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };
        if (Application.Current?.TryFindResource("Status.Error", ActualThemeVariant, out var res) == true &&
            res is IBrush errorBrush)
        {
            error.Foreground = errorBrush;
        }

        var okButton = new Button { Content = "重命名", IsDefault = true, MinWidth = 84 };
        var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };

        void TryAccept()
        {
            var value = input.Text?.Trim() ?? string.Empty;
            if (!System.Text.RegularExpressions.Regex.IsMatch(value, "^[A-Za-z_][A-Za-z0-9_]*$"))
            {
                error.Text = "请输入有效的标识符（字母/下划线开头，仅字母、数字、下划线）。";
                error.IsVisible = true;
                input.Focus();
                input.SelectAll();
                return;
            }

            dialog.Close((string?)value);
        }

        okButton.Click += (_, _) => TryAccept();
        cancelButton.Click += (_, _) => dialog.Close((string?)null);
        input.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                TryAccept();
            }
            else if (args.Key == Key.Escape)
            {
                args.Handled = true;
                dialog.Close((string?)null);
            }
        };

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = "输入新的符号名称（仅在 LSP 可证明绑定一致的位置改写）", TextWrapping = TextWrapping.Wrap },
                input,
                error,
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Children = { okButton, cancelButton }
                }
            }
        };
        dialog.Opened += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
        return await dialog.ShowDialog<string?>(this);
    }

    private async void OnChangeSignatureImpactRequested()
    {
        if (_vm is null || CodeEditor.Document is null) return;
        if (_vm.ActiveTab is not { IsOld8File: true, IsFormMode: false } tab)
        {
            _vm.StatusBarMessage = "查看签名影响仅支持 .old8 源码文档。";
            return;
        }

        if (!_vm.IsLspRequestAvailable)
        {
            _vm.StatusBarMessage = "语言服务未启动，无法查看签名影响。";
            return;
        }

        var line = Math.Max(0, CodeEditor.TextArea.Caret.Line - 1);
        var column = Math.Max(0, CodeEditor.TextArea.Caret.Column - 1);
        var version = tab.DocumentVersion;
        var initial = await _vm.RequestChangeSignatureImpactAsync(line, column, filePath: tab.FilePath);
        if (initial is null)
        {
            if (string.IsNullOrWhiteSpace(_vm.StatusBarMessage) ||
                !_vm.StatusBarMessage.StartsWith("获取签名影响失败", StringComparison.Ordinal))
            {
                _vm.StatusBarMessage = "当前位置没有可分析的函数或参数签名。";
            }

            return;
        }

        if (!_vm.OpenTabs.Contains(tab) || tab.DocumentVersion != version)
        {
            _vm.StatusBarMessage = "文档已变化，已取消查看签名影响。";
            return;
        }

        await ShowChangeSignatureImpactDialogAsync(_vm, tab, version, line, column, initial);
    }

    private async Task ShowChangeSignatureImpactDialogAsync(
        MainViewModel vm,
        DocumentTabViewModel targetTab,
        int targetVersion,
        int line,
        int column,
        LspChangeSignatureImpactResult initial)
    {
        var dialog = new Window
        {
            Title = "签名影响与参数改名预览",
            Width = 980,
            Height = 680,
            MinWidth = 760,
            MinHeight = 480,
            CanResize = true,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };
        using var cts = new CancellationTokenSource();
        var closed = false;
        dialog.Closed += (_, _) =>
        {
            closed = true;
            cts.Cancel();
        };

        var view = SignatureImpactPresenter.Present(initial);
        string? invalidationReason = null;
        var busy = false;
        var targetFilePath = targetTab.FilePath;

        var titleText = new TextBlock { FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var subtitleText = new TextBlock { FontSize = 12, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap };
        var summaryText = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var indexText = new TextBlock { FontSize = 12, Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap };
        var errorText = new TextBlock { FontSize = 12, Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        var entriesPanel = new StackPanel { Spacing = 4 };
        var filesPanel = new StackPanel { Spacing = 10 };
        var newNameInput = new TextBox
        {
            Width = 210,
            FontSize = 13,
            PlaceholderText = "新参数名（仅预览与受限改名）"
        };
        var previewButton = new Button { Content = "重新计算预览", MinWidth = 104 };
        var applyButton = new Button { Content = "应用参数改名", IsDefault = true, MinWidth = 112 };
        var closeButton = new Button { Content = "关闭", IsCancel = true, MinWidth = 72 };
        var reasonText = new TextBlock { FontSize = 12, Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap };

        string? DisabledReason()
        {
            if (busy) return "正在分析签名影响…";
            if (!string.IsNullOrWhiteSpace(invalidationReason)) return invalidationReason;
            if (!vm.OpenTabs.Contains(targetTab) || targetTab.DocumentVersion != targetVersion)
            {
                return "目标文档版本已变化，预览已失效，请点击“重新计算预览”。";
            }

            if (!view.CanApply)
            {
                return string.IsNullOrWhiteSpace(view.ApplyDisabledReason)
                    ? "当前签名变更无法应用。"
                    : view.ApplyDisabledReason;
            }

            var inputName = newNameInput.Text?.Trim() ?? "";
            if (!string.Equals(view.NewName, inputName, StringComparison.Ordinal))
            {
                return "参数名已修改，请点击“重新计算预览”。";
            }

            return null;
        }

        void RefreshUi()
        {
            titleText.Text = view.Title;
            subtitleText.Text = view.Subtitle;
            summaryText.Text = view.Summary;
            indexText.IsVisible = !view.IsIndexComplete;
            indexText.Text = view.IsIndexComplete
                ? ""
                : $"工作区索引不完整：{view.IndexIncompleteReason ?? "调用点可能未穷举"}";

            entriesPanel.Children.Clear();
            if (!view.HasEntries)
            {
                entriesPanel.Children.Add(new TextBlock
                {
                    Text = "未发现声明、调用或候选位置。",
                    Foreground = Brushes.Gray,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            foreach (var category in Enum.GetValues<SignatureImpactCategory>())
            {
                var items = view.Entries.Where(entry => entry.Category == category).ToList();
                if (items.Count == 0) continue;
                entriesPanel.Children.Add(new TextBlock
                {
                    Text = $"{CategoryLabel(category)}（{items.Count}）",
                    FontWeight = FontWeight.SemiBold,
                    Margin = new Thickness(0, 8, 0, 2)
                });
                foreach (var entry in items)
                {
                    var button = new Button
                    {
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                        Padding = new Thickness(6, 4, 6, 4),
                        Content = new TextBlock
                        {
                            Text = entry.DisplayText,
                            FontSize = 12,
                            TextWrapping = TextWrapping.Wrap
                        }
                    };
                    var captured = entry;
                    button.Click += async (_, _) =>
                    {
                        if (closed) return;
                        await vm.JumpToSourceAsync(captured.FilePath, captured.Line, captured.Column);
                    };
                    entriesPanel.Children.Add(button);
                }
            }

            filesPanel.Children.Clear();
            if (!view.HasPreview)
            {
                filesPanel.Children.Add(new TextBlock
                {
                    Text = "输入新参数名并点击“重新计算预览”后，这里显示逐文件差异。",
                    Foreground = Brushes.Gray,
                    TextWrapping = TextWrapping.Wrap
                });
            }
            else
            {
                if (!view.CanApply && !string.IsNullOrWhiteSpace(view.ApplyDisabledReason))
                {
                    filesPanel.Children.Add(new Border
                    {
                        BorderBrush = Brushes.OrangeRed,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(8),
                        Child = new TextBlock
                        {
                            Text = $"无法应用：{view.ApplyDisabledReason}",
                            Foreground = Brushes.OrangeRed,
                            FontWeight = FontWeight.SemiBold,
                            TextWrapping = TextWrapping.Wrap
                        }
                    });
                }

                if (view.Files.Count == 0)
                {
                    filesPanel.Children.Add(new TextBlock
                    {
                        Text = "没有可预览的目标文件。",
                        Foreground = Brushes.Gray,
                        TextWrapping = TextWrapping.Wrap
                    });
                }

                foreach (var group in view.Files)
                {
                    var content = new StackPanel { Spacing = 6 };
                    content.Children.Add(new TextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(group.FilePath) ? group.Uri : group.FilePath,
                        FontWeight = FontWeight.SemiBold,
                        TextWrapping = TextWrapping.Wrap
                    });
                    content.Children.Add(new TextBlock
                    {
                        Text = $"{group.Entries.Count} 处影响 · {group.Edits.Count} 处拟修改" +
                               (group.DocumentVersion is { } docVersion ? $" · 文档版本 {docVersion}" : ""),
                        FontSize = 12,
                        Foreground = Brushes.Gray,
                        TextWrapping = TextWrapping.Wrap
                    });
                    if (group.HasDiff)
                    {
                        content.Children.Add(new TextBox
                        {
                            IsReadOnly = true,
                            AcceptsReturn = true,
                            TextWrapping = TextWrapping.NoWrap,
                            FontFamily = new Avalonia.Media.FontFamily("Menlo, Consolas, monospace"),
                            FontSize = 12,
                            MinHeight = 90,
                            MaxHeight = 220,
                            Text = group.Diff
                        });
                    }
                    else if (group.HasEdits)
                    {
                        content.Children.Add(new TextBlock
                        {
                            Text = "（服务未返回文本差异，仅包含拟修改位置）",
                            FontSize = 12,
                            Foreground = Brushes.Gray,
                            TextWrapping = TextWrapping.Wrap
                        });
                    }

                    filesPanel.Children.Add(new Border
                    {
                        BorderBrush = BorderBrush,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(10),
                        Child = content
                    });
                }
            }

            var disabledReason = DisabledReason();
            reasonText.Text = disabledReason ?? "";
            reasonText.IsVisible = !string.IsNullOrWhiteSpace(disabledReason);
            applyButton.IsEnabled = disabledReason is null;
            previewButton.IsEnabled = !busy;
            newNameInput.IsEnabled = !busy;
            errorText.IsVisible = !string.IsNullOrWhiteSpace(errorText.Text);
        }

        async Task RecomputeAsync()
        {
            if (busy || closed) return;
            if (!vm.OpenTabs.Contains(targetTab))
            {
                invalidationReason = "目标文档已关闭，签名影响预览已失效。";
                RefreshUi();
                return;
            }

            targetVersion = targetTab.DocumentVersion;
            var requestedName = newNameInput.Text?.Trim();
            busy = true;
            invalidationReason = null;
            errorText.Text = "";
            RefreshUi();
            try
            {
                var result = await vm.RequestChangeSignatureImpactAsync(
                    line,
                    column,
                    newName: string.IsNullOrWhiteSpace(requestedName) ? null : requestedName,
                    cancellationToken: cts.Token,
                    filePath: targetFilePath);
                if (closed) return;
                if (result is null)
                {
                    invalidationReason = string.IsNullOrWhiteSpace(vm.StatusBarMessage)
                        ? "无法获取签名影响，请稍后重试。"
                        : vm.StatusBarMessage;
                    return;
                }

                if (!vm.OpenTabs.Contains(targetTab))
                {
                    invalidationReason = "目标文档已关闭，签名影响预览已失效。";
                    return;
                }

                view = SignatureImpactPresenter.Present(
                    result,
                    string.IsNullOrWhiteSpace(requestedName) ? null : requestedName);
                targetVersion = targetTab.DocumentVersion;
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                if (!closed)
                {
                    busy = false;
                    RefreshUi();
                }
            }
        }

        async Task ApplyAsync()
        {
            if (busy || closed) return;
            var disabledReason = DisabledReason();
            if (disabledReason is not null)
            {
                RefreshUi();
                return;
            }

            busy = true;
            errorText.Text = "";
            RefreshUi();
            try
            {
                var ok = await vm.ApplyChangeSignatureImpactAsync(view.Result);
                if (closed) return;
                if (!ok)
                {
                    invalidationReason = vm.LastWorkspaceEditResult?.Message
                                         ?? (string.IsNullOrWhiteSpace(vm.StatusBarMessage)
                                             ? "应用签名变更失败，未写入任何文件。"
                                             : vm.StatusBarMessage);
                    errorText.Text = invalidationReason;
                    return;
                }

                dialog.Close(true);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                invalidationReason = $"应用签名变更异常：{ex.Message}。已中止，请检查相关文件。";
                errorText.Text = invalidationReason;
            }
            finally
            {
                if (!closed)
                {
                    busy = false;
                    RefreshUi();
                }
            }
        }

        previewButton.Click += async (_, _) => await RecomputeAsync();
        applyButton.Click += async (_, _) => await ApplyAsync();
        closeButton.Click += (_, _) => dialog.Close(false);
        newNameInput.KeyDown += async (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                await RecomputeAsync();
            }
        };
        newNameInput.TextChanged += (_, _) =>
        {
            if (!closed && !busy) RefreshUi();
        };

        var header = new StackPanel { Spacing = 4 };
        header.Children.Add(titleText);
        header.Children.Add(subtitleText);
        header.Children.Add(summaryText);
        header.Children.Add(indexText);
        header.Children.Add(errorText);

        var footerButtons = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock
                {
                    Text = "新参数名",
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                },
                newNameInput,
                previewButton,
                applyButton,
                closeButton
            }
        };
        var footer = new StackPanel
        {
            Spacing = 6,
            [DockPanel.DockProperty] = Dock.Bottom,
            Margin = new Thickness(0, 10, 0, 0),
            Children = { footerButtons, reasonText }
        };

        var entriesScroll = new ScrollViewer
        {
            Content = entriesPanel,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
        var filesScroll = new ScrollViewer
        {
            Content = filesPanel,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
        var leftBorder = new Border
        {
            BorderBrush = BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8),
            Child = entriesScroll
        };
        var rightBorder = new Border
        {
            BorderBrush = BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8),
            Child = filesScroll
        };
        var mainGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("360,*")
        };
        Grid.SetColumn(leftBorder, 0);
        Grid.SetColumn(rightBorder, 1);
        rightBorder.Margin = new Thickness(8, 0, 0, 0);
        mainGrid.Children.Add(leftBorder);
        mainGrid.Children.Add(rightBorder);

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(header, Dock.Top);
        header.Margin = new Thickness(0, 0, 0, 10);
        root.Children.Add(header);
        root.Children.Add(footer);
        root.Children.Add(mainGrid);
        dialog.Content = root;
        RefreshUi();
        dialog.Opened += (_, _) =>
        {
            newNameInput.Focus();
            newNameInput.SelectAll();
        };
        await dialog.ShowDialog<bool>(this);
    }

    private static string CategoryLabel(SignatureImpactCategory category) => category switch
    {
        SignatureImpactCategory.Declaration => "声明",
        SignatureImpactCategory.DirectCall => "直接调用",
        SignatureImpactCategory.UncertainCandidate => "无法确认",
        _ => "不可写"
    };

    private async void OnRunSelectionInSessionRequested()
    {
        if (_vm is null || CodeEditor.Document is not { } document) return;
        if (_vm.ActiveTab is null || !_vm.ActiveTab.IsOld8File || _vm.ActiveTab.IsFormMode)
        {
            _vm.StatusBarMessage = "请先打开一个 .old8 源码文档，再把选区或当前语句发送到解释会话。";
            return;
        }

        var text = document.Text;
        var (anchor, active, hasSelection) = CaptureSelection();
        SessionSnippet snippet;
        if (hasSelection)
        {
            var start = Math.Min(anchor, active);
            var end = Math.Max(anchor, active);
            if (end <= start)
            {
                _vm.StatusBarMessage = "没有可发送的选中代码。";
                return;
            }

            var selected = text[start..end];
            var startLine = document.GetLineByOffset(start).LineNumber - 1;
            snippet = SessionProtocol.ExtractSelectionStatement(selected, startLine);
        }
        else
        {
            var extracted = SessionProtocol.ExtractStatementAtOffset(text, CodeEditor.CaretOffset);
            if (extracted is null)
            {
                _vm.StatusBarMessage = "光标处没有可发送的语句。";
                return;
            }

            snippet = extracted;
        }

        if (!snippet.Complete)
        {
            _vm.StatusBarMessage = $"当前语句不完整：{snippet.Reason ?? "请补全后再发送，或选择完整代码"}";
            return;
        }

        await _vm.RunSnippetInSessionAsync(snippet.Code, snippet.StartLine);
    }

    private void OnCompleteRequested()
    {
        if (_vm is null) return;
        _ = ShowCompletionAsync(includeSnippets: true, triggerKind: 1);
    }

    private void ShowFindPanel() => OpenInDocumentSearchPanel(replaceMode: false);

    private void ShowReplacePanel() => OpenInDocumentSearchPanel(replaceMode: true);

    /// <summary>当前文档查找/替换复用 AvaloniaEdit 原生 SearchPanel（先核对编辑器原生能力后接入）。</summary>
    private void OpenInDocumentSearchPanel(bool replaceMode)
    {
        if (_vm?.ActiveTab is null || _vm.ActiveTab.IsFormMode) return;
        var panel = CodeEditor.SearchPanel;
        if (panel is null) return;
        panel.IsReplaceMode = replaceMode;
        panel.Open();
        if (!CodeEditor.TextArea.Selection.IsEmpty && !CodeEditor.TextArea.Selection.IsMultiline)
        {
            panel.SearchPattern = CodeEditor.TextArea.Selection.GetText();
        }

        Dispatcher.UIThread.Post(panel.Reactivate, DispatcherPriority.Input);
    }

    private void OnGoToLineRequested() => _ = PromptGoToLineAsync();

    private async Task PromptGoToLineAsync()
    {
        if (_vm is null || CodeEditor.Document is not { } document) return;
        if (_vm.ActiveTab is null || _vm.ActiveTab.IsFormMode) return;
        var lineCount = document.LineCount;
        var targetLine = await ShowGoToLineDialogAsync(CodeEditor.TextArea.Caret.Line, lineCount);
        if (targetLine is not { } line) return;
        var clamped = Math.Clamp(line, 1, lineCount);
        var docLine = document.GetLineByNumber(clamped);
        CodeEditor.CaretOffset = docLine.Offset;
        CodeEditor.ScrollTo(clamped, 1);
        FocusCodeEditorCore();
        _vm.StatusBarMessage = $"已跳转到第 {clamped} 行";
    }

    private async Task<int?> ShowGoToLineDialogAsync(int currentLine, int lineCount)
    {
        var dialog = new Window
        {
            Title = "转到行",
            Width = 360,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };

        var input = new TextBox { Text = currentLine.ToString(), FontSize = 13 };
        var error = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };
        if (Application.Current?.TryFindResource("Status.Error", ActualThemeVariant, out var res) == true &&
            res is IBrush errorBrush)
        {
            error.Foreground = errorBrush;
        }

        var okButton = new Button { Content = "跳转", IsDefault = true, MinWidth = 84 };
        var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };

        void TryAccept()
        {
            var parsed = GoToLineNavigation.Parse(input.Text, lineCount);
            if (parsed.Line is null)
            {
                error.Text = parsed.Error ?? "无效的行号";
                error.IsVisible = true;
                input.Focus();
                input.SelectAll();
                return;
            }

            dialog.Close((int?)parsed.Line.Value);
        }

        okButton.Click += (_, _) => TryAccept();
        cancelButton.Click += (_, _) => dialog.Close((int?)null);
        input.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                TryAccept();
            }
            else if (args.Key == Key.Escape)
            {
                args.Handled = true;
                dialog.Close((int?)null);
            }
        };

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = $"输入要跳转的行号（1–{lineCount}）", TextWrapping = TextWrapping.Wrap },
                input,
                error,
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Children = { okButton, cancelButton }
                }
            }
        };
        dialog.Opened += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
        return await dialog.ShowDialog<int?>(this);
    }

    private void CommentSelectedLines() => ApplyLineCommentOperation(comment: true);

    private void UncommentSelectedLines() => ApplyLineCommentOperation(comment: false);

    /// <summary>
    /// 批量注释/取消注释：保持选区方向，整次操作在同一个撤销组内完成（一次撤销恢复）。
    /// </summary>
    private void ApplyLineCommentOperation(bool comment)
    {
        if (_vm is null || CodeEditor.Document is not { } document || CodeEditor.IsReadOnly) return;
        if (_vm.ActiveTab is null || _vm.ActiveTab.IsFormMode) return;
        var (anchor, active, _) = CaptureSelection();
        var result = comment
            ? LineCommentOperations.Comment(document.Text, anchor, active)
            : LineCommentOperations.Uncomment(document.Text, anchor, active);
        if (!result.Changed) return;

        using (document.RunUpdate())
        {
            document.Text = result.Text;
        }

        var newAnchor = ClampDocumentOffset(document, result.AnchorOffset);
        var newActive = ClampDocumentOffset(document, result.ActiveOffset);
        CodeEditor.TextArea.Selection = Selection.Create(CodeEditor.TextArea, newAnchor, newActive);
        CodeEditor.TextArea.Caret.Offset = newActive;
        FocusCodeEditorCore();
    }

    private static int ClampDocumentOffset(TextDocument document, int offset) =>
        Math.Clamp(offset, 0, document.TextLength);

    private void ToggleLineComment()
    {
        if (CodeEditor.Document is null || CodeEditor.IsReadOnly) return;
        var line = CodeEditor.Document.GetLineByNumber(CodeEditor.TextArea.Caret.Line);
        var text = CodeEditor.Document.GetText(line);
        var trimmed = text.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            var idx = text.IndexOf("//", StringComparison.Ordinal);
            var len = idx + 2 < text.Length && text[idx + 2] == ' ' ? 3 : 2;
            CodeEditor.Document.Remove(line.Offset + idx, len);
        }
        else
        {
            var indent = text.Length - trimmed.Length;
            CodeEditor.Document.Insert(line.Offset + indent, "// ");
        }
    }

    private void OnEditorPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
    {
        if (_ideMargin.Bounds.Width <= 0)
        {
            return;
        }

        var point = e.GetPosition(_ideMargin);
        if (point.X < 0 || point.X >= _ideMargin.Bounds.Width ||
            point.Y < 0 || point.Y >= _ideMargin.Bounds.Height)
        {
            _suppressEditorContextMenu = false;
            return;
        }

        var rightPressed = e.GetCurrentPoint(_ideMargin).Properties.IsRightButtonPressed;
        if (rightPressed)
        {
            _suppressEditorContextMenu = true;
            _editorContextMenu?.Close();
        }
        else
        {
            _suppressEditorContextMenu = false;
        }

        _ideMargin.HandlePointerPressed(e);
    }

    private void OnEditorPointerMovedTunnel(object? sender, PointerEventArgs e)
    {
        if (IsInsideIdeMargin(e))
        {
            _ideMargin.HandlePointerMoved(e);
        }
        else
        {
            _ideMargin.HandlePointerExited();
        }
    }

    private void OnEditorPointerExitedTunnel(object? sender, PointerEventArgs e) =>
        _ideMargin.HandlePointerExited();

    private bool IsInsideIdeMargin(PointerEventArgs e)
    {
        if (_ideMargin.Bounds.Width <= 0)
        {
            return false;
        }

        var point = e.GetPosition(_ideMargin);
        return point.X >= 0 && point.X < _ideMargin.Bounds.Width &&
               point.Y >= 0 && point.Y < _ideMargin.Bounds.Height;
    }

    private void ConfigureMargin()
    {
        _ideMargin.BreakpointLookup = line =>
        {
            if (_vm?.ActiveTab is not { } tab) return null;
            var breakpoint = _vm.Debug.Breakpoints.FirstOrDefault(b =>
                string.Equals(b.FilePath, tab.FilePath, StringComparison.OrdinalIgnoreCase) &&
                b.Line == line);
            return breakpoint is null
                ? null
                : new IdeBreakpointMarker(
                    breakpoint.State,
                    breakpoint.Enabled,
                    breakpoint.StatusMessage,
                    breakpoint.ActualLine,
                    breakpoint.FilePath);
        };

        _ideMargin.CanToggleBreakpoint = _ =>
            _vm is { ActiveTab: { IsOld8File: true, IsReadOnly: false } };

        _ideMargin.BreakpointToggleAsync = async line =>
        {
            if (_vm?.ActiveTab is not { } tab) return;
            await _vm.ToggleBreakpointAsync(tab.FilePath, line);
            _ideMargin.InvalidateVisual();
        };

        _ideMargin.BreakpointEnabledChangedAsync = async (line, enabled) =>
        {
            if (_vm?.ActiveTab is not { } tab) return;
            await _vm.SetBreakpointEnabledAsync(tab.FilePath, line, enabled);
            _ideMargin.InvalidateVisual();
        };
        _ideMargin.ShowBreakpointsRequested = FocusBreakpointsList;

        _ideMargin.ScriptLookup = line =>
            _vm?.ActiveTab is { IsProjectConfig: true }
                ? _vm.ProjectScripts.FirstOrDefault(s => s.KeyLine == line)
                : null;

        _ideMargin.RunScriptAsync = async script =>
        {
            if (_vm is not null)
            {
                await _vm.RunProjectScriptAsync(script);
            }
        };

        _ideMargin.TestLookup = line =>
            _vm?.ActiveTab is { IsOld8File: true } tab
                ? _vm.GetTestsForFileLine(tab.FilePath, line)
                : [];
        _ideMargin.RunTestCaseAsync = async row =>
        {
            if (_vm is null) return;
            await _vm.RunTestCaseAsync(row);
            _ideMargin.InvalidateVisual();
        };
        _ideMargin.DebugTestCaseAsync = async row =>
        {
            if (_vm is null) return;
            await _vm.DebugTestCaseAsync(row);
            _ideMargin.InvalidateVisual();
        };
        _ideMargin.JumpToTestCaseAsync = async row =>
        {
            if (_vm is null) return;
            await _vm.JumpToTestCaseAsync(row);
            _ideMargin.InvalidateVisual();
        };
    }

    private async void OnBreakpointToggleEnabledClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null ||
            sender is not MenuItem { DataContext: BreakpointItemViewModel breakpoint })
        {
            return;
        }

        await _vm.SetBreakpointEnabledAsync(breakpoint.FilePath, breakpoint.Line, !breakpoint.Enabled);
        _ideMargin.InvalidateVisual();
    }

    private async void OnBreakpointRemoveClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null ||
            sender is not MenuItem { DataContext: BreakpointItemViewModel breakpoint })
        {
            return;
        }

        await _vm.RemoveBreakpointAsync(breakpoint.FilePath, breakpoint.Line);
        _ideMargin.InvalidateVisual();
    }

    private async void OnBreakpointAdvancedEditClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null ||
            sender is not MenuItem { DataContext: BreakpointItemViewModel breakpoint })
        {
            return;
        }

        var edit = await ShowBreakpointAdvancedEditDialogAsync(breakpoint, _vm.DebugCapabilities);
        if (edit is null)
        {
            return;
        }

        if (await _vm.ApplyBreakpointAdvancedEditAsync(breakpoint, edit))
        {
            _vm.StatusBarMessage = $"{breakpoint.FileName}:{breakpoint.Line} 断点配置已更新";
        }

        _ideMargin.InvalidateVisual();
    }

    private async Task<BreakpointAdvancedEdit?> ShowBreakpointAdvancedEditDialogAsync(
        BreakpointItemViewModel breakpoint,
        DapCapabilities? capabilities)
    {
        var dialog = new Window
        {
            Title = "编辑断点条件",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };
        var panel = new StackPanel { Margin = new Thickness(18), Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = $"{breakpoint.FileName}:{breakpoint.Line}",
            FontWeight = FontWeight.SemiBold,
            FontSize = 13
        });

        TextBox AddField(string title, string? initial, BreakpointAdvancedField field, string? placeholder)
        {
            var canEdit = BreakpointEditRules.CanEdit(capabilities, field);
            panel.Children.Add(new TextBlock { Text = title, FontSize = 12, Foreground = Brushes.Gray });
            var box = new TextBox
            {
                Text = initial ?? "",
                PlaceholderText = placeholder ?? "",
                IsEnabled = canEdit,
                FontSize = 13
            };
            if (!canEdit)
            {
                ToolTip.SetTip(box, BreakpointEditRules.DisabledReason(capabilities, field));
                panel.Children.Add(new TextBlock
                {
                    Text = BreakpointEditRules.DisabledReason(capabilities, field),
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.Parse("#B07A1F"))
                });
            }

            panel.Children.Add(box);
            return box;
        }

        var conditionBox = AddField("条件表达式", breakpoint.Condition, BreakpointAdvancedField.Condition,
            "留空表示不启用条件（例如 i == 3）");
        var hitBox = AddField("命中次数", breakpoint.HitCondition, BreakpointAdvancedField.HitCondition,
            "留空表示每次命中；支持 5、%2、>=3");
        var logBox = AddField("日志消息", breakpoint.LogMessage, BreakpointAdvancedField.LogMessage,
            "留空表示不启用日志断点");
        var errorText = new TextBlock
        {
            IsVisible = false,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#D64545"))
        };
        panel.Children.Add(errorText);

        var buttons = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8
        };
        var save = new Button { Content = "保存", IsDefault = true, MinWidth = 84 };
        var cancel = new Button { Content = "取消", IsCancel = true, MinWidth = 72 };
        void TrySave()
        {
            if (!BreakpointEditRules.TryValidate(
                    conditionBox.Text,
                    hitBox.Text,
                    logBox.Text,
                    out var error))
            {
                errorText.Text = error ?? "断点条件无效。";
                errorText.IsVisible = true;
                return;
            }

            dialog.Close(new BreakpointAdvancedEdit(
                BreakpointEditRules.NormalizeOptional(conditionBox.Text),
                BreakpointEditRules.NormalizeOptional(hitBox.Text),
                BreakpointEditRules.NormalizeOptional(logBox.Text)));
        }

        save.Click += (_, _) => TrySave();
        cancel.Click += (_, _) => dialog.Close((BreakpointAdvancedEdit?)null);
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                args.Handled = true;
                dialog.Close((BreakpointAdvancedEdit?)null);
            }
        };

        return await dialog.ShowDialog<BreakpointAdvancedEdit?>(this);
    }

    private void OnShowBreakpointsClicked(object? sender, RoutedEventArgs e) => FocusBreakpointsList();

    private async void OnEnableAllBreakpointsClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        await _vm.SetAllBreakpointsEnabledAsync(true);
        _ideMargin.InvalidateVisual();
    }

    private async void OnDisableAllBreakpointsClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        await _vm.SetAllBreakpointsEnabledAsync(false);
        _ideMargin.InvalidateVisual();
    }

    private async void OnRemoveAllBreakpointsClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || _vm.Debug.Breakpoints.Count == 0) return;
        var count = _vm.Debug.Breakpoints.Count;
        if (!await ShowConfirmDialogAsync(
                "删除所有断点",
                $"将从列表和当前调试会话中移除全部 {count} 个断点；此操作不能撤销，断点配置也会一并清除。",
                "删除全部"))
        {
            return;
        }

        await _vm.RemoveAllBreakpointsAsync();
        _ideMargin.InvalidateVisual();
    }

    private async void OnBreakpointListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm is null || BreakpointsList.SelectedItem is not BreakpointItemViewModel breakpoint) return;
        await _vm.JumpToBreakpointAsync(breakpoint);
    }

    private void FocusBreakpointsList()
    {
        BreakpointsList.BringIntoView();
        BreakpointsList.Focus();
    }

    private async Task<bool> ConfirmSaveAndRunAsync(string scriptLabel)
    {
        var confirmed = false;
        var dialog = new Window
        {
            Title = "保存并运行",
            Width = 440,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };

        var message = new TextBlock
        {
            Text = $"项目配置有未保存的修改。\n先保存配置再运行脚本 “{scriptLabel}” 吗？",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        };

        var saveButton = new Button { Content = "保存并运行", IsDefault = true, MinWidth = 92 };
        var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };
        saveButton.Click += (_, _) =>
        {
            confirmed = true;
            dialog.Close();
        };
        cancelButton.Click += (_, _) => dialog.Close();

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 4,
            Children =
            {
                message,
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Children = { saveButton, cancelButton }
                }
            }
        };

        await dialog.ShowDialog(this);
        return confirmed;
    }

    private async Task<bool> ConfirmSaveDirtyFilesAsync(IReadOnlyList<string> dirtyFiles)
    {
        var confirmed = false;
        var dialog = new Window
        {
            Title = "保存未保存的修改",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };

        var fileList = string.Join("\n", dirtyFiles.Take(8).Select(f => $"• {f}"));
        if (dirtyFiles.Count > 8) fileList += $"\n… 另有 {dirtyFiles.Count - 8} 个文件";
        var message = new TextBlock
        {
            Text = $"以下文件有未保存的修改，启动前是否一并保存？\n\n{fileList}",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        };

        var saveButton = new Button { Content = "保存并启动", IsDefault = true, MinWidth = 96 };
        var cancelButton = new Button { Content = "取消启动", IsCancel = true, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) };
        saveButton.Click += (_, _) =>
        {
            confirmed = true;
            dialog.Close();
        };
        cancelButton.Click += (_, _) => dialog.Close();

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 4,
            Children =
            {
                message,
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Children = { saveButton, cancelButton }
                }
            }
        };

        await dialog.ShowDialog(this);
        return confirmed;
    }

    private async Task<bool> ConfirmWorkspaceEditAsync(IReadOnlyList<WorkspaceEditPreviewItem> previews)
    {
        var confirmed = false;
        var dialog = new Window
        {
            Title = $"确认多文件编辑（{previews.Count} 个文件）",
            Width = 780,
            Height = 580,
            MinWidth = 560,
            MinHeight = 360,
            CanResize = true,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };

        var filesPanel = new StackPanel { Spacing = 10 };
        for (var index = 0; index < previews.Count; index++)
        {
            var item = previews[index];
            var conflict = string.IsNullOrWhiteSpace(item.Conflict) ? null : $"冲突：{item.Conflict}";
            var status = (item.IsOpen ? "打开文档" : "磁盘文件") + (item.IsDirty ? "（未保存）" : "");
            var header = new StackPanel { Spacing = 2 };
            header.Children.Add(new TextBlock
            {
                Text = $"{index + 1}. {item.FilePath}（{item.EditCount} 处编辑 · {status}）",
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            if (conflict is not null)
            {
                header.Children.Add(new TextBlock
                {
                    Text = conflict,
                    Foreground = Brushes.OrangeRed,
                    FontWeight = FontWeight.SemiBold
                });
            }

            header.Children.Add(new TextBlock
            {
                Text = item.Summary,
                Foreground = Brushes.Gray,
                TextWrapping = TextWrapping.Wrap
            });

            var diff = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = new Avalonia.Media.FontFamily("Menlo, Consolas, monospace"),
                FontSize = 12,
                MaxHeight = 220,
                Text = item.DiffText
            };
            filesPanel.Children.Add(new Border
            {
                BorderBrush = BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10),
                Child = new StackPanel
                {
                    Spacing = 6,
                    Children = { header, diff }
                }
            });
        }

        var summary = new TextBlock
        {
            Text = previews.Any(item => !string.IsNullOrWhiteSpace(item.Conflict))
                ? $"共 {previews.Count} 个文件将被修改，其中包含冲突；确认前会重新核对全部目标快照。"
                : $"以下 {previews.Count} 个文件将被一并修改；提交前会重新核对全部目标快照，任一目标变化即整组中止，请确认：",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };

        var applyButton = new Button { Content = "应用更改", IsDefault = true, MinWidth = 92 };
        var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };
        applyButton.Click += (_, _) =>
        {
            confirmed = true;
            dialog.Close();
        };
        cancelButton.Click += (_, _) => dialog.Close();

        dialog.Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                new StackPanel
                {
                    [DockPanel.DockProperty] = Dock.Bottom,
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Margin = new Thickness(0, 10, 0, 0),
                    Children = { applyButton, cancelButton }
                },
                summary,
                new ScrollViewer
                {
                    Content = filesPanel,
                    VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
                }
            }
        };

        await dialog.ShowDialog(this);
        return confirmed;
    }

    private async Task<string?> ChooseDebugBackendForIlAsync()
    {
        string? chosen = null;
        var dialog = new Window
        {
            Title = "IL 模式源码调试",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };

        var message = new TextBlock
        {
            Text = "当前运行模式为 IL，IL 运行不会停在源码断点。\n请选择本次临时调试后端（不改变默认 IL 模式），或取消：",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        };

        var vmButton = new Button { Content = "使用 VM 临时调试", IsDefault = true, MinWidth = 126 };
        var interpreterButton = new Button { Content = "使用解释模式临时调试", MinWidth = 146, Margin = new Thickness(8, 0, 0, 0) };
        var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 70, Margin = new Thickness(8, 0, 0, 0) };
        vmButton.Click += (_, _) =>
        {
            chosen = "vm";
            dialog.Close();
        };
        interpreterButton.Click += (_, _) =>
        {
            chosen = "interpreter";
            dialog.Close();
        };
        cancelButton.Click += (_, _) => dialog.Close();

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 4,
            Children =
            {
                message,
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Children = { vmButton, interpreterButton, cancelButton }
                }
            }
        };

        await dialog.ShowDialog(this);
        return chosen;
    }

    private void OnNavigationRestore(NavigationLocation location)
    {
        if (_vm?.ActiveTab is not { } tab || CodeEditor.Document is not { } document) return;
        if (!string.Equals(tab.FilePath, location.FilePath, StringComparison.OrdinalIgnoreCase)) return;
        var selection = location.Selection;
        if (selection is null) return;
        var start = SelectionOffset(document, selection.StartLine, selection.StartColumn);
        var end = SelectionOffset(document, selection.EndLine, selection.EndColumn);
        if (end < start) (start, end) = (end, start);
        if (end == start)
        {
            CodeEditor.CaretOffset = start;
        }
        else
        {
            CodeEditor.Select(start, end - start);
        }

        FocusCodeEditorCore();
    }

    private static int SelectionOffset(TextDocument document, int line, int column)
    {
        if (document.LineCount <= 0) return 0;
        var lineNumber = Math.Clamp(line, 1, document.LineCount);
        var docLine = document.GetLineByNumber(lineNumber);
        return Math.Clamp(docLine.Offset + Math.Max(0, column - 1), docLine.Offset, docLine.EndOffset);
    }

    private async Task<NavigationLocation?> ChooseNavigationLocationAsync(IReadOnlyList<NavigationLocation> locations)
    {
        if (locations.Count == 0) return null;
        NavigationLocation? chosen = null;
        var list = new ListBox
        {
            ItemsSource = locations.Select((location, index) =>
                $"{index + 1}. {Path.GetFileName(location.FilePath)}:{location.Line}:{location.Column}  {location.FilePath}").ToList(),
            MaxHeight = 260,
            MinHeight = 160
        };
        list.SelectedIndex = 0;

        var dialog = new Window
        {
            Title = locations.Count == 2 ? "选择位置（2 处）" : $"选择位置（{locations.Count} 处）",
            Width = 560,
            Height = 380,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background,
            Content = new DockPanel
            {
                Margin = new Thickness(16),
                Children =
                {
                    new StackPanel
                    {
                        [DockPanel.DockProperty] = Dock.Bottom,
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Margin = new Thickness(0, 10, 0, 0),
                        Children =
                        {
                            new Button { Content = "跳转", IsDefault = true, MinWidth = 80 },
                            new Button { Content = "取消", IsCancel = true, MinWidth = 72 }
                        }
                    },
                    new TextBlock
                    {
                        [DockPanel.DockProperty] = Dock.Top,
                        Text = $"找到 {locations.Count} 个候选位置，请选择后再跳转（Esc 取消）：",
                        Margin = new Thickness(0, 0, 0, 8)
                    },
                    list
                }
            }
        };
        var buttons = ((StackPanel)((DockPanel)dialog.Content!).Children[0]).Children;
        ((Button)buttons[0]).Click += (_, _) =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < locations.Count)
            {
                chosen = locations[list.SelectedIndex];
            }

            dialog.Close();
        };
        ((Button)buttons[1]).Click += (_, _) => dialog.Close();
        list.DoubleTapped += (_, _) =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < locations.Count)
            {
                chosen = locations[list.SelectedIndex];
            }

            dialog.Close();
        };
        await dialog.ShowDialog(this);
        return chosen;
    }

    private void OnReferenceSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox { SelectedItem: ReferenceItemViewModel item }) return;
        _ = _vm.OpenReferenceAsync(item);
    }

    private void OnHierarchyNodeExpanded(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var treeItem = e.Source as TreeViewItem
            ?? (e.Source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true);
        if (treeItem?.DataContext is HierarchyNodeViewModel node)
        {
            _ = _vm.ExpandHierarchyNodeAsync(node);
        }
    }

    private async void OnHierarchyTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is HierarchyNodeViewModel { IsPlaceholder: false } node)
        {
            e.Handled = true;
            await _vm.JumpToHierarchyNodeAsync(node);
        }
    }

    private async void OnHierarchyTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null || sender is not TreeView tv || e.Key != Key.Enter) return;
        if (tv.SelectedItem is HierarchyNodeViewModel { IsPlaceholder: false } node)
        {
            e.Handled = true;
            await _vm.JumpToHierarchyNodeAsync(node);
        }
    }

    private void OnNavigateToLocation(string filePath, int line, int column)
    {
        if (_vm?.ActiveTab is { IsFormMode: true } formTab)
        {
            formTab.IsFormMode = false;
        }

        if (CodeEditor.Document is null || line <= 0) return;
        var clampedLine = Math.Clamp(line, 1, CodeEditor.Document.LineCount);
        var docLine = CodeEditor.Document.GetLineByNumber(clampedLine);
        var clampedCol = Math.Clamp(column - 1, 0, docLine.Length);
        CodeEditor.CaretOffset = docLine.Offset + clampedCol;
        CodeEditor.ScrollTo(clampedLine, clampedCol + 1);
        FocusCodeEditorCore();
    }

    private void OnEnvRowValueCommit(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: EnvFormRow row }) row.CommitValue();
    }

    private void OnEnvRowKeyCommit(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: EnvFormRow row }) row.CommitKey();
    }

    private void OnProjectScriptRowNameCommit(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: ProjectScriptFormRow row }) row.CommitName();
    }

    private void OnProjectEnvRowKeyCommit(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: ProjectEnvVariableRow row }) row.CommitKey();
    }

    private async void OnSaveAsClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm?.ActiveTab is not { } tab) return;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "另存为",
            SuggestedFileName = tab.Title,
            DefaultExtension = Path.GetExtension(tab.FilePath).TrimStart('.'),
            FileTypeChoices =
            [
                new FilePickerFileType("Old8Lang 源码") { Patterns = ["*.old8"] },
                new FilePickerFileType("环境文件") { Patterns = [".env*", "*.env"] },
                new FilePickerFileType("所有文件") { Patterns = ["*"] }
            ]
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await _vm.SaveActiveDocumentAsAsync(path);
        }
    }

    private async void OnOpenFileClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "打开 Old8Lang 文件",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Old8Lang 源码") { Patterns = ["*.old8", "*.ol"] },
                new FilePickerFileType("所有文件") { Patterns = ["*"] }
            ]
        });

        foreach (var f in files)
        {
            var path = f.TryGetLocalPath();
            if (!string.IsNullOrEmpty(path))
            {
                await _vm.OpenFileAsync(path);
            }
        }
    }

    private async void OnOpenFolderClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "打开 Old8Lang 项目或文件夹",
            AllowMultiple = false
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await _vm.OpenFolderAsync(path);
        }
    }

    private async void OnExportO8cClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出 VM 字节码 (.o8c)",
            SuggestedFileName = "output.o8c",
            DefaultExtension = "o8c"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await _vm.ExportO8cAsync(path);
        }
    }

    private async void OnExportIlTextClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var text = _vm.Artifact.ExportIlAsText();
        if (string.IsNullOrEmpty(text)) return;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出 IL 反汇编文本",
            SuggestedFileName = "disassembly.il.txt",
            DefaultExtension = "txt"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await File.WriteAllTextAsync(path, text);
            _vm.StatusBarMessage = $"已导出 IL 文本：{path}";
        }
    }

    private async void OnExportIlJsonClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var json = _vm.Artifact.ExportIlAsJson();
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出 IL 结构化 JSON",
            SuggestedFileName = "disassembly.il.json",
            DefaultExtension = "json"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await File.WriteAllTextAsync(path, json);
            _vm.StatusBarMessage = $"已导出 IL JSON：{path}";
        }
    }

    private async void OnTabBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm is null) return;
        if (e.GetCurrentPoint(OpenTabsListBox).Properties.PointerUpdateKind != PointerUpdateKind.MiddleButtonPressed)
        {
            return;
        }

        if (e.Source is Visual source)
        {
            var listBoxItem = source.FindAncestorOfType<ListBoxItem>(includeSelf: true);
            if (listBoxItem?.DataContext is DocumentTabViewModel tab)
            {
                e.Handled = true;
                await _vm.CloseTabAsync(tab);
            }
        }
    }

    private void OnTabBarPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        var scrollViewer = OpenTabsListBox.FindDescendantOfType<ScrollViewer>();
        if (scrollViewer is not null)
        {
            // 仅允许水平滚动：将纵向滚轮映射为横向滚动，彻底阻止标签栏上下滑动
            var deltaX = Math.Abs(e.Delta.X) > 0.001 ? e.Delta.X : e.Delta.Y;
            if (Math.Abs(deltaX) > 0.001)
            {
                var nextX = Math.Clamp(
                    scrollViewer.Offset.X - deltaX * 48,
                    0,
                    Math.Max(0, scrollViewer.Extent.Width - scrollViewer.Viewport.Width));
                scrollViewer.Offset = new Vector(nextX, 0);
            }
        }

        e.Handled = true;
    }

    private async void OnFileTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is FileTreeNode { IsDirectory: false } node)
        {
            await _vm.OpenFileAsync(node.FullPath);
        }
    }

    private void OnFileTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint(ProjectFileTree).Properties;
        if (props.PointerUpdateKind != PointerUpdateKind.RightButtonPressed)
        {
            return;
        }

        if (e.Source is Visual source)
        {
            var treeItem = source.FindAncestorOfType<TreeViewItem>(includeSelf: true);
            if (treeItem?.DataContext is FileTreeNode node)
            {
                _contextMenuTargetNode = node;
                ProjectFileTree.SelectedItem = node;
                return;
            }
        }

        _contextMenuTargetNode = null;
    }

    private void OnFileTreeContextMenuOpening(object? sender, CancelEventArgs e)
    {
        if (_vm is null)
        {
            e.Cancel = true;
            return;
        }

        var node = _contextMenuTargetNode;
        var hasWorkspace = !string.IsNullOrWhiteSpace(_vm.WorkspaceRootDirectory);
        if (node is null && !hasWorkspace)
        {
            e.Cancel = true;
            return;
        }

        var isFile = node is { IsDirectory: false };
        var isOld8File = isFile && DocumentClassifier.IsOld8Source(node!.FullPath);
        var isRoot = node is not null && _vm.IsWorkspaceRoot(node.FullPath);

        FileTreeMenuNew.IsEnabled = node is not null || hasWorkspace;
        FileTreeMenuOpen.IsVisible = isFile;
        FileTreeMenuRun.IsVisible = isOld8File;

        var canModify = node is not null && !isRoot;
        FileTreeMenuEditSep.IsVisible = node is not null;
        FileTreeMenuRename.IsVisible = node is not null;
        FileTreeMenuRename.IsEnabled = canModify;
        FileTreeMenuDelete.IsVisible = node is not null;
        FileTreeMenuDelete.IsEnabled = canModify;

        FileTreeMenuCopySep.IsVisible = node is not null || hasWorkspace;
        FileTreeMenuCopyPath.IsVisible = node is not null || hasWorkspace;
        FileTreeMenuReveal.IsVisible = node is not null || hasWorkspace;
        FileTreeMenuReveal.Header = OperatingSystem.IsMacOS()
            ? "在访达中显示"
            : OperatingSystem.IsWindows()
                ? "在文件资源管理器中显示"
                : "在文件管理器中显示";
    }

    private async void OnFileTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null || ProjectFileTree.SelectedItem is not FileTreeNode node) return;

        if (e.Key == Key.F2 && !_vm.IsWorkspaceRoot(node.FullPath))
        {
            e.Handled = true;
            await PromptRenameNodeAsync(node);
        }
        else if (e.Key is Key.Delete or Key.Back && e.KeyModifiers == KeyModifiers.None && !_vm.IsWorkspaceRoot(node.FullPath))
        {
            e.Handled = true;
            await PromptDeleteNodeAsync(node);
        }
        else if (e.Key == Key.Enter && !node.IsDirectory)
        {
            e.Handled = true;
            await _vm.OpenFileAsync(node.FullPath);
        }
    }

    private string? ResolveTargetDirectoryForNewItem(bool preferSelectedNode)
    {
        if (_vm is null) return null;
        var node = preferSelectedNode
            ? _contextMenuTargetNode ?? ProjectFileTree.SelectedItem as FileTreeNode
            : ProjectFileTree.SelectedItem as FileTreeNode;

        if (node is not null)
        {
            return node.IsDirectory
                ? node.FullPath
                : Path.GetDirectoryName(node.FullPath);
        }

        return _vm.WorkspaceRootDirectory;
    }

    private async void OnFileTreeToolbarNewOld8FileClicked(object? sender, RoutedEventArgs e)
    {
        await PromptCreateFileAsync(ResolveTargetDirectoryForNewItem(preferSelectedNode: false), autoAppendOld8: true);
    }

    private async void OnFileTreeToolbarNewFolderClicked(object? sender, RoutedEventArgs e)
    {
        await PromptCreateDirectoryAsync(ResolveTargetDirectoryForNewItem(preferSelectedNode: false));
    }

    private async void OnFileTreeNewOld8FileClicked(object? sender, RoutedEventArgs e)
    {
        await PromptCreateFileAsync(ResolveTargetDirectoryForNewItem(preferSelectedNode: true), autoAppendOld8: true);
    }

    private async void OnFileTreeNewPlainFileClicked(object? sender, RoutedEventArgs e)
    {
        await PromptCreateFileAsync(ResolveTargetDirectoryForNewItem(preferSelectedNode: true), autoAppendOld8: false);
    }

    private async void OnFileTreeNewFolderClicked(object? sender, RoutedEventArgs e)
    {
        await PromptCreateDirectoryAsync(ResolveTargetDirectoryForNewItem(preferSelectedNode: true));
    }

    private async void OnFileTreeOpenClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || _contextMenuTargetNode is not { IsDirectory: false } node) return;
        await _vm.OpenFileAsync(node.FullPath);
    }

    private async void OnFileTreeRunClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || _contextMenuTargetNode is not { IsDirectory: false } node) return;
        await _vm.RunFileAsync(node.FullPath);
    }

    private async void OnFileTreeRenameClicked(object? sender, RoutedEventArgs e)
    {
        if (_contextMenuTargetNode is { } node)
        {
            await PromptRenameNodeAsync(node);
        }
    }

    private async void OnFileTreeDeleteClicked(object? sender, RoutedEventArgs e)
    {
        if (_contextMenuTargetNode is { } node)
        {
            await PromptDeleteNodeAsync(node);
        }
    }

    private async void OnFileTreeCopyAbsolutePathClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var path = _contextMenuTargetNode?.FullPath ?? _vm.WorkspaceRootDirectory;
        if (string.IsNullOrWhiteSpace(path) || Clipboard is null) return;
        await Clipboard.SetTextAsync(path);
        _vm.StatusBarMessage = $"已复制绝对路径：{path}";
    }

    private async void OnFileTreeCopyRelativePathClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var path = _contextMenuTargetNode?.FullPath ?? _vm.WorkspaceRootDirectory;
        if (string.IsNullOrWhiteSpace(path) || Clipboard is null) return;
        var rel = _vm.GetRelativePath(path);
        await Clipboard.SetTextAsync(rel);
        _vm.StatusBarMessage = $"已复制相对路径：{rel}";
    }

    private async void OnFileTreeCopyNameClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var path = _contextMenuTargetNode?.FullPath ?? _vm.WorkspaceRootDirectory;
        if (string.IsNullOrWhiteSpace(path) || Clipboard is null) return;
        var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        await Clipboard.SetTextAsync(name);
        _vm.StatusBarMessage = $"已复制名称：{name}";
    }

    private void OnFileTreeRevealInOsClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var target = _contextMenuTargetNode?.FullPath ?? _vm.WorkspaceRootDirectory;
        if (string.IsNullOrWhiteSpace(target)) return;

        try
        {
            if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo("open", $"-R \"{target}\"") { UseShellExecute = false });
            }
            else if (OperatingSystem.IsWindows())
            {
                var args = File.Exists(target) ? $"/select,\"{target}\"" : $"\"{target}\"";
                Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = false });
            }
            else
            {
                var dir = File.Exists(target) ? Path.GetDirectoryName(target) ?? target : target;
                Process.Start(new ProcessStartInfo("xdg-open", $"\"{dir}\"") { UseShellExecute = false });
            }
        }
        catch (Exception ex)
        {
            _vm.StatusBarMessage = $"无法在系统文件管理器中打开：{ex.Message}";
        }
    }

    private void OnFileTreeCollapseAllClicked(object? sender, RoutedEventArgs e)
    {
        foreach (var item in ProjectFileTree.GetVisualDescendants().OfType<TreeViewItem>())
        {
            item.IsExpanded = false;
        }
    }

    private async Task PromptCreateFileAsync(string? targetDirectory, bool autoAppendOld8)
    {
        if (_vm is null) return;
        if (string.IsNullOrWhiteSpace(targetDirectory))
        {
            _vm.StatusBarMessage = "请先打开一个项目或文件夹再新建文件。";
            return;
        }

        var relDir = _vm.GetRelativePath(targetDirectory);
        var title = autoAppendOld8 ? "新建 Old8Lang 文件" : "新建文件";
        var placeholder = autoAppendOld8 ? "例如 helper.old8 或 utils/math（自动补全 .old8）" : "例如 README.md 或 config.json";

        await ShowInputPromptDialogAsync(
            title: title,
            subtitle: $"目标目录：{relDir}",
            initialValue: string.Empty,
            placeholder: placeholder,
            confirmLabel: "创建",
            selectStemOnly: false,
            onConfirmAsync: async input =>
            {
                await _vm.CreateFileInWorkspaceAsync(targetDirectory, input, autoAppendOld8Extension: autoAppendOld8);
            });
    }

    private async Task PromptCreateDirectoryAsync(string? targetDirectory)
    {
        if (_vm is null) return;
        if (string.IsNullOrWhiteSpace(targetDirectory))
        {
            _vm.StatusBarMessage = "请先打开一个项目或文件夹再新建目录。";
            return;
        }

        var relDir = _vm.GetRelativePath(targetDirectory);
        await ShowInputPromptDialogAsync(
            title: "新建目录",
            subtitle: $"目标目录：{relDir}",
            initialValue: string.Empty,
            placeholder: "例如 models 或 src/utils",
            confirmLabel: "创建",
            selectStemOnly: false,
            onConfirmAsync: input =>
            {
                _vm.CreateDirectoryInWorkspace(targetDirectory, input);
                return Task.CompletedTask;
            });
    }

    private async Task PromptRenameNodeAsync(FileTreeNode node)
    {
        if (_vm is null || _vm.IsWorkspaceRoot(node.FullPath)) return;

        await ShowInputPromptDialogAsync(
            title: node.IsDirectory ? "重命名目录" : "重命名文件",
            subtitle: $"当前路径：{_vm.GetRelativePath(node.FullPath)}",
            initialValue: node.Name,
            placeholder: "输入新名称...",
            confirmLabel: "重命名",
            selectStemOnly: !node.IsDirectory,
            onConfirmAsync: async input =>
            {
                await _vm.RenameWorkspaceNodeAsync(node.FullPath, input);
            });
    }

    private async Task PromptDeleteNodeAsync(FileTreeNode node)
    {
        if (_vm is null || _vm.IsWorkspaceRoot(node.FullPath)) return;

        var kindLabel = node.IsDirectory ? "目录及其所有子项" : "文件";
        var confirmed = await ShowConfirmDialogAsync(
            title: node.IsDirectory ? "删除目录" : "删除文件",
            message: $"确定要删除{kindLabel} “{node.Name}” 吗？\n路径：{_vm.GetRelativePath(node.FullPath)}\n\n此操作将直接从磁盘移除，无法撤销。",
            confirmLabel: "删除");

        if (!confirmed) return;

        try
        {
            await _vm.DeleteWorkspaceNodeAsync(node.FullPath);
        }
        catch (Exception ex)
        {
            _vm.StatusBarMessage = $"删除失败：{ex.Message}";
        }
    }

    private async Task ShowInputPromptDialogAsync(
        string title,
        string subtitle,
        string initialValue,
        string placeholder,
        string confirmLabel,
        bool selectStemOnly,
        Func<string, Task> onConfirmAsync)
    {
        var inputBox = new TextBox
        {
            Text = initialValue,
            PlaceholderText = placeholder,
            FontSize = 13
        };

        var errorText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = Application.Current?.FindResource("Status.Error") as IBrush ?? Brushes.IndianRed,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };

        var cancelBtn = new Button { Content = "取消" };
        cancelBtn.Classes.Add("xcode-subtle-btn");

        var confirmBtn = new Button { Content = confirmLabel };
        confirmBtn.Classes.Add("xcode-accent-btn");
        confirmBtn.Classes.Add("edge-dialog-corner");

        var buttonRow = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancelBtn, confirmBtn }
        };

        var contentStack = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(18, 16),
            Children =
            {
                new TextBlock
                {
                    Text = title,
                    FontSize = 14,
                    FontWeight = FontWeight.SemiBold
                },
                new TextBlock
                {
                    Text = subtitle,
                    FontSize = 11.5,
                    Foreground = Application.Current?.FindResource("Text.Muted") as IBrush ?? Brushes.Gray,
                    TextTrimming = TextTrimming.CharacterEllipsis
                },
                inputBox,
                errorText,
                buttonRow
            }
        };

        var dialog = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = Application.Current?.FindResource("Surface.Popup") as IBrush ?? Background,
            Content = contentStack
        };

        async Task TrySubmitAsync()
        {
            var value = inputBox.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(value))
            {
                errorText.Text = "名称不能为空。";
                errorText.IsVisible = true;
                return;
            }

            try
            {
                await onConfirmAsync(value);
                dialog.Close();
            }
            catch (Exception ex)
            {
                errorText.Text = ex.Message;
                errorText.IsVisible = true;
            }
        }

        cancelBtn.Click += (_, _) => dialog.Close();
        confirmBtn.Click += async (_, _) => await TrySubmitAsync();
        inputBox.KeyDown += async (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                await TrySubmitAsync();
            }
            else if (args.Key == Key.Escape)
            {
                args.Handled = true;
                dialog.Close();
            }
        };

        dialog.Opened += (_, _) =>
        {
            inputBox.Focus();
            if (!string.IsNullOrEmpty(initialValue))
            {
                var selectEnd = selectStemOnly
                    ? Path.GetFileNameWithoutExtension(initialValue).Length
                    : initialValue.Length;
                if (selectEnd <= 0) selectEnd = initialValue.Length;
                inputBox.SelectionStart = 0;
                inputBox.SelectionEnd = selectEnd;
            }
        };

        await dialog.ShowDialog(this);
    }

    private async Task<bool> ShowConfirmDialogAsync(string title, string message, string confirmLabel)
    {
        var result = false;

        var cancelBtn = new Button { Content = "取消" };
        cancelBtn.Classes.Add("xcode-subtle-btn");

        var confirmBtn = new Button { Content = confirmLabel };
        confirmBtn.Classes.Add("xcode-accent-btn");
        confirmBtn.Classes.Add("edge-dialog-corner");

        var buttonRow = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancelBtn, confirmBtn }
        };

        var dialog = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = Application.Current?.FindResource("Surface.Popup") as IBrush ?? Background,
            Content = new StackPanel
            {
                Spacing = 12,
                Margin = new Thickness(18, 16),
                Children =
                {
                    new TextBlock
                    {
                        Text = title,
                        FontSize = 14,
                        FontWeight = FontWeight.SemiBold
                    },
                    new TextBlock
                    {
                        Text = message,
                        FontSize = 12.5,
                        TextWrapping = TextWrapping.Wrap
                    },
                    buttonRow
                }
            }
        };

        cancelBtn.Click += (_, _) => dialog.Close();
        confirmBtn.Click += (_, _) =>
        {
            result = true;
            dialog.Close();
        };
        dialog.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                args.Handled = true;
                dialog.Close();
            }
        };

        await dialog.ShowDialog(this);
        return result;
    }

    private async void OnOutlineSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm?.ActiveTab is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is LspDocumentSymbol sym)
        {
            await _vm.JumpToSourceAsync(_vm.ActiveTab.FilePath, sym.SelectionRange.Start.Line + 1, sym.SelectionRange.Start.Character + 1);
        }
    }

    private async void OnSearchMatchSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is TextSearchMatch match)
        {
            await _vm.JumpToSourceAsync(match.FilePath, match.Line, match.Column + 1);
        }
    }

    private async void OnAstNodeSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm?.ActiveTab is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is AstTreeItemViewModel { Location: { } loc })
        {
            await _vm.JumpToSourceAsync(loc.FilePath ?? _vm.ActiveTab.FilePath, loc.Line, loc.Column + 1);
        }
    }

    private async void OnVmInstructionSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is VmInstructionDto { HasSourceMapping: true } inst)
        {
            await _vm.JumpToSourceAsync(inst.SourceFile, inst.SourceLine, inst.SourceColumn + 1);
        }
    }

    private async void OnIlInstructionSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is IlInstructionDto { HasSourceMapping: true } inst)
        {
            await _vm.JumpToSourceAsync(inst.SourceFile, inst.SourceLine, inst.SourceColumn + 1);
        }
    }

    private async void OnProblemSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is ProblemItemViewModel p)
        {
            await _vm.JumpToSourceAsync(p.FilePath, p.Line, p.Column);
        }
    }

    private async void OnTestCaseSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is TestCaseRowViewModel testCase && testCase.Line > 0)
        {
            await _vm.JumpToSourceAsync(testCase.FilePath, testCase.Line, testCase.Column + 1);
        }
    }

    private async void OnDebugFrameSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is DapStackFrame frame)
        {
            await _vm.SelectDebugFrameAsync(frame);
        }
    }

    private async void OnProfiledFunctionSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is FunctionBarItem item)
        {
            await _vm.JumpToProfiledFunctionAsync(item);
        }
    }

    private sealed class Old8CompletionData(
        string text,
        string insertText,
        string description,
        LspTextEdit? textEdit = null,
        bool isSnippet = false,
        int trailingRemoval = 0,
        IReadOnlyList<LspTextEdit>? additionalTextEdits = null,
        Action<string>? reportStatus = null,
        CompletionEditSnapshot? snapshot = null,
        double priority = 0,
        Action? onAccepted = null,
        Action<SnippetExpander.Result, int>? snippetAccepted = null,
        int kind = 0,
        string? documentation = null) : ICompletionData
    {
        private object? _content;

        public Avalonia.Media.IImage? Image => null;
        public string Text => text;
        public object Content => _content ??= CreateContent();

        private object CreateContent()
        {
            var hasDescription = !string.IsNullOrWhiteSpace(description) && text != description;
            if (kind == 0 && !hasDescription && string.IsNullOrWhiteSpace(documentation))
            {
                return text;
            }

            var panel = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 8
            };
            if (kind != 0)
            {
                panel.Children.Add(new PackIconCodicons
                {
                    Kind = MapKind(kind),
                    Width = 14,
                    Height = 14,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                });
            }

            panel.Children.Add(new TextBlock
            {
                Text = text,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            });
            if (hasDescription)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = description,
                    Opacity = 0.72,
                    MaxWidth = 280,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                });
            }

            var tipContent = new StackPanel { Spacing = 4, MaxWidth = 520 };
            tipContent.Children.Add(new TextBlock
            {
                Text = text,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            if (hasDescription)
            {
                tipContent.Children.Add(new TextBlock
                {
                    Text = description,
                    TextWrapping = TextWrapping.Wrap,
                    Opacity = 0.85
                });
            }

            if (!string.IsNullOrWhiteSpace(documentation))
            {
                tipContent.Children.Add(new TextBlock
                {
                    Text = documentation,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            ToolTip.SetTip(panel, tipContent);
            var accessible = string.Join(" ", new[] { text, description, documentation }
                .Where(part => !string.IsNullOrWhiteSpace(part)));
            AutomationProperties.SetName(panel, accessible);
            return panel;
        }

        private static PackIconCodiconsKind MapKind(int value) => value switch
        {
            2 or 3 or 4 => PackIconCodiconsKind.SymbolMethod,
            5 => PackIconCodiconsKind.SymbolField,
            6 => PackIconCodiconsKind.SymbolVariable,
            7 or 22 => PackIconCodiconsKind.SymbolClass,
            8 => PackIconCodiconsKind.SymbolInterface,
            9 or 19 => PackIconCodiconsKind.SymbolNamespace,
            10 => PackIconCodiconsKind.SymbolProperty,
            12 or 21 => PackIconCodiconsKind.SymbolConstant,
            13 => PackIconCodiconsKind.SymbolEnum,
            14 => PackIconCodiconsKind.SymbolKeyword,
            15 => PackIconCodiconsKind.SymbolSnippet,
            16 => PackIconCodiconsKind.SymbolColor,
            17 => PackIconCodiconsKind.SymbolFile,
            18 => PackIconCodiconsKind.SymbolStructure,
            20 => PackIconCodiconsKind.SymbolEnumMember,
            23 => PackIconCodiconsKind.SymbolEvent,
            24 => PackIconCodiconsKind.SymbolOperator,
            25 => PackIconCodiconsKind.SymbolVariable,
            _ => PackIconCodiconsKind.SymbolMisc
        };

        public object Description => description;
        public double Priority => priority;

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            var document = textArea.Document;
            if (snapshot is not null)
            {
                if (!CompletionInsertionGuard.TryResolveRange(
                        document.Text,
                        textArea.Caret.Offset,
                        document.Version,
                        snapshot,
                        textEdit,
                        additionalTextEdits is { Count: > 0 },
                        out var mappedStart,
                        out var mappedEnd,
                        out _,
                        out var guardError))
                {
                    reportStatus?.Invoke($"补全已取消：{guardError}");
                    return;
                }

                if (additionalTextEdits is { Count: > 0 })
                {
                    CompleteWithAdditionalEdits(document, textArea, mappedStart, mappedEnd);
                    return;
                }

                Insert(document, mappedStart, mappedEnd - mappedStart, textArea);
                return;
            }

            int mainStart;
            int mainEnd;
            if (textEdit is { } edit)
            {
                if (!TextEditApplier.TryGetOffsets(
                        document.Text,
                        edit.Range,
                        out mainStart,
                        out mainEnd,
                        out var rangeError))
                {
                    reportStatus?.Invoke($"补全已取消：{rangeError}");
                    return;
                }
            }
            else
            {
                mainStart = Math.Clamp(completionSegment.Offset, 0, document.TextLength);
                mainEnd = Math.Clamp(
                    completionSegment.Offset + completionSegment.Length,
                    mainStart,
                    document.TextLength);
            }

            if (additionalTextEdits is { Count: > 0 })
            {
                CompleteWithAdditionalEdits(document, textArea, mainStart, mainEnd);
                return;
            }

            Insert(document, mainStart, mainEnd - mainStart, textArea);
        }

        private void CompleteWithAdditionalEdits(
            TextDocument document,
            TextArea textArea,
            int mainStart,
            int mainEnd)
        {
            var originalText = document.Text;
            var expanded = isSnippet ? SnippetExpander.Expand(insertText) : null;
            var mainNewText = expanded?.Text ?? insertText;
            var mainCaretInNewText = expanded?.CaretOffset ?? mainNewText.Length;
            if (!TextEditApplier.TryApplyCompletionEdits(
                    originalText,
                    mainStart,
                    mainEnd,
                    mainNewText,
                    mainCaretInNewText,
                    additionalTextEdits,
                    out var updatedText,
                    out var newCaret,
                    out var error,
                    trailingRemoval))
            {
                reportStatus?.Invoke($"补全已取消：{error}");
                return;
            }

            // 主编辑与附加编辑合并为一次完整替换，保证单次撤销且失败时不破坏文档。
            document.UndoStack.StartUndoGroup();
            try
            {
                document.Replace(0, document.TextLength, updatedText);
            }
            finally
            {
                document.UndoStack.EndUndoGroup();
            }

            textArea.Caret.Offset = Math.Clamp(newCaret, 0, document.TextLength);
            onAccepted?.Invoke();
            if (expanded is not null)
            {
                var mainStartInUpdatedText = TextEditApplier.GetUpdatedMainStartOffset(
                    originalText,
                    mainStart,
                    additionalTextEdits);
                snippetAccepted?.Invoke(expanded, mainStartInUpdatedText);
            }
        }

        private void Insert(TextDocument document, int offset, int length, TextArea textArea)
        {
            if (isSnippet)
            {
                var expanded = SnippetExpander.Expand(insertText);
                document.Replace(offset, length, expanded.Text);
                textArea.Caret.Offset = offset + expanded.CaretOffset;
                snippetAccepted?.Invoke(expanded, offset);
            }
            else
            {
                var newText = insertText;
                document.Replace(offset, length, newText);
                var caret = offset + newText.Length;
                // 字符串值补全时吞掉原字符串剩余部分，包括编辑器自动闭合的引号。
                if (trailingRemoval > 0 && caret + trailingRemoval <= document.TextLength)
                {
                    document.Remove(caret, trailingRemoval);
                }

                textArea.Caret.Offset = caret;
            }

            onAccepted?.Invoke();
        }

    }
}
