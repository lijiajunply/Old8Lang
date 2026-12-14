using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using AvaloniaEdit.TextMate;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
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
    private readonly DispatcherTimer _completionTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private TextMate.Installation? _textMateInstallation;
    private CompletionWindow? _completionWindow;
    private CancellationTokenSource? _completionCts;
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
    private readonly DoubleShiftDetector _doubleShiftDetector = new();
    private bool _isImeComposing;
    private FocusSnapshot? _savedFocusBeforeOverlay;

    private sealed record FocusSnapshot(
        IInputElement? FocusedElement,
        DocumentTabViewModel? ActiveTab,
        int CaretOffset,
        int SelectionStart,
        int SelectionLength);

    public MainWindow()
    {
        InitializeComponent();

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
        Deactivated += (_, _) =>
        {
            _doubleShiftDetector.OnFocusLost();
            HideHover();
        };
        foreach (var splitter in new[] { LeftSplitter, RightSplitter, BottomSplitter })
        {
            splitter.AddHandler(Thumb.DragStartedEvent, OnSplitterDragStarted);
            splitter.AddHandler(Thumb.DragCompletedEvent, OnSplitterDragCompleted);
        }

        CodeEditor.TextArea.TextView.BackgroundRenderers.Add(_overlayRenderer);
        CodeEditor.TextArea.TextView.ElementGenerators.Add(_inlineHintGenerator);
        CodeEditor.TextArea.LeftMargins.Add(_ideMargin);
        CodeEditor.TextChanged += OnEditorTextChanged;
        CodeEditor.TextArea.TextEntered += OnEditorTextEntered;
        CodeEditor.TextArea.Caret.PositionChanged += OnCaretPositionChanged;
        CodeEditor.KeyDown += OnEditorKeyDown;
        CodeEditor.TextArea.TextView.ScrollOffsetChanged += OnEditorScrollOffsetChanged;
        CodeEditor.TextArea.TextView.PointerMoved += OnEditorPointerMoved;
        CodeEditor.TextArea.TextView.PointerExited += OnEditorPointerExited;
        CodeEditor.TextArea.TextView.PointerPressed += (_, _) => HideHover();
        _completionTimer.Tick += OnCompletionTimerTick;
        ConfigureMargin();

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
        vm.EditorDecorationsChanged += RefreshEditorDecorations;
        vm.ConfirmSaveAndRunAsync = ConfirmSaveAndRunAsync;
        vm.LayoutResetRequested += OnLayoutResetRequested;
        vm.FocusEditorRequested += FocusCodeEditor;
        vm.OpenFileDialogRequested += () => OnOpenFileClicked(this, new RoutedEventArgs());
        vm.OpenFolderDialogRequested += () => OnOpenFolderClicked(this, new RoutedEventArgs());
        vm.SaveAsDialogRequested += () => OnSaveAsClicked(this, new RoutedEventArgs());
        vm.ToggleCommentRequested += ToggleLineComment;
        vm.UnifiedSearch.Opened += OnUnifiedSearchOpened;
        vm.UnifiedSearch.Closed += OnUnifiedSearchClosed;
        vm.Settings.Opened += OnSettingsOverlayOpened;
        vm.Settings.Closed += OnSettingsOverlayClosed;
        vm.NewProject.Opened += OnNewProjectOverlayOpened;
        vm.NewProject.Closed += OnNewProjectOverlayClosed;
        vm.NewProject.BrowseParentDirectoryRequested += OnBrowseNewProjectParentDirectoryRequested;
        vm.SettingsApplied += OnSettingsApplied;
        _doubleShiftDetector.IsEnabled = vm.DoubleShiftSearchEnabled;
        _doubleShiftDetector.Threshold = TimeSpan.FromMilliseconds(vm.DoubleShiftWindowMs);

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
        _workspaceLayoutInitialized = true;
        ApplyWorkspaceLayout();
    }

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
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
        CaptureFocusBeforeOverlay();
        HideHover();
        _completionWindow?.Close();
        SettingsOverlay.FocusSearchInput(AllowPopupTranslation());
    }

    private void OnSettingsOverlayClosed()
    {
        RestoreFocusAfterOverlay();
    }

    private void OnNewProjectOverlayOpened()
    {
        if (_vm is null) return;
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
        _savedFocusBeforeOverlay = new FocusSnapshot(
            FocusedElement: focused,
            ActiveTab: _vm.ActiveTab,
            CaretOffset: CodeEditor.CaretOffset,
            SelectionStart: CodeEditor.SelectionStart,
            SelectionLength: CodeEditor.SelectionLength);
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
                if (snapshot.SelectionLength > 0 && snapshot.SelectionStart <= max)
                {
                    CodeEditor.Select(
                        Math.Clamp(snapshot.SelectionStart, 0, max),
                        Math.Clamp(snapshot.SelectionLength, 0, max - Math.Clamp(snapshot.SelectionStart, 0, max)));
                }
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
        // 一旦有字符提交（含 IME 上屏），清除挂起状态，避免 Shift 切换中英文或输入标点误触双 Shift
        _isImeComposing = false;
        _doubleShiftDetector.Reset();
    }

    private void OnWindowTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null) return;

        if (e.Key is Key.ImeProcessed or Key.DeadCharProcessed)
        {
            _isImeComposing = true;
            _doubleShiftDetector.Reset();
            return;
        }

        var isShift = e.Key is Key.LeftShift or Key.RightShift;
        var hasNonShiftModifiers =
            e.KeyModifiers.HasFlag(KeyModifiers.Control) ||
            e.KeyModifiers.HasFlag(KeyModifiers.Meta) ||
            e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        _doubleShiftDetector.OnKeyDown(isShift, hasNonShiftModifiers, _isImeComposing, DateTimeOffset.UtcNow);

        var ctrlOrCmd = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);

        // Cmd/Ctrl + , → 打开/关闭统一设置中心
        if (ctrlOrCmd && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && !e.KeyModifiers.HasFlag(KeyModifiers.Alt) && e.Key == Key.OemComma)
        {
            e.Handled = true;
            _doubleShiftDetector.Reset();
            if (_vm.Settings.IsOpen)
            {
                _vm.Settings.Close();
            }
            else
            {
                _vm.OpenSettings();
            }

            return;
        }

        // Cmd/Ctrl + 1~4 → 左侧导航单键切/收（再按同键收起并归焦编辑器）
        if (ctrlOrCmd && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && !e.KeyModifiers.HasFlag(KeyModifiers.Alt) &&
            !_vm.Settings.IsOpen && !_vm.UnifiedSearch.IsOpen)
        {
            int? navIndex = e.Key switch
            {
                Key.D1 or Key.NumPad1 => 0,
                Key.D2 or Key.NumPad2 => 1,
                Key.D3 or Key.NumPad3 => 2,
                Key.D4 or Key.NumPad4 => 3,
                _ => null
            };
            if (navIndex is { } idx)
            {
                e.Handled = true;
                _doubleShiftDetector.Reset();
                _vm.ToggleLeftNavTab(idx);
                return;
            }
        }

        // Cmd/Ctrl + Shift + N → 新建项目向导
        if (ctrlOrCmd && e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Key == Key.N)
        {
            e.Handled = true;
            _doubleShiftDetector.Reset();
            if (_vm.NewProject.IsOpen)
            {
                _vm.NewProject.Close();
            }
            else
            {
                _vm.OpenNewProject();
            }

            return;
        }

        // Cmd/Ctrl + Shift + P → 命令面板
        if (ctrlOrCmd && e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Key == Key.P)
        {
            e.Handled = true;
            _doubleShiftDetector.Reset();
            _vm.OpenCommandPalette();
            return;
        }

        // Alt/Option + Enter（编辑区）→ 上下文动作
        if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Enter && !_vm.UnifiedSearch.IsOpen)
        {
            e.Handled = true;
            _doubleShiftDetector.Reset();
            _vm.OpenContextActions();
            return;
        }

        // Esc 分层消费：补全/悬停 → 菜单浮层 → 新建项目浮层 → 搜索浮层 → 工具面板焦点返回编辑器
        if (e.Key == Key.Escape && !e.Handled)
        {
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
    }

    private void OnWindowTunnelKeyUp(object? sender, KeyEventArgs e)
    {
        if (_vm is null) return;
        if (e.Key is Key.ImeProcessed or Key.DeadCharProcessed)
        {
            _isImeComposing = false;
            _doubleShiftDetector.Reset();
            return;
        }

        var isShift = e.Key is Key.LeftShift or Key.RightShift;
        if (_doubleShiftDetector.OnKeyUp(isShift, _isImeComposing, DateTimeOffset.UtcNow))
        {
            if (!_vm.UnifiedSearch.IsOpen)
            {
                _vm.OpenUnifiedSearch();
                e.Handled = true;
            }
        }
    }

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
            HasCompletionOrHover: _completionWindow is not null || _hoverPopup is { IsOpen: true },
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
        _completionCts?.Cancel();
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
        if (_vm is null || _vm.ActiveTab is null)
        {
            _overlayRenderer.Diagnostics = [];
            _overlayRenderer.BreakpointLines = [];
            _overlayRenderer.DebugStoppedLine = null;
        }
        else
        {
            var tab = _vm.ActiveTab;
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
        }

        CodeEditor.TextArea.TextView.InvalidateLayer(AvaloniaEdit.Rendering.KnownLayer.Selection);
        CodeEditor.TextArea.TextView.Redraw();
        _ideMargin.InvalidateVisual();
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        HideHover();
        if (_suppressTextChanged || _vm?.ActiveTab is null) return;
        _vm.OnActiveDocumentTextChanged(_vm.ActiveTab);
    }

    private async void OnEditorTextEntered(object? sender, TextInputEventArgs e)
    {
        if (_vm?.ActiveTab is null || string.IsNullOrEmpty(e.Text)) return;

        // 自动闭合括号与引号 (E01)
        var closing = e.Text switch
        {
            "(" => ")",
            "[" => "]",
            "{" => "}",
            "\"" => "\"",
            _ => null
        };

        if (closing is not null)
        {
            var offset = CodeEditor.CaretOffset;
            CodeEditor.Document.Insert(offset, closing);
            CodeEditor.CaretOffset = offset;
        }

        if (e.Text is "(" or "," && _vm.ActiveTab.IsOld8File)
        {
            var loc = CodeEditor.Document.GetLocation(CodeEditor.CaretOffset);
            await _vm.UpdateHoverAndSignatureAsync(loc.Line - 1, loc.Column - 1);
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

        if (e.Text.Length == 1 && IsAsciiIdentifierChar(e.Text[0]))
        {
            RestartCompletionTimer();
        }
    }

    private static bool IsAsciiIdentifierChar(char c)
        => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_';

    private void RestartCompletionTimer()
    {
        _completionTimer.Stop();
        _completionTimer.Start();
    }

    private async void OnCompletionTimerTick(object? sender, EventArgs e)
    {
        _completionTimer.Stop();
        if (_completionWindow is not null) return;
        if (_vm?.ActiveTab is not { IsReadOnly: false } tab) return;
        if (CodeEditor.Document is not { } document) return;

        if (tab.IsJson)
        {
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
        if (prefix.Text.Length == 0) return;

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

        _completionCts?.Cancel();
        var cts = new CancellationTokenSource();
        _completionCts = cts;

        IReadOnlyList<LspCompletionItem> items;
        try
        {
            items = await _vm.RequestCompletionAsync(
                location.Line - 1,
                location.Column - 1,
                triggerKind,
                triggerCharacter,
                cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (cts.IsCancellationRequested ||
            document.Version != version ||
            CodeEditor.CaretOffset != caretOffset)
        {
            return;
        }

        if (items.Count == 0 && !includeSnippets)
        {
            _completionWindow?.Close();
            return;
        }

        _completionWindow?.Close();
        var window = new CompletionWindow(CodeEditor.TextArea)
        {
            StartOffset = prefix.StartOffset
        };
        var data = window.CompletionList.CompletionData;

        foreach (var item in items)
        {
            var insertText = item.TextEdit?.NewText ?? item.InsertText ?? item.Label;
            data.Add(new Old8CompletionData(
                item.Label,
                insertText,
                item.Detail ?? "",
                item.TextEdit,
                item.InsertTextFormat == 2));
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
                    isSnippet: true));
            }
        }

        if (data.Count == 0)
        {
            window.Close();
            return;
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

    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        if (_vm?.ActiveTab is null) return;
        var loc = CodeEditor.TextArea.Caret.Location;
        _vm.ActiveTab.CaretLine = loc.Line;
        _vm.ActiveTab.CaretColumn = loc.Column;
        _vm.UpdateCaretContext(loc.Line, loc.Column);
    }

    private void OnEditorScrollOffsetChanged(object? sender, EventArgs e)
    {
        HideHover();
        _ideMargin.InvalidateVisual();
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

    private void ShowHoverPopup(string markdown, int line, int column)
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

    private async void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null) return;
        var ctrlOrCmd = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);

        if (ctrlOrCmd && e.Key == Key.S)
        {
            e.Handled = true;
            await _vm.SaveActiveDocumentAsync();
        }
        else if (ctrlOrCmd && e.Key == Key.Space)
        {
            e.Handled = true;
            await ShowCompletionAsync(includeSnippets: true, triggerKind: 1);
        }
        else if (ctrlOrCmd && e.Key == Key.OemQuestion)
        {
            e.Handled = true;
            ToggleLineComment();
        }
        else if (e.Key == Key.F12 && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            e.Handled = true;
            var loc = CodeEditor.TextArea.Caret.Location;
            await _vm.GoToDefinitionAsync(loc.Line - 1, loc.Column - 1);
        }
        else if (e.Key == Key.F12 && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            e.Handled = true;
            var loc = CodeEditor.TextArea.Caret.Location;
            await _vm.FindReferencesAsync(loc.Line - 1, loc.Column - 1);
        }
        else if (e.Key == Key.F9 && _vm.ActiveTab is { IsOld8File: true, IsReadOnly: false })
        {
            e.Handled = true;
            var line = CodeEditor.TextArea.Caret.Line;
            await _vm.ToggleBreakpointAsync(_vm.ActiveTab.FilePath, line);
            _ideMargin.InvalidateVisual();
        }
        else if (e.Key == Key.F5)
        {
            e.Handled = true;
            if (_vm.Debug.IsPaused) await _vm.DebugContinueAsync();
            else await _vm.StartDebugAsync();
        }
        else if (e.Key == Key.F10 && _vm.Debug.IsPaused)
        {
            e.Handled = true;
            await _vm.DebugStepOverAsync();
        }
        else if (e.Key == Key.F11 && _vm.Debug.IsPaused)
        {
            e.Handled = true;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) await _vm.DebugStepOutAsync();
            else await _vm.DebugStepInAsync();
        }
    }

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
                : (breakpoint.State, breakpoint.StatusMessage);
        };

        _ideMargin.CanToggleBreakpoint = _ =>
            _vm is { SelectedMode: not ExecutionMode.Il, ActiveTab: { IsOld8File: true, IsReadOnly: false } };

        _ideMargin.BreakpointToggleAsync = async line =>
        {
            if (_vm?.ActiveTab is not { } tab) return;
            await _vm.ToggleBreakpointAsync(tab.FilePath, line);
            _ideMargin.InvalidateVisual();
        };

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

    private async void OnProjectScriptDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb || lb.SelectedItem is not ProjectScriptEntry entry) return;
        await _vm.NavigateToProjectScriptAsync(entry);
    }

    private async void OnRunProjectScriptClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not Button { DataContext: ProjectScriptEntry entry }) return;
        await _vm.RunProjectScriptAsync(entry);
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

    private void OnNativeOpenFileClicked(object? sender, EventArgs e) => OnOpenFileClicked(sender, new RoutedEventArgs());

    private void OnNativeOpenFolderClicked(object? sender, EventArgs e) => OnOpenFolderClicked(sender, new RoutedEventArgs());

    private void OnNativeSaveAsClicked(object? sender, EventArgs e) => OnSaveAsClicked(sender, new RoutedEventArgs());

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

    private async void OnFileTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is FileTreeNode { IsDirectory: false } node)
        {
            await _vm.OpenFileAsync(node.FullPath);
        }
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
        int trailingRemoval = 0) : ICompletionData
    {
        public Avalonia.Media.IImage? Image => null;
        public string Text => text;
        public object Content => text;
        public object Description => description;
        public double Priority => 0;

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            var document = textArea.Document;
            if (textEdit is { } edit)
            {
                var start = OffsetOf(document, edit.Range.Start);
                var end = OffsetOf(document, edit.Range.End);
                if (start >= 0 && end >= start && end <= document.TextLength)
                {
                    Insert(document, start, end - start, textArea);
                    return;
                }
            }

            Insert(document, completionSegment.Offset, completionSegment.Length, textArea);
        }

        private void Insert(TextDocument document, int offset, int length, TextArea textArea)
        {
            if (isSnippet)
            {
                var expanded = SnippetExpander.Expand(insertText);
                document.Replace(offset, length, expanded.Text);
                textArea.Caret.Offset = offset + expanded.CaretOffset;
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
        }

        private static int OffsetOf(TextDocument document, LspPosition position)
        {
            try
            {
                return document.GetOffset(position.Line + 1, position.Character + 1);
            }
            catch (ArgumentOutOfRangeException)
            {
                return -1;
            }
        }
    }
}
