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

public sealed record ProblemItemViewModel(
    string Severity,
    string FilePath,
    string FileName,
    int Line,
    int Column,
    string Message,
    string? Source);

public sealed record ReferenceItemViewModel(
    string FilePath,
    string FileName,
    int Line,
    int Column,
    string Label,
    bool IsDeclaration = false,
    int EndLine = 0,
    int EndColumn = 0,
    string? ContextSnippet = null);

public sealed partial class TestCaseRowViewModel : ObservableObject
{
    public required string CaseId { get; init; }
    public required string Suite { get; init; }
    public required string Name { get; init; }
    public required string FilePath { get; init; }
    public int Line { get; init; }
    public int Column { get; init; }
    public bool IsRuntimeDiscovered { get; init; }

    [ObservableProperty]
    private string _status = "未运行";

    [ObservableProperty]
    private long? _durationMs;

    [ObservableProperty]
    private string? _error;

    public string LocationText => Line > 0 ? $"L{Line}:{Column + 1}" : "运行时";
    public string DisplayName => IsRuntimeDiscovered ? $"{Name}（运行时发现）" : Name;
}

public sealed record TestRunRecordViewModel(
    string RunId,
    string StartedAt,
    string Status,
    int Passed,
    int Total,
    string Detail);

/// <summary>
/// Old8Lang Avalonia IDE 主视图模型：编排工作区、多标签文档、LSP/AST、Worker 纯构建、CLI 运行、DAP 调试与性能分析。
/// 严格不直接引用任何执行后端或 AST 活对象。
/// </summary>
public partial class MainViewModel : ViewModelBase, IAsyncDisposable
{
    private readonly ToolPathsResolver _pathsResolver = new();
    private readonly WorkspaceService _workspaceService = new();
    private readonly IdeSettingsStore _settingsStore;
    private readonly LspClient _lspClient;
    internal Func<string, int, bool, CancellationToken, Task<IReadOnlyList<LspTextEdit>>>? FormattingRequestOverride { get; set; }
    internal Func<string, LspRange, IReadOnlyList<LspDiagnostic>, IReadOnlyList<string>?, CancellationToken, Task<IReadOnlyList<LspCodeAction>>>? CodeActionRequestOverride { get; set; }
    internal Func<string, int, int, string?, string?, CancellationToken, Task<LspChangeSignatureImpactResult?>>? ChangeSignatureImpactOverride { get; set; }
    internal Func<string, int, int, CancellationToken, Task<IReadOnlyList<LspHierarchyItem>>>? CallHierarchyPrepareOverride { get; set; }
    internal Func<LspHierarchyItem, CancellationToken, Task<IReadOnlyList<LspCallHierarchyEdge>>>? IncomingHierarchyOverride { get; set; }
    internal Func<LspHierarchyItem, CancellationToken, Task<IReadOnlyList<LspCallHierarchyEdge>>>? OutgoingHierarchyOverride { get; set; }
    internal Func<string, int, int, CancellationToken, Task<IReadOnlyList<LspHierarchyItem>>>? TypeHierarchyPrepareOverride { get; set; }
    internal Func<LspHierarchyItem, CancellationToken, Task<IReadOnlyList<LspHierarchyItem>>>? SupertypesOverride { get; set; }
    internal Func<LspHierarchyItem, CancellationToken, Task<IReadOnlyList<LspHierarchyItem>>>? SubtypesOverride { get; set; }
    internal TimeSpan FormattingRequestTimeout { get; set; } = TimeSpan.FromSeconds(10);
    internal bool IsLspRequestAvailable =>
        _lspClient.IsRunning || FormattingRequestOverride is not null || CodeActionRequestOverride is not null ||
        ChangeSignatureImpactOverride is not null ||
        CallHierarchyPrepareOverride is not null || TypeHierarchyPrepareOverride is not null;
    public bool IsLspStillChecking =>
        _workspaceIndexIncomplete || _projectInspectionCts is { IsCancellationRequested: false };
    public event Action<DocumentTabViewModel>? FormattingStarted;
    public event Action<DocumentTabViewModel>? FormattingApplied;
    private readonly ProcessRunnerService _runnerService;
    private readonly ToolingWorkerClient _workerClient;
    private readonly DapClient _dapClient;
    private readonly FileBreakpointSyncCoordinator _breakpointSync = new();
    private bool _isApplyingGlobalSettings;
    private const string DefaultEnvironmentLabel = "项目默认";
    private WorkspaceState _activeProjectContext = new();
    private string? _activeContextKey;
    private bool _isSwitchingProjectContext;
    private readonly Dictionary<string, ProjectContextSelection> _projectSelections = new(
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
    private sealed record ProjectContextSelection(ExecutionMode Mode, string Environment, string? TargetId);

    private CancellationTokenSource? _astDebounceCts;
    private CancellationTokenSource? _localDocDebounceCts;
    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _buildCts;
    private readonly StringBuilder _outputBuffer = new();
    private readonly StringBuilder _buildLogBuffer = new();
    private readonly List<string> _recentFiles = [];
    private readonly List<string> _recentCommandIds = [];
    private RunDiagnostic? _runDiagnostic;
    private readonly ExecutionSessionController _runSession = new();
    private readonly DebugSessionController _debugSession = new();
    private long _activeDebugSessionId;
    private int _debugPauseGeneration;
    private string _debugSessionToken = "";
    private readonly HashSet<string> _debugSnapshotFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<(int Offset, string Label)>> _debugInlineHintsByFile = new(StringComparer.OrdinalIgnoreCase);
    private string? _lastScriptName;
    private string? _activeShortcutHint;
    private int _diagnosticNavIndex = -1;

    public MainViewModel() : this(null)
    {
    }

    public MainViewModel(IdeSettingsStore? settingsStore)
    {
        _settingsStore = settingsStore ?? new IdeSettingsStore();
        _lspClient = new LspClient(_pathsResolver);
        _runnerService = new ProcessRunnerService(_pathsResolver);
        _workerClient = new ToolingWorkerClient(_pathsResolver);
        _dapClient = new DapClient(_pathsResolver);

        Ast = new AstViewModel();
        Artifact = new ArtifactViewModel();
        Debug = new DebugViewModel();
        Debug.Breakpoints.CollectionChanged += OnBreakpointCollectionChanged;
        Profiler = new ProfilerViewModel();
        CommandRegistry = IdeCommandRegistry.CreateDefault();
        UnifiedSearch = new UnifiedSearchViewModel(
            CommandRegistry,
            BuildCommandContext,
            () => _recentFiles.ToArray(),
            () => _recentCommandIds.ToArray(),
            ct => Task.Run(() => _workspaceService.ListWorkspaceFiles(cancellationToken: ct), ct),
            SearchSymbolsForUnifiedSearchAsync,
            ExecuteUnifiedSearchItemAsync);
        Settings = new SettingsViewModel(
            CommandRegistry,
            _settingsStore.SettingsFilePath,
            updated => ApplyGlobalSettings(updated, persist: true, syncSessionRunFields: true),
            ResetLayout,
            RestartLspAsync,
            RestartWorkerAsync,
            BuildCommandContext,
            ShortcutFormatting.DetectCurrentPlatform(),
            onContinueIndex: ContinueWorkspaceIndexAsync,
            onRebuildIndex: RebuildWorkspaceIndexAsync,
            indexStatusProvider: () => WorkspaceIndexStatusText);
        Settings.LoadFrom(CurrentSettings);
        Settings.Opened += () => Settings.RefreshWorkspaceIndexStatusText();
        NewProject = new NewProjectViewModel();
        NewProject.ProjectCreated += OnNewProjectCreated;

        RegisterCommandHandlers();
        WireEvents();
    }

    public AstViewModel Ast { get; }
    public ArtifactViewModel Artifact { get; }
    public DebugViewModel Debug { get; }
    public ProfilerViewModel Profiler { get; }
    public IdeCommandRegistry CommandRegistry { get; }
    public UnifiedSearchViewModel UnifiedSearch { get; }
    public SettingsViewModel Settings { get; }
    public NewProjectViewModel NewProject { get; }
    public IdeSettings CurrentSettings { get; private set; } = IdeSettings.CreateDefault();
    public event Action<IdeSettings>? SettingsApplied;
    public event Action<ShortcutPreset>? ShortcutPresetChanged;

    public ObservableCollection<FileTreeNode> FileTree { get; } = [];
    public ObservableCollection<DocumentTabViewModel> OpenTabs { get; } = [];
    public ObservableCollection<LspDocumentSymbol> DocumentOutline { get; } = [];
    public ObservableCollection<TextSearchMatch> SearchMatches { get; } = [];
    public ObservableCollection<LspWorkspaceSymbol> WorkspaceSymbols { get; } = [];
    public ObservableCollection<ProblemItemViewModel> Problems { get; } = [];
    public ObservableCollection<ReferenceItemViewModel> References { get; } = [];
    public ObservableCollection<string> AvailableEnvironments { get; } = [DefaultEnvironmentLabel];
    public ObservableCollection<ProjectScriptEntry> ProjectScripts { get; } = [];
    public ObservableCollection<RunTargetOption> RunTargets { get; } = [];
    public ObservableCollection<TestCaseRowViewModel> TestCases { get; } = [];
    public ObservableCollection<TestRunRecordViewModel> TestRuns { get; } = [];

    [ObservableProperty]
    private RunTargetOption? _selectedRunTarget;

    [ObservableProperty]
    private ExecutionSessionState _runSessionState = ExecutionSessionState.Idle;

    [ObservableProperty]
    private string _runSessionStatusText = "空闲";

    public bool CanStartRun => RunSessionState is ExecutionSessionState.Idle or ExecutionSessionState.Exited or ExecutionSessionState.Failed;
    public bool CanStopRun => RunSessionState is ExecutionSessionState.Starting or ExecutionSessionState.Running;
    public bool CanStartDebug => !Debug.IsDebugging;
    public string DebugStartTooltip => SelectedMode == ExecutionMode.Il
        ? "IL 模式可预设断点；点击选择本次临时调试后端（VM 或解释）或取消"
        : Debug.IsDebugging
            ? "已有调试会话进行中"
            : "启动 DAP 调试 (F5)";

    partial void OnRunSessionStateChanged(ExecutionSessionState value)
    {
        IsRunning = value is ExecutionSessionState.Starting or ExecutionSessionState.Running or ExecutionSessionState.Stopping;
        OnPropertyChanged(nameof(CanStartRun));
        OnPropertyChanged(nameof(CanStopRun));
    }

    public IReadOnlyList<ExecutionMode> AvailableModes { get; } =
        [ExecutionMode.Interpreter, ExecutionMode.Vm, ExecutionMode.Il];

    [ObservableProperty]
    private DocumentTabViewModel? _activeTab;

    [ObservableProperty]
    private ExecutionMode _selectedMode = ExecutionMode.Interpreter;

    [ObservableProperty]
    private string _selectedEnvironment = DefaultEnvironmentLabel;

    [ObservableProperty]
    private string _preprocessorSymbolsText = "";

    [ObservableProperty]
    private string _workspaceTitle = "未打开工作区（可直接打开单个 .old8 文件）";

    [ObservableProperty]
    private string _statusBarMessage = "就绪";

    [ObservableProperty]
    private string _testStatusText = "测试: 未发现入口";

    [ObservableProperty]
    private TestCaseRowViewModel? _selectedTestCase;

    [ObservableProperty]
    private string _sessionOutputText = "";

    [ObservableProperty]
    private string _sessionStatusText = "解释会话: 空闲";

    private sealed record PendingTestDebug(string EventsPath, string RunId, TestCaseRowViewModel Row);
    private string? _testEntryFilePath;
    private PendingTestDebug? _pendingTestDebug;
    private InterpreterSessionClient? _interpreterSession;
    private bool _sessionExecuting;
    private string? _sessionKey;
    private string? _sessionRoot;
    private string _workspaceIndexDetailText = "";
    private bool _workspaceIndexIncomplete;
    private readonly StringBuilder _sessionBuffer = new();

    [ObservableProperty]
    private string _lspStatusText = "LSP: 未连接";

    [ObservableProperty]
    private string _workerStatusText = "Worker: 待命";

    [ObservableProperty]
    private string _workspaceIndexStatusText = "索引: 未连接";

    [ObservableProperty]
    private string _outputText = "";

    [ObservableProperty]
    private string _buildLogText = "";

    [ObservableProperty]
    private string _stdinText = "";

    [ObservableProperty]
    private string _searchQuery = "";

    [ObservableProperty]
    private string _workspaceSymbolQuery = "";

    [ObservableProperty]
    private string _problemSeverityFilter = "全部";

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private bool _isBuilding;

    [ObservableProperty]
    private bool _lspTraceEnabled;

    [ObservableProperty]
    private int _leftTabIndex; // 0=Files, 1=Outline, 2=Search, 3=Debug

    [ObservableProperty]
    private int _rightTabIndex; // 0=AST, 1=VM, 2=IL

    [ObservableProperty]
    private int _bottomTabIndex; // 0=Problems, 1=Output, 2=Build/LSP, 3=Profiler

    [ObservableProperty]
    private bool _isLeftSidebarVisible = true;

    [ObservableProperty]
    private bool _isRightInspectorVisible;

    [ObservableProperty]
    private bool _isBottomDebugAreaVisible = true;

    [ObservableProperty]
    private UiThemePreference _themePreference = UiThemePreference.System;

    [ObservableProperty]
    private UiDensity _densityPreference = UiDensity.Standard;

    [ObservableProperty]
    private bool _highContrastEnabled;

    [ObservableProperty]
    private UiMotionPreference _motionPreference = UiMotionPreference.System;

    [ObservableProperty]
    private bool _doubleShiftSearchEnabled = true;

    [ObservableProperty]
    private int _doubleShiftWindowMs = NavigationSettings.DefaultDoubleShiftWindowMs;

    [ObservableProperty]
    private ShortcutPreset _shortcutPreset = ShortcutPreset.Old8Lang;

    [ObservableProperty]
    private bool _useIslandsLayout = true;

    [ObservableProperty]
    private bool _enableWindowTransparency = true;

    [ObservableProperty]
    private double _leftPaneWidth = LayoutRules.DefaultLeftWidth;

    [ObservableProperty]
    private double _rightPaneWidth = LayoutRules.DefaultRightWidth;

    [ObservableProperty]
    private double _bottomPaneHeight = LayoutRules.DefaultBottomHeight;

    [ObservableProperty]
    private int _errorCount;

    [ObservableProperty]
    private int _warningCount;

    [ObservableProperty]
    private string _currentSymbolName = "";

    [ObservableProperty]
    private string _caretPositionText = "Ln 1, Col 1";

    [ObservableProperty]
    private ProjectScriptEntry? _activeProjectScript;

    [ObservableProperty]
    private string _projectScriptStatus = "未选择脚本";

    [ObservableProperty]
    private bool _hasLastScript;

    [ObservableProperty]
    private bool _isProjectScriptRunning;

    public Func<string, Task<bool>>? ConfirmSaveAndRunAsync { get; set; }

    /// <summary>启动运行/调试前，询问是否一并保存除目标外的关联脏文件；返回 false 则中止启动。</summary>
    public Func<IReadOnlyList<string>, Task<bool>>? ConfirmSaveDirtyFilesAsync { get; set; }

    /// <summary>多文件 WorkspaceEdit 写入前询问用户是否应用；返回 false 则取消且不写入任何文件。</summary>
    public Func<IReadOnlyList<WorkspaceEditPreviewItem>, Task<bool>>? ConfirmWorkspaceEditAsync { get; set; }

    /// <summary>在 IL 模式发起源码调试时选择临时调试后端（"vm" / "interpreter"）；返回 null 表示取消。</summary>
    public Func<Task<string?>>? ChooseDebugBackendForIlAsync { get; set; }

    public WorkspaceState ActiveProjectContext => _activeProjectContext;

    public string ActiveContextSummary
    {
        get
        {
            var state = _activeProjectContext;
            var name = state.ProjectConfig?.ProjectName;
            if (string.IsNullOrWhiteSpace(name))
            {
                var root = state.RootDirectory;
                name = !string.IsNullOrWhiteSpace(root)
                    ? Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                    : ActiveTab?.Title ?? "未打开项目";
            }

            var environment = SelectedEnvironment == DefaultEnvironmentLabel
                ? "项目默认"
                : SelectedEnvironment;
            var mode = SelectedMode switch
            {
                ExecutionMode.Vm => "虚拟机",
                ExecutionMode.Il => "IL",
                _ => "解释"
            };
            return $"{name} · {environment} · {mode}";
        }
    }

    public string ToolResolutionSummary
    {
        get
        {
            var workingDirectory = _activeProjectContext.RootDirectory ?? _workspaceService.Current.RootDirectory;
            var cli = _pathsResolver.ResolveCli(workingDirectory);
            var lsp = _pathsResolver.ResolveLsp(workingDirectory);
            var worker = _pathsResolver.ResolveWorker(workingDirectory);
            return $"CLI: {cli.Summary}\nLSP: {lsp.Summary}\nWorker: {worker.Summary}";
        }
    }

    partial void OnActiveProjectScriptChanged(ProjectScriptEntry? value)
    {
        if (value is null) return;
        if (!value.IsEnvironmentScript)
        {
            _lastScriptName = value.Name;
            HasLastScript = true;
        }

        ProjectScriptStatus = value.IsEnvironmentScript
            ? $"{value.DisplayLabel}：当前 CLI 不合并执行环境内脚本"
            : $"已选择：{value.DisplayLabel}";
    }

    public bool IsBusy => IsRunning || IsBuilding;
    public bool HasErrors => ErrorCount > 0;
    public bool HasWarnings => WarningCount > 0;

    public string WorkspaceDisplayName
    {
        get
        {
            var root = _workspaceService.Current.RootDirectory;
            if (!string.IsNullOrWhiteSpace(root))
            {
                var name = Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!string.IsNullOrWhiteSpace(name)) return name;
            }

            return ActiveTab is not null ? ActiveTab.Title : "打开项目...";
        }
    }

    public string WorkspaceFullPathTooltip
    {
        get
        {
            var root = _workspaceService.Current.RootDirectory;
            return !string.IsNullOrWhiteSpace(root)
                ? $"{root}（点击切换项目文件夹）"
                : "未打开项目文件夹（点击打开）";
        }
    }

    public bool IsLspConnected =>
        LspStatusText.Contains("已连接", StringComparison.Ordinal) ||
        LspStatusText.Contains("就绪", StringComparison.Ordinal);

    public string ServiceHealthBadgeText => IsLspConnected ? "LSP ●" : "LSP ○";

    public string ServiceHealthTooltip
    {
        get
        {
            var indexSection = string.IsNullOrWhiteSpace(_workspaceIndexDetailText)
                ? WorkspaceIndexStatusText
                : _workspaceIndexDetailText;
            return $"{LspStatusText}\n{WorkerStatusText}\n{indexSection}\n{ToolResolutionSummary}\n点击打开构建与服务面板";
        }
    }

    partial void OnWorkspaceTitleChanged(string value)
    {
        OnPropertyChanged(nameof(WorkspaceDisplayName));
        OnPropertyChanged(nameof(WorkspaceFullPathTooltip));
    }

    partial void OnLspStatusTextChanged(string value)
    {
        OnPropertyChanged(nameof(IsLspConnected));
        OnPropertyChanged(nameof(ServiceHealthBadgeText));
        OnPropertyChanged(nameof(ServiceHealthTooltip));
    }

    partial void OnWorkerStatusTextChanged(string value)
    {
        OnPropertyChanged(nameof(ServiceHealthTooltip));
    }

    partial void OnWorkspaceIndexStatusTextChanged(string value)
    {
        OnPropertyChanged(nameof(ServiceHealthTooltip));
    }

    public string ActiveDocumentBreadcrumb
    {
        get
        {
            if (ActiveTab is null) return "未打开文件";
            var root = _workspaceService.Current.RootDirectory;
            if (!string.IsNullOrEmpty(root) &&
                ActiveTab.FilePath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return Path.GetRelativePath(root, ActiveTab.FilePath).Replace('\\', '/');
            }

            return ActiveTab.Title;
        }
    }

    public bool IsNavFilesSelected
    {
        get => LeftTabIndex == 0;
        set { if (value) LeftTabIndex = 0; }
    }

    public bool IsNavOutlineSelected
    {
        get => LeftTabIndex == 1;
        set { if (value) LeftTabIndex = 1; }
    }

    public bool IsNavSearchSelected
    {
        get => LeftTabIndex == 2;
        set { if (value) LeftTabIndex = 2; }
    }

    public bool IsNavDebugSelected
    {
        get => LeftTabIndex == 3;
        set { if (value) LeftTabIndex = 3; }
    }

    public bool IsRightAstSelected
    {
        get => RightTabIndex == 0;
        set { if (value) RightTabIndex = 0; }
    }

    public bool IsRightVmSelected
    {
        get => RightTabIndex == 1;
        set { if (value) RightTabIndex = 1; }
    }

    public bool IsRightIlSelected
    {
        get => RightTabIndex == 2;
        set { if (value) RightTabIndex = 2; }
    }

    public bool IsBottomProblemsSelected
    {
        get => BottomTabIndex == 0;
        set { if (value) BottomTabIndex = 0; }
    }

    public bool IsBottomOutputSelected
    {
        get => BottomTabIndex == 1;
        set { if (value) BottomTabIndex = 1; }
    }

    public bool IsBottomBuildSelected
    {
        get => BottomTabIndex == 2;
        set { if (value) BottomTabIndex = 2; }
    }

    public bool IsBottomProfilerSelected
    {
        get => BottomTabIndex == 3;
        set { if (value) BottomTabIndex = 3; }
    }

    public bool IsBottomTestsSelected
    {
        get => BottomTabIndex == 4;
        set { if (value) BottomTabIndex = 4; }
    }

    public bool IsBottomSessionSelected
    {
        get => BottomTabIndex == 5;
        set { if (value) BottomTabIndex = 5; }
    }

    public bool IsBottomReferencesSelected
    {
        get => BottomTabIndex == 6;
        set { if (value) BottomTabIndex = 6; }
    }

    public bool IsBottomHierarchySelected
    {
        get => BottomTabIndex == 7;
        set { if (value) BottomTabIndex = 7; }
    }

    partial void OnThemePreferenceChanged(UiThemePreference value)
    {
        IdeAppearance.ApplyTheme(Application.Current, value);
        if (HighContrastEnabled)
        {
            IdeAppearance.ApplyHighContrast(Application.Current, true);
        }

        SyncPropertyToGlobalSettings();
    }

    partial void OnDensityPreferenceChanged(UiDensity value)
    {
        IdeAppearance.ApplyDensity(Application.Current, value, UseIslandsLayout);
        SyncPropertyToGlobalSettings();
    }

    partial void OnUseIslandsLayoutChanged(bool value)
    {
        IdeAppearance.ApplyDensity(Application.Current, DensityPreference, value);
        SyncPropertyToGlobalSettings();
    }

    partial void OnHighContrastEnabledChanged(bool value)
    {
        IdeAppearance.ApplyHighContrast(Application.Current, value);
        SyncPropertyToGlobalSettings();
    }

    partial void OnMotionPreferenceChanged(UiMotionPreference value)
    {
        IdeAppearance.ApplyMotion(Application.Current, value);
        SyncPropertyToGlobalSettings();
    }

    partial void OnDoubleShiftSearchEnabledChanged(bool value) => SyncPropertyToGlobalSettings();
    partial void OnEnableWindowTransparencyChanged(bool value) => SyncPropertyToGlobalSettings();

    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(IsBusy));
    partial void OnIsBuildingChanged(bool value) => OnPropertyChanged(nameof(IsBusy));
    partial void OnErrorCountChanged(int value) => OnPropertyChanged(nameof(HasErrors));
    partial void OnWarningCountChanged(int value) => OnPropertyChanged(nameof(HasWarnings));

    partial void OnLeftTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsNavFilesSelected));
        OnPropertyChanged(nameof(IsNavOutlineSelected));
        OnPropertyChanged(nameof(IsNavSearchSelected));
        OnPropertyChanged(nameof(IsNavDebugSelected));
    }

    partial void OnRightTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsRightAstSelected));
        OnPropertyChanged(nameof(IsRightVmSelected));
        OnPropertyChanged(nameof(IsRightIlSelected));
    }

    partial void OnBottomTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsBottomProblemsSelected));
        OnPropertyChanged(nameof(IsBottomOutputSelected));
        OnPropertyChanged(nameof(IsBottomBuildSelected));
        OnPropertyChanged(nameof(IsBottomProfilerSelected));
        OnPropertyChanged(nameof(IsBottomTestsSelected));
        OnPropertyChanged(nameof(IsBottomSessionSelected));
        OnPropertyChanged(nameof(IsBottomReferencesSelected));
        OnPropertyChanged(nameof(IsBottomHierarchySelected));
    }

    [RelayCommand]
    public void ToggleLeftSidebar() => IsLeftSidebarVisible = !IsLeftSidebarVisible;

    /// <summary>
    /// Rider 风格左侧导航单键切/收：若已展开且处于目标页则收起并归焦编辑器，否则展开并切到目标页。
    /// </summary>
    public void ToggleLeftNavTab(int tabIndex)
    {
        var clamped = Math.Clamp(tabIndex, 0, 3);
        if (IsLeftSidebarVisible && LeftTabIndex == clamped)
        {
            IsLeftSidebarVisible = false;
            FocusEditorRequested?.Invoke();
            return;
        }

        LeftTabIndex = clamped;
        IsLeftSidebarVisible = true;
    }

    [RelayCommand]
    public void ToggleRightInspector() => IsRightInspectorVisible = !IsRightInspectorVisible;

    [RelayCommand]
    public void ToggleBottomDebugArea() => IsBottomDebugAreaVisible = !IsBottomDebugAreaVisible;

    [RelayCommand]
    public void ShowProblemsPanel()
    {
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 0;
    }

    [RelayCommand]
    public void ShowTestsPanel()
    {
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 4;
    }

    [RelayCommand]
    public void ShowSessionPanel()
    {
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 5;
    }

    [RelayCommand]
    public void ShowOutputOrBuildPanel()
    {
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = IsBuilding && !IsRunning ? 2 : 1;
    }

    [RelayCommand]
    public void ShowBuildAndServicesPanel()
    {
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 2;
    }

    [RelayCommand]
    public void ClearBuildLog() => BuildLogText = "";

    [RelayCommand]
    public void OpenNewProject()
    {
        var suggestedParent = _workspaceService.Current.RootDirectory is { } currentRoot
            ? Path.GetDirectoryName(currentRoot)
            : null;
        NewProject.Open(suggestedParent);
    }

    private async void OnNewProjectCreated(ProjectCreationResult result, bool openAfterCreate)
    {
        RunSessionStatusText = $"已创建项目: {result.ProjectName}";
        if (!openAfterCreate)
        {
            return;
        }

        try
        {
            await OpenFolderAsync(result.ProjectDirectory);
            if (!string.IsNullOrWhiteSpace(result.MainEntryPath) && File.Exists(result.MainEntryPath))
            {
                await OpenFileAsync(result.MainEntryPath);
            }
        }
        catch (Exception ex)
        {
            RunSessionStatusText = $"打开新建项目失败: {ex.Message}";
        }
    }

    public event Action<string?>? OpenSettingsRequested;

    [RelayCommand]
    public void OpenSettings(string? category = null)
    {
        Settings.LoadFrom(CurrentSettings);
        Settings.Open(category);
        OpenSettingsRequested?.Invoke(category);
    }

    /// <summary>设置快捷键 Ctrl+,/Cmd+, 的切换语义：已打开时关闭，否则打开。</summary>
    public void ToggleSettings()
    {
        if (Settings.IsOpen)
        {
            Settings.Close();
        }
        else
        {
            OpenSettings();
        }
    }

    partial void OnShortcutPresetChanged(ShortcutPreset value)
    {
        RefreshShortcutHintProperties();
        if (!_isApplyingGlobalSettings)
        {
            SyncPropertyToGlobalSettings();
        }

        ShortcutPresetChanged?.Invoke(value);
    }

    // ==================== 快捷键提示（由统一绑定表派生） ====================

    public string? GetShortcutHint(string commandId) =>
        CommandRegistry.GetShortcutHint(commandId, BuildCommandContext());

    private string BuildTooltip(string label, string commandId)
    {
        var hint = GetShortcutHint(commandId);
        return string.IsNullOrWhiteSpace(hint) ? label : $"{label} ({hint})";
    }

    public string UnifiedSearchTooltip
    {
        get
        {
            var hint = GetShortcutHint(IdeCommandRegistry.SearchEverywhere);
            return string.IsNullOrWhiteSpace(hint) || string.Equals(hint, "双 Shift", StringComparison.Ordinal)
                ? "统一搜索（文件 / 符号 / 命令，双 Shift）"
                : $"统一搜索（文件 / 符号 / 命令，{hint} 或双 Shift）";
        }
    }

    public string LeftSidebarTooltip => BuildTooltip("显示/隐藏左侧导航栏", IdeCommandRegistry.ViewToggleLeftSidebar);
    public string NewProjectTooltip => BuildTooltip("新建项目...", IdeCommandRegistry.FileNewProject);
    public string RunTooltip => BuildTooltip("运行当前目标", IdeCommandRegistry.RunStart);
    public string StopRunTooltip => BuildTooltip("停止运行", IdeCommandRegistry.RunStop);
    public string BottomAreaTooltip => BuildTooltip("显示/隐藏底部调试区", IdeCommandRegistry.ViewToggleBottomArea);
    public string RightInspectorTooltip => BuildTooltip("显示/隐藏右侧检查器", IdeCommandRegistry.ViewToggleRightInspector);
    public string SettingsTooltip => BuildTooltip("打开设置", IdeCommandRegistry.AppOpenSettings);
    public string BuildMenuHeader => BuildTooltip("纯构建：编译生成 VM/IL 快照", IdeCommandRegistry.BuildStart);
    public string DebugMenuHeader
    {
        get
        {
            var hint = GetShortcutHint(IdeCommandRegistry.DebugStart);
            return string.IsNullOrWhiteSpace(hint) ? "启动调试 (DAP)" : $"启动调试 (DAP, {hint})";
        }
    }

    public void RefreshShortcutHintProperties()
    {
        OnPropertyChanged(nameof(UnifiedSearchTooltip));
        OnPropertyChanged(nameof(LeftSidebarTooltip));
        OnPropertyChanged(nameof(NewProjectTooltip));
        OnPropertyChanged(nameof(RunTooltip));
        OnPropertyChanged(nameof(StopRunTooltip));
        OnPropertyChanged(nameof(BottomAreaTooltip));
        OnPropertyChanged(nameof(RightInspectorTooltip));
        OnPropertyChanged(nameof(SettingsTooltip));
        OnPropertyChanged(nameof(BuildMenuHeader));
        OnPropertyChanged(nameof(DebugMenuHeader));
    }

    public void ApplyGlobalSettings(IdeSettings settings, bool persist = true, bool syncSessionRunFields = false)
    {
        var normalized = settings.Normalize();
        CurrentSettings = normalized;
        _isApplyingGlobalSettings = true;
        try
        {
            ThemePreference = normalized.Appearance.Theme;
            DensityPreference = normalized.Appearance.Density;
            UseIslandsLayout = normalized.Appearance.UseIslandsLayout;
            HighContrastEnabled = normalized.Appearance.HighContrast;
            EnableWindowTransparency = normalized.Appearance.EnableWindowTransparency;
            MotionPreference = normalized.Appearance.Motion;

            DoubleShiftSearchEnabled = normalized.Navigation.DoubleShiftSearchEnabled;
            DoubleShiftWindowMs = normalized.Navigation.DoubleShiftWindowMs;
            ShortcutPreset = normalized.Navigation.ShortcutPreset;

            LspTraceEnabled = normalized.Services.LspTraceEnabled;
            _pathsResolver.CustomCliPath = string.IsNullOrWhiteSpace(normalized.Services.CliPath) ? null : normalized.Services.CliPath;
            _pathsResolver.CustomLspPath = string.IsNullOrWhiteSpace(normalized.Services.LspPath) ? null : normalized.Services.LspPath;
            _pathsResolver.CustomWorkerPath = string.IsNullOrWhiteSpace(normalized.Services.WorkerPath) ? null : normalized.Services.WorkerPath;
            _pathsResolver.RepositoryRootOverride = string.IsNullOrWhiteSpace(normalized.Services.RepositoryRoot) ? null : normalized.Services.RepositoryRoot;
            OnPropertyChanged(nameof(ToolResolutionSummary));
            OnPropertyChanged(nameof(ServiceHealthTooltip));

            Debug.DebugMode = normalized.Debug.DefaultDebugMode == ExecutionMode.Interpreter ? "interpreter" : "vm";
            Debug.StopOnEntry = normalized.Debug.StopOnEntry;
            Debug.RemoteHost = normalized.Debug.DefaultRemoteHost;
            Debug.RemotePort = normalized.Debug.DefaultRemotePort;

            if (syncSessionRunFields)
            {
                PreprocessorSymbolsText = string.Join(";", normalized.Run.DefaultPreprocessorSymbols);
            }
        }
        finally
        {
            _isApplyingGlobalSettings = false;
        }

        if (persist)
        {
            _settingsStore.TrySave(normalized);
        }

        UnifiedSearch.RefreshShortcutContext();
        SettingsApplied?.Invoke(normalized);
        if (_lspClient.IsRunning)
        {
            _ = PushProjectConfigurationAsync();
            _ = RefreshDocumentDecorationsAsync();
        }
        else
        {
            EditorDecorationsChanged?.Invoke();
        }
    }

    private void SyncPropertyToGlobalSettings()
    {
        if (_isApplyingGlobalSettings) return;
        CurrentSettings.Appearance.Theme = ThemePreference;
        CurrentSettings.Appearance.Density = DensityPreference;
        CurrentSettings.Appearance.UseIslandsLayout = UseIslandsLayout;
        CurrentSettings.Appearance.HighContrast = HighContrastEnabled;
        CurrentSettings.Appearance.EnableWindowTransparency = EnableWindowTransparency;
        CurrentSettings.Appearance.Motion = MotionPreference;
        CurrentSettings.Navigation.DoubleShiftSearchEnabled = DoubleShiftSearchEnabled;
        CurrentSettings.Navigation.DoubleShiftWindowMs = DoubleShiftWindowMs;
        CurrentSettings.Navigation.ShortcutPreset = ShortcutPreset;
        CurrentSettings.Services.LspTraceEnabled = LspTraceEnabled;
        CurrentSettings = CurrentSettings.Normalize();
        if (!Settings.IsOpen)
        {
            Settings.LoadFrom(CurrentSettings);
        }

        _settingsStore.TrySave(CurrentSettings);
        SettingsApplied?.Invoke(CurrentSettings);
    }

    [RelayCommand]
    public void ShowProjectSearch()
    {
        IsLeftSidebarVisible = true;
        LeftTabIndex = 2;
    }

    [RelayCommand]
    public void ToggleDensity() =>
        DensityPreference = DensityPreference == UiDensity.Standard ? UiDensity.Compact : UiDensity.Standard;

    [RelayCommand]
    public void ToggleHighContrast() => HighContrastEnabled = !HighContrastEnabled;

    [RelayCommand]
    public void ToggleReducedMotion() =>
        MotionPreference = MotionPreference == UiMotionPreference.Reduced
            ? UiMotionPreference.Normal
            : UiMotionPreference.Reduced;

    [RelayCommand]
    public void ToggleDoubleShiftSearch()
    {
        DoubleShiftSearchEnabled = !DoubleShiftSearchEnabled;
        StatusBarMessage = DoubleShiftSearchEnabled ? "已启用双 Shift 统一搜索" : "已关闭双 Shift 统一搜索";
    }

    [RelayCommand]
    public void OpenUnifiedSearch() => UnifiedSearch.Open(UnifiedSearchScope.All);

    [RelayCommand]
    public void OpenCommandPalette() => UnifiedSearch.Open(UnifiedSearchScope.Commands);

    [RelayCommand]
    public void OpenContextActions() => UnifiedSearch.OpenContextActions();

    [RelayCommand]
    public void ResetLayout()
    {
        IsLeftSidebarVisible = true;
        IsRightInspectorVisible = false;
        IsBottomDebugAreaVisible = true;
        LeftPaneWidth = LayoutRules.DefaultLeftWidth;
        RightPaneWidth = LayoutRules.DefaultRightWidth;
        BottomPaneHeight = LayoutRules.DefaultBottomHeight;
        LeftTabIndex = 0;
        RightTabIndex = 0;
        BottomTabIndex = 0;
        LayoutResetRequested?.Invoke();
    }

    public IdeUiPreferences BuildUiPreferences() => new()
    {
        Theme = ThemePreference,
        Density = DensityPreference,
        HighContrast = HighContrastEnabled,
        Motion = MotionPreference,
        DoubleShiftSearchEnabled = DoubleShiftSearchEnabled,
        LeftPaneWidth = LeftPaneWidth,
        RightPaneWidth = RightPaneWidth,
        BottomPaneHeight = BottomPaneHeight,
        IsLeftSidebarVisible = IsLeftSidebarVisible,
        IsRightInspectorVisible = IsRightInspectorVisible,
        IsBottomDebugAreaVisible = IsBottomDebugAreaVisible,
        LeftTabIndex = LeftTabIndex,
        RightTabIndex = RightTabIndex,
        BottomTabIndex = BottomTabIndex
    };

    public IdeCommandContext BuildCommandContext() => new()
    {
        HasActiveDocument = ActiveTab is not null,
        ActiveDocumentIsOld8 = ActiveTab is { IsOld8File: true },
        ActiveDocumentIsReadOnly = ActiveTab is { IsReadOnly: true },
        ActiveDocumentIsFormAvailable = ActiveTab is { IsFormAvailable: true },
        ActiveDocumentIsProjectConfig = ActiveTab is { IsProjectConfig: true },
        ActiveDocumentIsFormMode = ActiveTab is { IsFormMode: true },
        HasWorkspace = _workspaceService.Current.Kind != WorkspaceKind.None,
        IsProjectWorkspace = _workspaceService.Current.Kind == WorkspaceKind.Project,
        IsLspRunning = IsLspRequestAvailable,
        IsRunning = IsRunning,
        IsBuilding = IsBuilding,
        IsDebugging = Debug.IsDebugging,
        IsDebugPaused = Debug.IsPaused,
        CanDebugContinue = Debug.IsDebugging && Debug.IsPaused,
        IsIlMode = SelectedMode == ExecutionMode.Il,
        HasLastScript = HasLastScript,
        HasUnsavedDocuments = OpenTabs.Any(t => t.IsDirty && !t.IsReadOnly),
        HasLocatableProblems = Problems.Any(p => !string.IsNullOrWhiteSpace(p.FilePath) && p.Line > 0),
        ShortcutPreset = ShortcutPreset,
        Platform = ShortcutFormatting.DetectCurrentPlatform(),
        IsMacOs = OperatingSystem.IsMacOS()
    };

    public async Task<bool> ExecuteCommandAsync(string commandId)
    {
        var context = BuildCommandContext();
        var (executed, reason) = await CommandRegistry.ExecuteAsync(commandId, context);
        if (executed)
        {
            RecordRecentCommand(commandId);
            return true;
        }

        var decoratedReason = DecorateDisabledReason(reason);
        if (!string.IsNullOrWhiteSpace(decoratedReason))
        {
            StatusBarMessage = decoratedReason;
        }

        return false;
    }

    /// <summary>
    /// 为部分禁用原因补充当前预设下的替代入口提示。
    /// </summary>
    private static string? DecorateDisabledReason(string? reason)
    {
        return reason;
    }

    /// <summary>
    /// 菜单与快捷键入口：先按当前上下文解析合成命令（F5 → 启动/继续），再走统一注册表执行与可用性检查。
    /// </summary>
    public Task<bool> ExecuteShortcutCommandAsync(string commandId)
    {
        var resolved = ShortcutBindingTable.ResolveCommandId(commandId, BuildCommandContext());
        return ExecuteCommandAsync(resolved);
    }

    /// <summary>
    /// 更新状态栏中的连续按键提示；传入 null 时仅当当前消息仍是本提示才恢复为「就绪」。
    /// </summary>
    public void SetShortcutHint(string? hint)
    {
        if (hint is null)
        {
            if (_activeShortcutHint is not null &&
                string.Equals(StatusBarMessage, _activeShortcutHint, StringComparison.Ordinal))
            {
                StatusBarMessage = "就绪";
            }

            _activeShortcutHint = null;
            return;
        }

        _activeShortcutHint = hint;
        StatusBarMessage = hint;
    }

    public IReadOnlyList<string> RecentFiles => _recentFiles;
    public IReadOnlyList<string> RecentCommandIds => _recentCommandIds;

    private void RecordRecentFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        _recentFiles.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
        _recentFiles.Insert(0, filePath);
        if (_recentFiles.Count > 20)
        {
            _recentFiles.RemoveRange(20, _recentFiles.Count - 20);
        }
    }

    private void RecordRecentCommand(string commandId)
    {
        if (string.IsNullOrWhiteSpace(commandId) ||
            commandId is IdeCommandRegistry.SearchEverywhere or IdeCommandRegistry.SearchCommands or IdeCommandRegistry.EditContextActions)
        {
            return;
        }

        _recentCommandIds.RemoveAll(id => string.Equals(id, commandId, StringComparison.Ordinal));
        _recentCommandIds.Insert(0, commandId);
        if (_recentCommandIds.Count > 16)
        {
            _recentCommandIds.RemoveRange(16, _recentCommandIds.Count - 16);
        }
    }

    private void RegisterCommandHandlers()
    {
        CommandRegistry.BindHandler(IdeCommandRegistry.SearchEverywhere, OpenUnifiedSearch);
        CommandRegistry.BindHandler(IdeCommandRegistry.SearchCommands, OpenCommandPalette);
        CommandRegistry.BindHandler(IdeCommandRegistry.SearchInProject, ShowProjectSearch);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditContextActions, () => ContextActionsRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditNavigateBack, NavigateBackAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditNavigateForward, NavigateForwardAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditGoToLastEdit, GoToLastEditAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditRecentLocations, OpenRecentLocationsAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditCallHierarchy, ShowCallHierarchyAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditTypeHierarchy, ShowTypeHierarchyAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ProjectInspect, InspectCurrentProjectAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ProjectCancelInspection, () =>
        {
            CancelProjectInspection();
            return Task.CompletedTask;
        });
        CommandRegistry.BindHandler(IdeCommandRegistry.EditExpandSelection, () =>
        {
            if (ActiveTab is DocumentTabViewModel stillTab)
            {
                var snapshot = GetDecorationsForFile(stillTab.FilePath);
                var parent = GetParentSelectionRange(
                    Math.Max(0, stillTab.CaretLine - 1),
                    Math.Max(0, stillTab.CaretColumn - 1),
                    Math.Max(0, stillTab.CaretLine - 1),
                    Math.Max(0, stillTab.CaretColumn - 1), "expand");
                if (parent is not null)
                {
                    NavigateToLocationRequested?.Invoke(
                        stillTab.FilePath,
                        parent.Start.Line + 1,
                        parent.Start.Character + 1);
                }
                else if (snapshot is null)
                {
                    StatusBarMessage = "语言服务未提供选择范围";
                }
            }

            return Task.CompletedTask;
        });
        CommandRegistry.BindHandler(IdeCommandRegistry.EditShrinkSelection, () =>
        {
            if (ActiveTab is DocumentTabViewModel stillTab)
            {
                var parent = GetParentSelectionRange(
                    Math.Max(0, stillTab.CaretLine - 1),
                    Math.Max(0, stillTab.CaretColumn - 1),
                    Math.Max(0, stillTab.CaretLine - 1),
                    Math.Max(0, stillTab.CaretColumn - 1), "shrink");
                if (parent is not null)
                {
                    NavigateToLocationRequested?.Invoke(
                        stillTab.FilePath,
                        parent.Start.Line + 1,
                        parent.Start.Character + 1);
                }
                else
                {
                    StatusBarMessage = "语言服务未提供选择范围";
                }
            }

            return Task.CompletedTask;
        });

        CommandRegistry.BindHandler(IdeCommandRegistry.FileOpen, () => OpenFileDialogRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.FileNewProject, OpenNewProject);
        CommandRegistry.BindHandler(IdeCommandRegistry.FileOpenFolder, () => OpenFolderDialogRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.FileSave, SaveActiveDocumentAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.FileSaveAs, () => SaveAsDialogRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.FileSaveAll, SaveAllAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.FileReload, ReloadActiveDocumentAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.FileCloseTab, () => CloseTabAsync(ActiveTab));

        CommandRegistry.BindHandler(IdeCommandRegistry.EditFormat, FormatActiveDocumentAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditToggleComment, () => ToggleCommentRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditCommentLines, () => CommentLinesRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditUncommentLines, () => UncommentLinesRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditComplete, () => CompleteRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditFind, () => FindRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditReplace, () => ReplaceRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditGoToLine, () => GoToLineRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditGoToDefinition, () =>
            ActiveTab is not null ? GoToDefinitionAsync(Math.Max(0, ActiveTab.CaretLine - 1), Math.Max(0, ActiveTab.CaretColumn - 1)) : Task.CompletedTask);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditFindReferences, () =>
            ActiveTab is not null ? FindReferencesAsync(Math.Max(0, ActiveTab.CaretLine - 1), Math.Max(0, ActiveTab.CaretColumn - 1)) : Task.CompletedTask);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditRename, () => RenameSymbolRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditChangeSignatureImpact, () => ChangeSignatureImpactRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditToggleFormMode, ToggleFormMode);

        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleLeftSidebar, ToggleLeftSidebar);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleBottomArea, ToggleBottomDebugArea);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleRightInspector, ToggleRightInspector);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewShowOutput, ShowOutputOrBuildPanel);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewShowProblems, ShowProblemsPanel);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewShowTests, ShowTestsPanel);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewShowSession, ShowSessionPanel);
        CommandRegistry.BindHandler(IdeCommandRegistry.SessionRunSelection, RunSelectionInSession);
        CommandRegistry.BindHandler(IdeCommandRegistry.SessionReset, ResetInterpreterSessionAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.SessionCancelExecution, CancelSessionExecutionAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.SessionStop, StopInterpreterSession);
        CommandRegistry.BindHandler(IdeCommandRegistry.TestRefresh, RefreshTestsAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.TestRunAll, RunAllTestsAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.TestRunSelected, RunSelectedTestAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.TestDebugSelected, DebugSelectedTestAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.TestRerunFailed, RerunFailedTestsAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewNextProblem, () => NavigateProblemAsync(next: true));
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewPreviousProblem, () => NavigateProblemAsync(next: false));
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleNavFiles, () => ToggleLeftNavTab(0));
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleNavOutline, () => ToggleLeftNavTab(1));
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleNavSearch, () => ToggleLeftNavTab(2));
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleNavDebug, () => ToggleLeftNavTab(3));
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleDensity, ToggleDensity);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleTheme, ToggleTheme);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleHighContrast, ToggleHighContrast);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleReducedMotion, ToggleReducedMotion);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleDoubleShift, ToggleDoubleShiftSearch);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewResetLayout, ResetLayout);
        CommandRegistry.BindHandler(IdeCommandRegistry.AppOpenSettings, ToggleSettings);

        CommandRegistry.BindHandler(IdeCommandRegistry.RunStart, RunAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.RunStop, StopRun);
        CommandRegistry.BindHandler(IdeCommandRegistry.RunProjectEntry, RunProjectEntryAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.RunLastScript, RunLastScriptAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.BuildStart, BuildAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.RunSyntaxCheck, SyntaxCheckAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.RunProfile, ProfileAsync);

        CommandRegistry.BindHandler(IdeCommandRegistry.DebugStart, StartDebugAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugStop, StopDebugAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugContinue, DebugContinueAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugPause, DebugPauseAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugStepOver, DebugStepOverAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugStepIn, DebugStepInAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugStepOut, DebugStepOutAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugToggleBreakpoint, () =>
            ActiveTab is { IsOld8File: true, IsReadOnly: false }
                ? ToggleBreakpointAsync(ActiveTab.FilePath, Math.Max(1, ActiveTab.CaretLine))
                : Task.CompletedTask);

        CommandRegistry.BindHandler(IdeCommandRegistry.ServiceRestartLsp, RestartLspAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ServiceRestartWorker, RestartWorkerAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ServiceShowIndexStatus, ShowWorkspaceIndexStatusAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ServiceContinueIndex, ContinueWorkspaceIndexAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ServiceRebuildIndex, RebuildWorkspaceIndexAsync);
    }

    private async Task<IReadOnlyList<SearchSymbolCandidate>> SearchSymbolsForUnifiedSearchAsync(string query, CancellationToken ct)
    {
        var results = new List<SearchSymbolCandidate>();
        var root = _workspaceService.Current.RootDirectory;

        // 1. 当前文档大纲符号（即使离线/跨工作区也能即时定位）
        if (ActiveTab is { } activeTab && DocumentOutline.Count > 0)
        {
            var rel = !string.IsNullOrWhiteSpace(root) &&
                      activeTab.FilePath.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? Path.GetRelativePath(root, activeTab.FilePath).Replace('\\', '/')
                : activeTab.Title;
            FlattenOutlineSymbols(DocumentOutline, activeTab.FilePath, rel, container: null, results);
        }

        // 2. LSP 工作区符号
        if (_lspClient.IsRunning)
        {
            var lspSymbols = await _lspClient.RequestWorkspaceSymbolsAsync(query, ct);
            foreach (var sym in lspSymbols)
            {
                var path = LspClient.FromDocumentUri(sym.Location.Uri);
                var rel = !string.IsNullOrWhiteSpace(root) &&
                          path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                    ? Path.GetRelativePath(root, path).Replace('\\', '/')
                    : Path.GetFileName(path);
                results.Add(new SearchSymbolCandidate(
                    sym.Name,
                    sym.ContainerName,
                    path,
                    rel,
                    sym.Location.Range.Start.Line + 1,
                    sym.Location.Range.Start.Character + 1,
                    sym.Kind));
            }
        }

        return results;
    }

    private static void FlattenOutlineSymbols(
        IEnumerable<LspDocumentSymbol> symbols,
        string filePath,
        string relativePath,
        string? container,
        List<SearchSymbolCandidate> output)
    {
        foreach (var sym in symbols)
        {
            output.Add(new SearchSymbolCandidate(
                sym.Name,
                container,
                filePath,
                relativePath,
                sym.SelectionRange.Start.Line + 1,
                sym.SelectionRange.Start.Character + 1,
                sym.Kind));
            if (sym.Children is { Count: > 0 })
            {
                FlattenOutlineSymbols(sym.Children, filePath, relativePath, sym.Name, output);
            }
        }
    }

    private async Task<bool> ExecuteUnifiedSearchItemAsync(UnifiedSearchItem item)
    {
        switch (item.Kind)
        {
            case UnifiedSearchItemKind.File or UnifiedSearchItemKind.RecentFile when !string.IsNullOrWhiteSpace(item.FilePath):
                await OpenFileAsync(item.FilePath);
                if (item.Line > 0)
                {
                    NavigateToLocationRequested?.Invoke(item.FilePath, item.Line, Math.Max(1, item.Column));
                }
                else
                {
                    FocusEditorRequested?.Invoke();
                }

                return true;

            case UnifiedSearchItemKind.Symbol when !string.IsNullOrWhiteSpace(item.FilePath):
                await JumpToSourceAsync(item.FilePath, Math.Max(1, item.Line), Math.Max(1, item.Column));
                return true;

            case UnifiedSearchItemKind.Command or UnifiedSearchItemKind.RecentCommand when !string.IsNullOrWhiteSpace(item.CommandId):
                return await ExecuteCommandAsync(item.CommandId);

            default:
                return false;
        }
    }

    [RelayCommand]
    public void ClearConsoleOutput() => ClearOutput();

    public void UpdateCaretContext(int line, int column)
    {
        CaretPositionText = $"Ln {line}, Col {column}";
        CurrentSymbolName = FindEnclosingSymbolName(DocumentOutline, line - 1) ?? "";
    }

    private static string? FindEnclosingSymbolName(IEnumerable<LspDocumentSymbol> symbols, int zeroBasedLine)
    {
        foreach (var sym in symbols)
        {
            if (zeroBasedLine >= sym.Range.Start.Line && zeroBasedLine <= sym.Range.End.Line)
            {
                if (sym.Children is { Count: > 0 })
                {
                    var child = FindEnclosingSymbolName(sym.Children, zeroBasedLine);
                    if (!string.IsNullOrEmpty(child))
                    {
                        return $"{sym.Name} › {child}";
                    }
                }

                return sym.Name;
            }
        }

        return null;
    }

    [ObservableProperty]
    private string _hoverInfoText = "";

    [ObservableProperty]
    private string _signatureHelpText = "";

    [ObservableProperty]
    private string _signatureHelpPrefix = "";

    [ObservableProperty]
    private string _signatureHelpActiveParameter = "";

    [ObservableProperty]
    private string _signatureHelpSuffix = "";

    [ObservableProperty]
    private string _signatureHelpParameterLabel = "";

    public IReadOnlyList<string> SeverityFilterOptions { get; } = ["全部", "错误", "警告"];

    public event Action<string, int, int>? NavigateToLocationRequested;
    public event Action? EditorDecorationsChanged;
    public event Action? LayoutResetRequested;
    public event Action? FocusEditorRequested;
    public event Action? OpenFileDialogRequested;
    public event Action? OpenFolderDialogRequested;
    public event Action? SaveAsDialogRequested;
    public event Action? ToggleCommentRequested;
    public event Action? CommentLinesRequested;
    public event Action? UncommentLinesRequested;
    public event Action? CompleteRequested;
    public event Action? RunSelectionInSessionRequested;
    public event Action? RenameSymbolRequested;
    public event Action? ChangeSignatureImpactRequested;
    public event Action? ContextActionsRequested;
    public event Action? FindRequested;
    public event Action? ReplaceRequested;
    public event Action? GoToLineRequested;

    partial void OnSelectedModeChanged(ExecutionMode value)
    {
        if (value == ExecutionMode.Interpreter && RightTabIndex != 0)
        {
            RightTabIndex = 0;
        }

        Debug.IsIlModeBlocked = value == ExecutionMode.Il;
        if (!_isSwitchingProjectContext) RememberCurrentSelection();
        OnPropertyChanged(nameof(CanStartDebug));
        OnPropertyChanged(nameof(DebugStartTooltip));
        OnPropertyChanged(nameof(ActiveContextSummary));
        UpdateStaleState();
        if (!_isSwitchingProjectContext)
        {
            OnProjectRootOrModeInvalidated();
            if (_lspClient.IsRunning)
            {
                _ = PushProjectConfigurationAsync();
                _ = RefreshDocumentDecorationsAsync();
            }
        }
    }

    partial void OnSelectedEnvironmentChanged(string value)
    {
        if (_interpreterSession is not null)
        {
            CloseInterpreterSession("项目环境已切换，旧解释会话已关闭；下次发送将重新打开。");
        }

        if (!_isSwitchingProjectContext &&
            SelectedEnvironment != DefaultEnvironmentLabel &&
            _activeProjectContext.ProjectConfig is { } project &&
            project.Old8Lang.Environments.ContainsKey(value))
        {
            SelectedMode = _workspaceService.ResolveExecutionMode(
                new RunConfiguration
                {
                    EnvironmentName = value,
                    ExplicitMode = null
                },
                _activeProjectContext);
        }

        if (!_isSwitchingProjectContext) RememberCurrentSelection();
        OnPropertyChanged(nameof(ActiveContextSummary));
        UpdateStaleState();
    }
    partial void OnPreprocessorSymbolsTextChanged(string value) => UpdateStaleState();
    partial void OnLspTraceEnabledChanged(bool value) => _lspClient.TraceEnabled = value;

    partial void OnActiveTabChanging(DocumentTabViewModel? oldValue, DocumentTabViewModel? newValue)
    {
        if (!ReferenceEquals(oldValue, newValue))
        {
            oldValue?.EnvForm?.MaskAllRevealed();
            oldValue?.ProjectForm?.MaskAllRevealed();
        }
    }

    partial void OnActiveTabChanged(DocumentTabViewModel? value)
    {
        _astDebounceCts?.Cancel();
        OnPropertyChanged(nameof(ActiveDocumentBreadcrumb));
        OnPropertyChanged(nameof(WorkspaceDisplayName));
        UpdateActiveProjectContext(value?.FilePath);
        RefreshRunTargets();
        if (value is null)
        {
            Ast.Clear();
            Artifact.SetActiveDocument(false);
            DocumentOutline.Clear();
            CurrentSymbolName = "";
            CaretPositionText = "Ln 1, Col 1";
            return;
        }

        Artifact.SetActiveDocument(value.IsOld8File, value.Title);

        if (!value.IsOld8File)
        {
            Ast.SetUnsupportedFile(value.Title);
        }
        else if (value.IsReadOnly)
        {
            Ast.Clear("只读源码暂不支持实时 AST");
        }
        else
        {
            Ast.PrepareForDocument();
            UpdateStaleState();
        }

        EnsureFormModels(value);
        RefreshLocalDocumentState(value);
        UpdateCaretContext(value.CaretLine, value.CaretColumn);
        _ = RefreshActiveDocumentIntelligenceAsync(value);
        Profiler.CheckSourceHash(ComputeTextHash(value.Document.Text));
        if (value.IsOld8File && !value.IsReadOnly)
        {
            _ = RefreshDocumentDecorationsAsync(value);
        }
        else
        {
            EditorDecorationsChanged?.Invoke();
        }
    }

    public async Task InitializeAsync()
    {
        var session = _workspaceService.ResolveStartupSession(_workspaceService.LoadSessionState());
        var settingsResult = _settingsStore.Load(session);
        ApplyGlobalSettings(settingsResult.Settings, persist: false);
        Settings.LoadFrom(CurrentSettings);

        var uiPreferences = IdeUiPreferences.FromSession(session);
        LeftPaneWidth = uiPreferences.LeftPaneWidth;
        RightPaneWidth = uiPreferences.RightPaneWidth;
        BottomPaneHeight = uiPreferences.BottomPaneHeight;
        IsLeftSidebarVisible = uiPreferences.IsLeftSidebarVisible;
        IsRightInspectorVisible = uiPreferences.IsRightInspectorVisible;
        IsBottomDebugAreaVisible = uiPreferences.IsBottomDebugAreaVisible;
        LeftTabIndex = uiPreferences.LeftTabIndex;
        RightTabIndex = uiPreferences.RightTabIndex;
        BottomTabIndex = uiPreferences.BottomTabIndex;
        IdeAppearance.Apply(
            Application.Current,
            ThemePreference,
            DensityPreference,
            HighContrastEnabled,
            MotionPreference,
            window: null,
            useIslandsLayout: UseIslandsLayout,
            enableWindowTransparency: EnableWindowTransparency);

        SelectedMode = session.SelectedMode ?? CurrentSettings.Run.DefaultExecutionMode;

        if (session.PreprocessorSymbols.Count > 0)
        {
            PreprocessorSymbolsText = string.Join(";", session.PreprocessorSymbols);
        }
        else if (CurrentSettings.Run.DefaultPreprocessorSymbols.Count > 0)
        {
            PreprocessorSymbolsText = string.Join(";", CurrentSettings.Run.DefaultPreprocessorSymbols);
        }

        if (!string.IsNullOrWhiteSpace(settingsResult.WarningMessage))
        {
            StatusBarMessage = settingsResult.WarningMessage;
        }

        foreach (var bp in session.Breakpoints)
        {
            Debug.Breakpoints.Add(new BreakpointItemViewModel
            {
                FilePath = bp.FilePath,
                Line = bp.Line,
                Enabled = bp.Enabled,
                Condition = bp.Condition,
                HitCondition = bp.HitCondition,
                LogMessage = bp.LogMessage
            });
        }

        _recentFiles.Clear();
        foreach (var rf in session.RecentFiles.Where(File.Exists).Take(20))
        {
            _recentFiles.Add(rf);
        }

        _lastScriptName = session.LastScriptName;
        HasLastScript = !string.IsNullOrWhiteSpace(_lastScriptName);

        if (!string.IsNullOrWhiteSpace(session.WorkspaceRoot) && Directory.Exists(session.WorkspaceRoot))
        {
            await OpenFolderAsync(session.WorkspaceRoot);
        }

        foreach (var path in session.OpenFiles.Where(File.Exists))
        {
            await OpenFileAsync(path);
        }

        if (!string.IsNullOrWhiteSpace(session.ActiveFile) && File.Exists(session.ActiveFile))
        {
            var tab = OpenTabs.FirstOrDefault(t =>
                string.Equals(t.FilePath, session.ActiveFile, StringComparison.OrdinalIgnoreCase));
            if (tab is not null) ActiveTab = tab;
        }

        LspStatusText = _lspClient.IsRunning ? "LSP: 已连接" : "LSP: 未启动（首次打开 .old8 时启动）";
    }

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
        _debugInlineHintsByFile.Remove(tab.FilePath);
        if (_runDiagnostic?.FilePath == tab.FilePath) ClearRunDiagnostic();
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
            catch (OperationCanceledException)
            {
            }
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
    /// 全部保存（C 阶段，Ctrl+Shift+S）：按标签顺序保存已修改文档；复用外部修改冲突检测，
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
            catch
            {
            }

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
            try { await _lspClient.DidCloseAsync(tab.FilePath); } catch { }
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

    [RelayCommand]
    public async Task CloseOtherTabsAsync(DocumentTabViewModel? keepTab)
    {
        keepTab ??= ActiveTab;
        if (keepTab is null) return;
        var toClose = OpenTabs.Where(t => !ReferenceEquals(t, keepTab)).ToArray();
        foreach (var tab in toClose)
        {
            await CloseTabAsync(tab);
        }

        ActiveTab = keepTab;
    }

    [RelayCommand]
    public async Task CloseTabsToRightAsync(DocumentTabViewModel? anchorTab)
    {
        anchorTab ??= ActiveTab;
        if (anchorTab is null) return;
        var idx = OpenTabs.IndexOf(anchorTab);
        if (idx < 0 || idx >= OpenTabs.Count - 1) return;
        var toClose = OpenTabs.Skip(idx + 1).ToArray();
        foreach (var tab in toClose)
        {
            await CloseTabAsync(tab);
        }
    }

    public string? WorkspaceRootDirectory => _workspaceService.Current.RootDirectory;

    public bool IsWorkspaceRoot(string fullPath)
    {
        var root = _workspaceService.Current.RootDirectory;
        if (string.IsNullOrWhiteSpace(root)) return false;
        return string.Equals(
            Path.GetFullPath(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
    }

    public string GetRelativePath(DocumentTabViewModel tab) => GetRelativePath(tab.FilePath);

    public string GetRelativePath(string fullPath)
    {
        var root = _workspaceService.Current.RootDirectory;
        if (!string.IsNullOrWhiteSpace(root) &&
            fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetRelativePath(root, fullPath).Replace('\\', '/');
        }

        return fullPath;
    }

    [RelayCommand]
    public void RefreshFileTree()
    {
        FileTree.Clear();
        foreach (var node in _workspaceService.BuildFileTree())
        {
            FileTree.Add(node);
        }
    }

    public async Task<string> CreateFileInWorkspaceAsync(
        string parentDirectory,
        string fileName,
        bool autoAppendOld8Extension = false,
        string? initialContent = null)
    {
        var normalizedName = fileName.Trim();
        if (autoAppendOld8Extension &&
            !string.IsNullOrWhiteSpace(normalizedName) &&
            !Path.HasExtension(normalizedName))
        {
            normalizedName += ".old8";
        }

        var createdPath = _workspaceService.CreateFile(parentDirectory, normalizedName, initialContent);
        RefreshFileTree();
        await OpenFileAsync(createdPath);
        StatusBarMessage = $"已创建文件：{GetRelativePath(createdPath)}";
        return createdPath;
    }

    public string CreateDirectoryInWorkspace(string parentDirectory, string directoryName)
    {
        var createdPath = _workspaceService.CreateDirectory(parentDirectory, directoryName);
        RefreshFileTree();
        StatusBarMessage = $"已创建目录：{GetRelativePath(createdPath)}";
        return createdPath;
    }

    public async Task<string> RenameWorkspaceNodeAsync(string fullPath, string newName)
    {
        var normalizedOld = Path.GetFullPath(fullPath);
        var wasDirectory = Directory.Exists(normalizedOld);
        var affectedTabs = OpenTabs
            .Where(t => IsSameOrChildPath(t.FilePath, normalizedOld, wasDirectory))
            .ToArray();
        var wasActiveTab = ActiveTab is not null && affectedTabs.Contains(ActiveTab);
        var affectedBreakpoints = Debug.Breakpoints
            .Where(b => IsSameOrChildPath(b.FilePath, normalizedOld, wasDirectory))
            .ToArray();
        var previousBreakpointPaths = affectedBreakpoints
            .Select(b => b.FilePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var newPath = _workspaceService.RenamePath(normalizedOld, newName);
        RefreshFileTree();
        foreach (var breakpoint in affectedBreakpoints)
        {
            breakpoint.FilePath = RemapRenamedPath(breakpoint.FilePath, normalizedOld, newPath);
            breakpoint.State = BreakpointState.Pending;
            breakpoint.ActualLine = null;
            breakpoint.StatusMessage = null;
        }

        if (affectedBreakpoints.Length > 0)
        {
            if (_dapClient.IsConnected)
            {
                foreach (var previousPath in previousBreakpointPaths)
                {
                    await SyncFileBreakpointsToDapAsync(previousPath);
                }

                await SyncAllBreakpointsToDapAsync();
            }

            EditorDecorationsChanged?.Invoke();
        }

        var newActivePath = wasActiveTab && ActiveTab is not null
            ? RemapRenamedPath(ActiveTab.FilePath, normalizedOld, newPath)
            : null;

        foreach (var tab in affectedTabs)
        {
            var remapped = RemapRenamedPath(tab.FilePath, normalizedOld, newPath);
            await CloseTabAsync(tab);
            if (File.Exists(remapped))
            {
                await OpenFileAsync(remapped);
            }
        }

        if (newActivePath is not null)
        {
            var reopenedActive = OpenTabs.FirstOrDefault(t =>
                string.Equals(Path.GetFullPath(t.FilePath), Path.GetFullPath(newActivePath), StringComparison.OrdinalIgnoreCase));
            if (reopenedActive is not null)
            {
                ActiveTab = reopenedActive;
            }
        }

        StatusBarMessage = $"已重命名为：{GetRelativePath(newPath)}";
        return newPath;
    }

    public async Task DeleteWorkspaceNodeAsync(string fullPath)
    {
        var normalized = Path.GetFullPath(fullPath);
        var isDirectory = Directory.Exists(normalized);
        var affectedTabs = OpenTabs
            .Where(t => IsSameOrChildPath(t.FilePath, normalized, isDirectory))
            .ToArray();

        foreach (var tab in affectedTabs)
        {
            await CloseTabAsync(tab);
        }

        var display = GetRelativePath(normalized);
        _workspaceService.DeletePath(normalized);
        RefreshFileTree();
        StatusBarMessage = $"已删除：{display}";
    }

    public async Task RunFileAsync(string filePath)
    {
        await OpenFileAsync(filePath);
        await RunInternalAsync(
            syntaxCheckOnly: false,
            enableProfiler: false,
            entryOverride: filePath);
    }

    private static bool IsSameOrChildPath(string candidatePath, string targetPath, bool targetIsDirectory)
    {
        var normCandidate = Path.GetFullPath(candidatePath);
        var normTarget = Path.GetFullPath(targetPath);
        if (string.Equals(normCandidate, normTarget, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!targetIsDirectory) return false;
        var prefix = normTarget.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return normCandidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string RemapRenamedPath(string originalFilePath, string oldRootPath, string newRootPath)
    {
        var normFile = Path.GetFullPath(originalFilePath);
        var normOld = Path.GetFullPath(oldRootPath);
        if (string.Equals(normFile, normOld, StringComparison.OrdinalIgnoreCase))
        {
            return newRootPath;
        }

        var relative = Path.GetRelativePath(normOld, normFile);
        return Path.GetFullPath(Path.Combine(newRootPath, relative));
    }

    [RelayCommand]
    public async Task BuildAsync()
    {
        var (entryPath, error) = ResolveCurrentEntry();
        if (entryPath is null)
        {
            StatusBarMessage = error ?? "无法解析构建入口。";
            AppendBuildLog($"[Build] {StatusBarMessage}");
            return;
        }

        if (!DocumentClassifier.IsOld8Source(entryPath))
        {
            StatusBarMessage = "构建入口必须是 .old8 源码文件。";
            AppendBuildLog($"[Build] {StatusBarMessage}");
            return;
        }

        if (!await SaveDirtyDocumentsBeforeActionAsync(entryPath)) return;
        (entryPath, error) = ResolveCurrentEntry();
        if (entryPath is null)
        {
            StatusBarMessage = error ?? "无法解析构建入口。";
            AppendBuildLog($"[Build] {StatusBarMessage}");
            return;
        }

        _buildCts?.Cancel();
        _buildCts = new CancellationTokenSource();
        var ct = _buildCts.Token;

        IsBuilding = true;
        WorkerStatusText = "Worker: 编译中...";
        BottomTabIndex = 2;

        try
        {
            var symbols = ParsePreprocessorSymbols();
            var envName = SelectedEnvironment == DefaultEnvironmentLabel ? null : SelectedEnvironment;
            var fingerprint = _workspaceService.ComputeBuildFingerprint(entryPath, SelectedMode, symbols, envName);
            var envVars = _workspaceService.ResolveEnvironmentVariables(BuildCurrentRunConfig(entryPath), _activeProjectContext);

            var request = new BuildRequestDto(
                RequestId: Guid.NewGuid().ToString("N")[..10],
                EntryFilePath: entryPath,
                RootDirectory: _activeProjectContext.RootDirectory ?? _workspaceService.Current.RootDirectory ?? Path.GetDirectoryName(entryPath),
                Mode: SelectedMode,
                PreprocessorSymbols: symbols,
                EnvironmentName: envName,
                EnvironmentVariables: envVars,
                EnableTypeChecking: true,
                EnableTypeInference: true,
                InputFingerprint: fingerprint);

            AppendBuildLog($"[Build] 纯构建开始：mode={SelectedMode}, entry={entryPath}, fingerprint={fingerprint}");
            var result = await _workerClient.BuildAsync(request, ct: ct);

            if (ct.IsCancellationRequested) return;

            Artifact.ApplyBuildResult(result);
            WorkerStatusText = _workerClient.IsRunning ? "Worker: 运行中" : "Worker: 待命";
            AppendBuildLog($"[Build] 完成：success={result.Success}, status={result.Status}, compile={result.CompileTimeMs:0.0}ms");

            // 编译成功后自动切换到对应产物分析视图（解释模式保留 AST）
            if (result.Success && ActiveTab is { IsOld8File: true })
            {
                RightTabIndex = SelectedMode switch
                {
                    ExecutionMode.Vm => 1,
                    ExecutionMode.Il => 2,
                    _ => 0
                };
            }

            StatusBarMessage = result.Success
                ? $"构建成功 ({SelectedMode})"
                : $"构建失败：{result.Message}";
        }
        catch (OperationCanceledException)
        {
            AppendBuildLog("[Build] 构建已取消。");
        }
        catch (Exception ex)
        {
            AppendBuildLog($"[Build] 异常：{ex.Message}");
            StatusBarMessage = $"构建异常：{ex.Message}";
        }
        finally
        {
            IsBuilding = false;
        }
    }

    public async Task ExportO8cAsync(string outputPath)
    {
        var (entryPath, error) = ResolveCurrentEntry();
        if (entryPath is null)
        {
            StatusBarMessage = error ?? "无有效入口";
            return;
        }

        if (!DocumentClassifier.IsOld8Source(entryPath))
        {
            StatusBarMessage = "导出入口必须是 .old8 源码文件。";
            return;
        }

        var symbols = ParsePreprocessorSymbols();
        var envName = SelectedEnvironment == DefaultEnvironmentLabel ? null : SelectedEnvironment;
        var request = new BuildRequestDto(
            RequestId: Guid.NewGuid().ToString("N")[..10],
            EntryFilePath: entryPath,
            RootDirectory: _workspaceService.Current.RootDirectory ?? Path.GetDirectoryName(entryPath),
            Mode: ExecutionMode.Vm,
            PreprocessorSymbols: symbols,
            EnvironmentName: envName,
            ExportO8cPath: outputPath);

        var result = await _workerClient.BuildAsync(request);
        Artifact.ApplyBuildResult(result);
        StatusBarMessage = result.Success ? $"已导出字节码：{outputPath}" : $"导出失败：{result.Message}";
    }

    [RelayCommand]
    public Task RunAsync()
    {
        if (SelectedRunTarget is { } target)
        {
            if (!target.IsSupported)
            {
                StatusBarMessage = target.UnsupportedReason ?? $"{target.DisplayName} 当前不可运行。";
                return Task.CompletedTask;
            }

            if (target.Kind == RunTargetKind.ProjectScript && target.ScriptEntry is { } script)
            {
                return RunProjectScriptAsync(script);
            }

            if (target.Kind == RunTargetKind.ProjectEntry)
            {
                return RunInternalAsync(syntaxCheckOnly: false, enableProfiler: false, projectEntryOnly: true);
            }
        }

        return RunInternalAsync(syntaxCheckOnly: false, enableProfiler: false);
    }

    [RelayCommand]
    public Task RunProjectEntryAsync() => RunInternalAsync(syntaxCheckOnly: false, enableProfiler: false, projectEntryOnly: true);

    [RelayCommand]
    public Task SyntaxCheckAsync() => RunInternalAsync(syntaxCheckOnly: true, enableProfiler: false);

    [RelayCommand]
    public Task ProfileAsync() => RunInternalAsync(syntaxCheckOnly: false, enableProfiler: true);

    private async Task RunInternalAsync(
        bool syntaxCheckOnly,
        bool enableProfiler,
        bool projectEntryOnly = false,
        string? entryOverride = null)
    {
        var actionLabel = syntaxCheckOnly ? "语法检查" : enableProfiler ? "性能分析" : $"运行 ({SelectedMode})";
        var sessionId = _runSession.TryBeginStart(actionLabel);
        if (sessionId is null)
        {
            // 防重复启动：启动中/运行中/停止中连点不创建第二会话
            return;
        }

        var sid = sessionId.Value;
        string? perfJsonPath = null;

        try
        {
            var (entryPath, error) = ResolveEntryForAction(entryOverride, projectEntryOnly);
            if (entryPath is null)
            {
                StatusBarMessage = error ?? "无法确定运行入口。";
                _runSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            if (!DocumentClassifier.IsOld8Source(entryPath))
            {
                StatusBarMessage = "运行入口必须是 .old8 源码文件。";
                _runSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            if (!await SaveDirtyDocumentsBeforeActionAsync(entryPath))
            {
                _runSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            (entryPath, error) = ResolveEntryForAction(entryOverride, projectEntryOnly);
            if (entryPath is null)
            {
                StatusBarMessage = error ?? "无法确定运行入口。";
                _runSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            _runCts?.Cancel();
            _runCts = new CancellationTokenSource();
            var ct = _runCts.Token;

            ClearOutput();
            IsBottomDebugAreaVisible = true;
            BottomTabIndex = enableProfiler ? 3 : 1;

            perfJsonPath = enableProfiler
                ? Path.Combine(Path.GetTempPath(), $"old8lang-perf-{Guid.NewGuid():N}.json")
                : null;
            string? sourceHash = enableProfiler && File.Exists(entryPath)
                ? ComputeTextHash(await File.ReadAllTextAsync(entryPath, ct))
                : null;

            var symbols = ParsePreprocessorSymbols();
            var runCfg = BuildCurrentRunConfig(entryPath);
            var envVars = _workspaceService.ResolveEnvironmentVariables(runCfg, _activeProjectContext);

            if (!_runSession.TryMarkRunning(sid))
            {
                // 启动阶段用户已点停止
                _runSession.CompleteExited(sid, null);
                AppendSessionOutput(sid, "\n>>> 已取消启动。\n", allowAfterStop: true);
                StatusBarMessage = "运行已停止";
                return;
            }

            AppendSessionOutput(sid, $">>> {actionLabel}: {entryPath}\n");
            StatusBarMessage = $"正在{actionLabel}...";

            RunDiagnostic? runError = null;
            var workspace = _workspaceService.Current;
            var exitCode = await _runnerService.RunFileAsync(
                entryPath,
                SelectedMode,
                symbols,
                workingDirectory: runCfg.WorkingDirectory,
                environmentVariables: envVars,
                syntaxCheckOnly: syntaxCheckOnly,
                perfOutputJsonPath: perfJsonPath,
                perfDetailed: enableProfiler && SelectedMode == ExecutionMode.Interpreter,
                onOutput: line => AppendSessionOutput(sid, line + "\n"),
                onError: line =>
                {
                    if (RunDiagnostic.Parse(line) is { } diagnostic) runError = diagnostic;
                    else AppendSessionOutput(sid, "[stderr] " + line + "\n");
                },
                cancellationToken: ct,
                environmentName: runCfg.EnvironmentName);

            if (_runSession.CompleteExited(sid, exitCode))
            {
                AppendSessionOutput(sid, $"\n>>> 进程退出，退出码：{exitCode}\n", allowAfterStop: true);
                StatusBarMessage = $"{actionLabel}完成（退出码 {exitCode}）";
                if (exitCode != 0 && !ct.IsCancellationRequested && workspace == _workspaceService.Current &&
                    runError is { } cliError && File.Exists(cliError.FilePath) &&
                    FindOpenTabByPath(cliError.FilePath)?.IsDirty != true)
                {
                    _runDiagnostic = cliError;
                    RebuildProblemsList();
                    if (ProblemSeverityFilter is "全部" or "错误") ShowProblemsPanel();
                }
            }

            if (enableProfiler && perfJsonPath is not null && File.Exists(perfJsonPath) && _runSession.IsCurrentSession(sid))
            {
                var json = await File.ReadAllTextAsync(perfJsonPath, Encoding.UTF8, ct);
                var report = ProfilerReportParser.Parse(json, entryPath, sourceHash);
                Profiler.ApplyReport(report, SelectedMode.ToString());
                BottomTabIndex = 3;
            }
        }
        catch (OperationCanceledException)
        {
            if (_runSession.CompleteExited(sid, null))
            {
                AppendSessionOutput(sid, "\n>>> 已停止运行。\n", allowAfterStop: true);
                StatusBarMessage = "运行已停止";
            }
        }
        catch (Exception ex)
        {
            if (_runSession.CompleteFailed(sid, ex.Message))
            {
                AppendSessionOutput(sid, $"\n>>> 执行失败：{ex.Message}\n", allowAfterStop: true);
                StatusBarMessage = $"执行失败：{ex.Message}";
            }
        }
        finally
        {
            // 兜底解锁，避免任何意外路径卡死按钮
            if (_runSession.IsCurrentSession(sid) && _runSession.Snapshot.IsActive)
            {
                _runSession.CompleteFailed(sid, "会话异常终止");
            }

            if (perfJsonPath is not null && File.Exists(perfJsonPath))
            {
                try { File.Delete(perfJsonPath); } catch { }
            }
        }
    }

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
        await ResetDebugSessionTokenAsync($"dap-{sid}");
        _activeDebugSessionId = sid;

        try
        {
            var (entryPath, error) = ResolveEntryForAction(entryOverride, projectEntryOnly: false);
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

            if (!await SaveDirtyDocumentsBeforeActionAsync(entryPath))
            {
                _debugSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            (entryPath, error) = ResolveEntryForAction(entryOverride, projectEntryOnly: false);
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

            var debugEnv = _workspaceService.ResolveEnvironmentVariables(BuildCurrentRunConfig(entryPath), _activeProjectContext);
            var caps = await _dapClient.ConnectStdioAsync(workingDirectory, debugEnv);
            if (!_debugSession.IsCurrentSession(sid)) return;
            Debug.ApplyCapabilities(caps);

            await SyncAllBreakpointsToDapAsync();
            await _dapClient.LaunchAsync(
                entryPath,
                mode: debugMode,
                stopOnEntry: Debug.StopOnEntry,
                noDebug: Debug.NoDebug,
                cwd: workingDirectory,
                preprocessorSymbols: ParsePreprocessorSymbols());

            if (caps.SupportsConfigurationDoneRequest)
            {
                await _dapClient.ConfigurationDoneAsync();
            }

            _debugSession.TryMarkRunning(sid);
            StatusBarMessage = $"正在调试 ({debugMode})：{Path.GetFileName(entryPath)}";
        }
        catch (Exception ex)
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
        await ResetDebugSessionTokenAsync($"dap-{sid}");
        _activeDebugSessionId = sid;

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
            await SyncAllBreakpointsToDapAsync();

            var (entryPath, _) = ResolveCurrentEntry();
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
        catch (Exception ex)
        {
            _debugSession.CompleteFailed(sid, ex.Message);
        }
    }

    [RelayCommand]
    public async Task DebugContinueAsync()
    {
        if (!_dapClient.IsConnected || !_debugSession.TryBeginContinue(_activeDebugSessionId)) return;
        await ClearDebugInlineSnapshotAsync();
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
        await ClearDebugInlineSnapshotAsync();
        await _dapClient.StepOverAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task DebugStepInAsync()
    {
        if (!_dapClient.IsConnected || !_debugSession.Snapshot.CanStep) return;
        await ClearDebugInlineSnapshotAsync();
        await _dapClient.StepInAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task DebugStepOutAsync()
    {
        if (!_dapClient.IsConnected || !_debugSession.Snapshot.CanStep) return;
        await ClearDebugInlineSnapshotAsync();
        await _dapClient.StepOutAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task StopDebugAsync()
    {
        var sid = _debugSession.TryRequestStop();
        if (sid is null) return;
        try
        {
            _breakpointSync.ResetSession();
            await ClearDebugInlineSnapshotAsync();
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
            var res = await _dapClient.EvaluateAsync(Debug.WatchExpression, Debug.SelectedFrame?.Id, "watch");
            Debug.WatchResult = string.IsNullOrEmpty(res.Type) ? res.Result : $"{res.Result} ({res.Type})";
        }
        catch (Exception ex)
        {
            Debug.WatchResult = $"求值失败：{ex.Message}";
        }
    }

    public async Task ToggleBreakpointAsync(string filePath, int line)
    {
        if (line < 1 || !DocumentClassifier.IsOld8Source(filePath)) return;
        var existing = Debug.Breakpoints.FirstOrDefault(b =>
            string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase) && b.Line == line);
        if (existing is not null)
        {
            await RemoveBreakpointAsync(filePath, line);
            return;
        }

        Debug.Breakpoints.Add(new BreakpointItemViewModel
        {
            FilePath = filePath,
            Line = line,
            State = BreakpointState.Pending
        });

        if (_dapClient.IsConnected)
        {
            await SyncBreakpointsAfterEditAsync(filePath);
        }

        EditorDecorationsChanged?.Invoke();
    }

    public async Task SetBreakpointEnabledAsync(string filePath, int line, bool enabled)
    {
        var breakpoint = Debug.Breakpoints.FirstOrDefault(b =>
            string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase) && b.Line == line);
        if (breakpoint is null || breakpoint.Enabled == enabled) return;

        // Enabled 的属性通知统一负责重置验证状态并排队同步；这里等待同一路径完成，
        // 串行协调器会合并本次变更，不会重复向调试适配器发送。
        breakpoint.Enabled = enabled;
        if (_dapClient.IsConnected) await SyncBreakpointsAfterEditAsync(filePath);
        EditorDecorationsChanged?.Invoke();
    }

    public async Task RemoveBreakpointAsync(string filePath, int line)
    {
        var breakpoint = Debug.Breakpoints.FirstOrDefault(b =>
            string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase) && b.Line == line);
        if (breakpoint is null) return;

        Debug.Breakpoints.Remove(breakpoint);
        if (_dapClient.IsConnected) await SyncBreakpointsAfterEditAsync(filePath);
        EditorDecorationsChanged?.Invoke();
    }

    public async Task SetAllBreakpointsEnabledAsync(bool enabled)
    {
        var affected = Debug.Breakpoints.Where(b => b.Enabled != enabled).ToArray();
        if (affected.Length == 0) return;

        foreach (var breakpoint in affected)
        {
            breakpoint.Enabled = enabled;
        }

        if (_dapClient.IsConnected) await SyncAllBreakpointsToDapAsync();
        EditorDecorationsChanged?.Invoke();
    }

    public async Task RemoveAllBreakpointsAsync()
    {
        if (Debug.Breakpoints.Count == 0) return;
        var affectedFiles = Debug.Breakpoints
            .Select(b => b.FilePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Debug.Breakpoints.Clear();
        if (_dapClient.IsConnected)
        {
            foreach (var filePath in affectedFiles)
            {
                await SyncFileBreakpointsToDapAsync(filePath);
            }
        }

        EditorDecorationsChanged?.Invoke();
    }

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

    private bool _applyingBreakpointAdvancedEdit;

    public async Task<bool> ApplyBreakpointAdvancedEditAsync(
        BreakpointItemViewModel breakpoint,
        BreakpointAdvancedEdit edit)
    {
        if (!BreakpointEditRules.TryValidate(edit.Condition, edit.HitCondition, edit.LogMessage, out var error))
        {
            StatusBarMessage = error ?? "断点条件无效。";
            return false;
        }

        var condition = BreakpointEditRules.NormalizeOptional(edit.Condition);
        var hitCondition = BreakpointEditRules.NormalizeOptional(edit.HitCondition);
        var logMessage = BreakpointEditRules.NormalizeOptional(edit.LogMessage);
        var capabilities = _dapClient.Capabilities;
        foreach (var (value, field) in new[]
                 {
                     (condition, BreakpointAdvancedField.Condition),
                     (hitCondition, BreakpointAdvancedField.HitCondition),
                     (logMessage, BreakpointAdvancedField.LogMessage)
                 })
        {
            if (value is not null && !BreakpointEditRules.CanEdit(capabilities, field))
            {
                StatusBarMessage = BreakpointEditRules.DisabledReason(capabilities, field);
                return false;
            }
        }

        if (breakpoint.Condition == condition &&
            breakpoint.HitCondition == hitCondition &&
            breakpoint.LogMessage == logMessage)
        {
            return true;
        }

        _applyingBreakpointAdvancedEdit = true;
        try
        {
            breakpoint.Condition = condition;
            breakpoint.HitCondition = hitCondition;
            breakpoint.LogMessage = logMessage;
        }
        finally
        {
            _applyingBreakpointAdvancedEdit = false;
        }

        breakpoint.State = BreakpointState.Pending;
        breakpoint.ActualLine = null;
        breakpoint.StatusMessage = null;
        EditorDecorationsChanged?.Invoke();
        if (_dapClient.IsConnected)
        {
            await SyncBreakpointsAfterEditAsync(breakpoint.FilePath);
        }

        return true;
    }

    private void OnBreakpointCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (BreakpointItemViewModel breakpoint in e.OldItems)
                breakpoint.PropertyChanged -= OnBreakpointPropertyChanged;
        if (e.NewItems is not null)
            foreach (BreakpointItemViewModel breakpoint in e.NewItems)
                breakpoint.PropertyChanged += OnBreakpointPropertyChanged;
    }

    private void OnBreakpointPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_applyingBreakpointAdvancedEdit)
        {
            return;
        }

        if (sender is not BreakpointItemViewModel breakpoint ||
            e.PropertyName is not (nameof(BreakpointItemViewModel.Enabled) or
                nameof(BreakpointItemViewModel.Condition) or nameof(BreakpointItemViewModel.HitCondition) or
                nameof(BreakpointItemViewModel.LogMessage))) return;

        breakpoint.State = BreakpointState.Pending;
        breakpoint.ActualLine = null;
        breakpoint.StatusMessage = null;
        EditorDecorationsChanged?.Invoke();
        if (_dapClient.IsConnected) _ = SyncBreakpointsAfterEditAsync(breakpoint.FilePath);
    }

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
            catch (Exception ex)
            {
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
        catch (Exception ex)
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
            catch (Exception ex)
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
                await UpdateDebugInlineSnapshotForFrameAsync(frame, inlineSnapshot);
            }
        }
        catch (Exception ex)
        {
            AppendBuildLog($"[DAP] 更新调试内联快照失败：{ex.Message}");
        }

        EditorDecorationsChanged?.Invoke();
    }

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
        catch
        {
        }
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

    public async Task JumpToSourceAsync(string? filePath, int line, int column = 1)
    {
        if (line <= 0) return;
        if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
        {
            await OpenFileAsync(filePath);
            if (!_suppressNavigationRecording)
            {
                RecordNavigationVisit(filePath, line, Math.Max(1, column));
            }
            NavigateToLocationRequested?.Invoke(filePath, line, Math.Max(1, column));
        }
        else if (ActiveTab is not null)
        {
            if (!_suppressNavigationRecording)
            {
                RecordNavigationVisit(ActiveTab.FilePath, line, Math.Max(1, column));
            }
            NavigateToLocationRequested?.Invoke(ActiveTab.FilePath, line, Math.Max(1, column));
        }
    }

    /// <summary>
    /// 按问题面板顺序定位下一条/上一条可定位诊断（F8 / Shift+F8），首末处回绕并给出边界提示。
    /// </summary>
    public async Task NavigateProblemAsync(bool next)
    {
        var locatable = Problems
            .Where(p => !string.IsNullOrWhiteSpace(p.FilePath) && p.Line > 0)
            .Select(p => new DiagnosticLocation(p.FilePath, p.Line, p.Column, p.FileName, p.Message, p.Severity))
            .ToArray();
        var currentIndex = locatable.Length == 0
            ? -1
            : Math.Clamp(_diagnosticNavIndex, -1, locatable.Length - 1);
        var result = next
            ? DiagnosticNavigation.Next(locatable, currentIndex)
            : DiagnosticNavigation.Previous(locatable, currentIndex);
        _diagnosticNavIndex = result.Index;
        if (result.Target is { } target)
        {
            await JumpToSourceAsync(target.FilePath, target.Line, Math.Max(1, target.Column));
        }

        StatusBarMessage = result.Message;
    }

    public async Task JumpToProfiledFunctionAsync(FunctionBarItem item)
    {
        var report = Profiler.CurrentReport;
        if (report?.SourceFilePath is null || !File.Exists(report.SourceFilePath)) return;
        await OpenFileAsync(report.SourceFilePath);
        if (ActiveTab is null) return;

        var line = ProfilerReportParser.FindFunctionLine(ActiveTab.Document.Text, item.FunctionName);
        if (line is null)
        {
            StatusBarMessage = $"无法定位函数 {item.FunctionName}（可能是匿名函数或源码已变更）";
            return;
        }

        NavigateToLocationRequested?.Invoke(ActiveTab.FilePath, line.Value, 1);
    }

    public void SaveSession()
    {
        try
        {
            var state = new IdeSessionState
            {
                WorkspaceRoot = _workspaceService.Current.RootDirectory,
                OpenFiles = OpenTabs.Where(t => !t.IsReadOnly).Select(t => t.FilePath).ToList(),
                ActiveFile = ActiveTab is { IsReadOnly: false } ? ActiveTab.FilePath : null,
                RecentFiles = _recentFiles.Take(20).ToList(),
                SelectedMode = SelectedMode,
                SelectedEnvironment = SelectedEnvironment == DefaultEnvironmentLabel ? null : SelectedEnvironment,
                PreprocessorSymbols = ParsePreprocessorSymbols().ToList(),
                LastScriptName = _lastScriptName,
                Breakpoints = Debug.Breakpoints.Select(b => new PersistedBreakpoint(
                    b.FilePath, b.Line, b.Enabled, b.Condition, b.HitCondition, b.LogMessage)).ToList()
            };
            BuildUiPreferences().ApplyToSession(state);
            _workspaceService.SaveSessionState(state, _workspaceService.Current.RootDirectory, mirrorToAppData: true);
        }
        catch
        {
        }
    }

    // ==================== 表单 / 项目脚本 / 本地诊断 ====================

    private void EnsureFormModels(DocumentTabViewModel tab)
    {
        if (!tab.IsFormAvailable) return;

        if (tab.IsProjectConfig)
        {
            if (tab.ProjectForm is null)
            {
                tab.ProjectForm = new ProjectFormViewModel(tab);
                tab.ProjectForm.RunScriptRequested += entry => _ = RunProjectScriptAsync(entry);
                tab.ProjectForm.OpenFileRequested += path => _ = OpenFileAsync(path);
            }

            if (!tab.ProjectForm.IsApplyingEdit)
            {
                tab.ProjectForm.ReloadFromText();
            }

            return;
        }

        if (tab.IsEnvFile && tab.EnvForm is null)
        {
            tab.EnvForm = new EnvFormViewModel(tab, _workspaceService.Current.RootDirectory);
            tab.EnvForm.LocateLineRequested += line =>
                NavigateToLocationRequested?.Invoke(tab.FilePath, line, 1);
        }
    }

    private void RefreshFormAfterTextChange(DocumentTabViewModel tab)
    {
        if (tab.ProjectForm is { IsApplyingEdit: false } projectForm)
        {
            projectForm.ReloadFromText();
        }

        if (tab.EnvForm is { IsApplyingEdit: false } envForm)
        {
            envForm.ReloadFromText();
        }
    }

    private void RefreshLocalDocumentState(DocumentTabViewModel tab)
    {
        if (!tab.IsStructuredDocument) return;

        if (tab.IsJson)
        {
            tab.ApplyLocalDiagnostics(JsonDiagnosticsAnalyzer.Analyze(tab.Document.Text, tab.IsProjectConfig));
        }
        else if (tab.IsEnvFile)
        {
            var isOld8Env = DocumentClassifier.IsOld8EnvFileName(Path.GetFileName(tab.FilePath));
            var document = EnvDocument.Parse(tab.Document.Text, isOld8Env);
            tab.ApplyLocalDiagnostics(document.Diagnostics.Select(ToLspDiagnostic));
        }

        RebuildProblemsList();
        EditorDecorationsChanged?.Invoke();
    }

    private static LspDiagnostic ToLspDiagnostic(EnvDiagnostic diagnostic)
    {
        var line = Math.Max(0, diagnostic.LineNumber - 1);
        var start = Math.Max(0, diagnostic.StartColumn);
        var length = Math.Max(1, diagnostic.Length);
        return new LspDiagnostic(
            new LspRange(new LspPosition(line, start), new LspPosition(line, start + length)),
            diagnostic.Severity,
            diagnostic.Message,
            "env-local");
    }

    private void ScheduleLocalDocumentRefresh(DocumentTabViewModel tab)
    {
        _localDocDebounceCts?.Cancel();
        _localDocDebounceCts = new CancellationTokenSource();
        var ct = _localDocDebounceCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(200, ct);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    RefreshLocalDocumentState(tab);
                    RefreshFormAfterTextChange(tab);
                });
            }
            catch (OperationCanceledException)
            {
            }
        }, ct);
    }

    private void AttachTabBehaviors(DocumentTabViewModel tab)
    {
        tab.Document.Changed += (_, e) =>
        {
            if (tab.IsOld8File)
            {
                TrackBreakpointsAfterChange(tab, e);
            }

            EditorDecorationsChanged?.Invoke();
        };
    }

    private void TrackBreakpointsAfterChange(DocumentTabViewModel tab, DocumentChangeEventArgs e)
    {
        if (e.RemovalLength == 0 && e.InsertionLength == 0) return;

        var breakpoints = Debug.Breakpoints
            .Where(b => string.Equals(b.FilePath, tab.FilePath, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (breakpoints.Count == 0) return;

        var document = tab.Document;
        var firstChangedLine = document.GetLineByOffset(Math.Clamp(e.Offset, 0, document.TextLength)).LineNumber;
        var insertionEndLine = document.GetLineByOffset(
            Math.Clamp(e.Offset + e.InsertionLength, 0, document.TextLength)).LineNumber;
        var insertedLineCount = CountNewLines(e.InsertedText?.Text);
        var removedLineCount = CountNewLines(e.RemovedText?.Text);
        // 删除跨越多行时，改动区间必须覆盖被删掉的旧行，否则断点会被误判为“在改动之后”。
        var changedEndLine = BreakpointLineTracker.ComputeChangedEndLine(
            firstChangedLine, insertionEndLine, removedLineCount);
        var lineStart = document.GetLineByOffset(Math.Clamp(e.Offset, 0, document.TextLength));
        var insertionAtLineStart = e.Offset == lineStart.Offset;

        foreach (var breakpoint in breakpoints)
        {
            breakpoint.Line = Math.Clamp(
                BreakpointLineTracker.Adjust(
                    breakpoint.Line,
                    firstChangedLine,
                    changedEndLine,
                    insertedLineCount,
                    removedLineCount,
                    insertionAtLineStart),
                1,
                document.LineCount);
            breakpoint.State = BreakpointState.Pending;
            breakpoint.ActualLine = null;
            breakpoint.StatusMessage = null;
        }

        foreach (var group in breakpoints.GroupBy(b => b.Line).Where(group => group.Count() > 1))
            foreach (var breakpoint in group)
                breakpoint.StatusMessage = "多个断点已移动到同一行，请检查各自配置";

        if (_dapClient.IsConnected)
        {
            _ = SyncBreakpointsAfterEditAsync(tab.FilePath);
        }
    }

    private async Task SyncBreakpointsAfterEditAsync(string filePath)
    {
        try
        {
            await SyncFileBreakpointsToDapAsync(filePath);
        }
        catch (Exception ex)
        {
            AppendBuildLog($"[DAP] 断点同步失败：{ex.Message}");
        }
    }

    private static int CountNewLines(string? text)
        => string.IsNullOrEmpty(text) ? 0 : text.Count(c => c == '\n');

    private void LoadProjectScripts(WorkspaceState state)
    {
        ProjectScripts.Clear();
        if (state is not { Kind: WorkspaceKind.Project, ConfigFilePath: { } configPath } || !File.Exists(configPath))
        {
            _lastScriptName = null;
            HasLastScript = false;
            ProjectScriptStatus = state.Kind == WorkspaceKind.Project ? "项目配置不可用" : "当前不是项目模式";
            return;
        }

        if (state.ConfigError is not null)
        {
            ProjectScriptStatus = $"项目配置错误：{state.ConfigError}";
            RefreshRunTargets();
            return;
        }

        string text;
        try
        {
            text = File.ReadAllText(configPath, Encoding.UTF8);
        }
        catch
        {
            text = "";
        }

        foreach (var entry in ProjectScriptIndex.Parse(text))
        {
            ProjectScripts.Add(entry);
        }

        var last = _lastScriptName is null
            ? null
            : ProjectScripts.FirstOrDefault(e =>
                !e.IsEnvironmentScript && string.Equals(e.Name, _lastScriptName, StringComparison.Ordinal));

        _lastScriptName = last?.Name;
        HasLastScript = last is not null;
        if (last is not null)
        {
            ActiveProjectScript = last;
        }
        else
        {
            ProjectScriptStatus = ProjectScripts.Count == 0 ? "项目未声明脚本" : "未选择脚本（上次脚本已失效）";
        }

        RefreshRunTargets();
        if (_lspClient.IsRunning)
        {
            _ = RefreshTestsAsync();
        }
    }

    public void RefreshRunTargets()
    {
        var previousId = SelectedRunTarget?.Id;
        var items = new List<RunTargetOption>();
        var workspace = _activeProjectContext;

        if (workspace.Kind == WorkspaceKind.Project && workspace.ConfigError is { } configError)
        {
            items.Add(new RunTargetOption(
                "project:invalid",
                RunTargetKind.ProjectEntry,
                "项目配置错误",
                configError,
                IsSupported: false,
                UnsupportedReason: configError));
        }
        else if (workspace.Kind == WorkspaceKind.Project && workspace.ProjectConfig is { } config)
        {
            if (!string.IsNullOrWhiteSpace(config.Main))
            {
                items.Add(new RunTargetOption(
                    "project:entry",
                    RunTargetKind.ProjectEntry,
                    $"项目入口 ({config.Main})",
                    $"运行项目 main 入口：{config.Main}"));
            }
            else
            {
                items.Add(new RunTargetOption(
                    "project:entry",
                    RunTargetKind.ProjectEntry,
                    "项目入口（未配置）",
                    "o8package.json 未声明 main 字段",
                    IsSupported: false,
                    UnsupportedReason: "请在 o8package.json 中配置 main 入口，或选择当前文件/脚本"));
            }
        }

        if (ActiveTab is { } tab)
        {
            if (tab.IsOld8File)
            {
                items.Add(new RunTargetOption(
                    "file:current",
                    RunTargetKind.CurrentFile,
                    $"当前文件 ({tab.Title})",
                    $"运行当前打开的文件：{tab.FilePath}"));
            }
            else
            {
                items.Add(new RunTargetOption(
                    "file:current",
                    RunTargetKind.CurrentFile,
                    $"当前文件 ({tab.Title})",
                    $"当前文档 {tab.Title} 不是 .old8 源码",
                    IsSupported: false,
                    UnsupportedReason: "仅支持运行 .old8 源码文件"));
            }
        }

        foreach (var script in ProjectScripts)
        {
            items.Add(new RunTargetOption(
                $"script:{script.DisplayLabel}",
                RunTargetKind.ProjectScript,
                $"脚本：{script.DisplayLabel}",
                script.MaskedCommand,
                IsSupported: !script.IsEnvironmentScript,
                UnsupportedReason: script.IsEnvironmentScript ? "环境内脚本当前 CLI 不合并执行" : null,
                ScriptEntry: script));
        }

        RunTargets.Clear();
        foreach (var item in items)
        {
            RunTargets.Add(item);
        }

        SelectedRunTarget = (previousId is not null ? RunTargets.FirstOrDefault(t => t.Id == previousId) : null)
                            ?? RunTargets.FirstOrDefault(t => t.IsSupported)
                            ?? RunTargets.FirstOrDefault();
    }

    private string? GetContextKey(WorkspaceState state)
    {
        if (state.Kind == WorkspaceKind.SingleFile) return null;
        return state.ConfigFilePath ?? state.RootDirectory;
    }

    private void RememberCurrentSelection()
    {
        if (string.IsNullOrWhiteSpace(_activeContextKey)) return;
        _projectSelections[_activeContextKey] = new ProjectContextSelection(
            SelectedMode,
            SelectedEnvironment,
            SelectedRunTarget?.Id);
    }

    private void UpdateActiveEnvironmentList(WorkspaceState context)
    {
        var environments = context.AvailableEnvironments;
        AvailableEnvironments.Clear();
        AvailableEnvironments.Add(DefaultEnvironmentLabel);
        foreach (var env in environments)
        {
            AvailableEnvironments.Add(env);
        }

        if (SelectedEnvironment != DefaultEnvironmentLabel &&
            !environments.Contains(SelectedEnvironment, StringComparer.Ordinal))
        {
            _isSwitchingProjectContext = true;
            SelectedEnvironment = DefaultEnvironmentLabel;
            _isSwitchingProjectContext = false;
        }
    }

    private void ApplyActiveProjectContext(WorkspaceState context, string? documentPath, bool restoreSelection)
    {
        if (_interpreterSession is not null &&
            !string.Equals(_sessionRoot, context.RootDirectory, StringComparison.OrdinalIgnoreCase))
        {
            CloseInterpreterSession("项目已切换，旧解释会话已关闭；下次发送将重新打开。");
        }

        _activeProjectContext = context;
        var nextKey = GetContextKey(context);
        _activeContextKey = nextKey;

        UpdateActiveEnvironmentList(context);
        if (context.Kind == WorkspaceKind.Project)
        {
            var projectName = context.ProjectConfig?.ProjectName ?? Path.GetFileName(context.RootDirectory);
            WorkspaceTitle = context.ConfigError is null
                ? $"项目：{projectName} ({context.RootDirectory})"
                : $"项目配置错误：{context.ConfigError}";
        }
        else if (context.Kind == WorkspaceKind.Folder)
        {
            WorkspaceTitle = $"文件夹：{context.RootDirectory}";
        }

        if (restoreSelection && nextKey is not null && _projectSelections.TryGetValue(nextKey, out var selection))
        {
            _isSwitchingProjectContext = true;
            if (AvailableEnvironments.Contains(selection.Environment))
            {
                SelectedEnvironment = selection.Environment;
            }

            SelectedMode = selection.Mode;
            _isSwitchingProjectContext = false;
            if (!string.IsNullOrWhiteSpace(selection.TargetId))
            {
                var target = RunTargets.FirstOrDefault(t => t.Id == selection.TargetId);
                if (target is not null) SelectedRunTarget = target;
            }
        }
        else if (!restoreSelection && context.Kind == WorkspaceKind.Project && context.ProjectConfig is not null)
        {
            _isSwitchingProjectContext = true;
            SelectedMode = WorkspaceService.ParseRuntimeName(context.ProjectConfig.Old8Lang.Runtime);
            _isSwitchingProjectContext = false;
        }

        OnPropertyChanged(nameof(ActiveProjectContext));
        OnPropertyChanged(nameof(ActiveContextSummary));
        OnPropertyChanged(nameof(ToolResolutionSummary));
        OnPropertyChanged(nameof(ServiceHealthTooltip));
    }

    private void UpdateActiveProjectContext(string? documentPath)
    {
        var workspace = _workspaceService.Current;
        if (string.IsNullOrWhiteSpace(workspace.RootDirectory))
        {
            return;
        }

        var resolved = _workspaceService.ResolveDocumentContext(documentPath);
        var nextKey = GetContextKey(resolved);
        if (string.Equals(nextKey, _activeContextKey, StringComparison.Ordinal) &&
            resolved.Kind == _activeProjectContext.Kind &&
            resolved.ConfigError == _activeProjectContext.ConfigError &&
            resolved.RootDirectory == _activeProjectContext.RootDirectory)
        {
            return;
        }

        RememberCurrentSelection();
        ApplyActiveProjectContext(resolved, documentPath, restoreSelection: true);
        LoadProjectScripts(resolved);
        RefreshRunTargets();
        UpdateStaleState();
    }

    private void RefreshWorkspaceFromSavedConfig()
    {
        var root = _workspaceService.Current.RootDirectory;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return;

        var state = _workspaceService.OpenFolderOrProject(root);
        var documentPath = ActiveTab?.FilePath;
        var resolved = _workspaceService.ResolveDocumentContext(documentPath);

        ApplyActiveProjectContext(resolved, documentPath, restoreSelection: false);
        LoadProjectScripts(_activeProjectContext);
        UpdateStaleState();
        OnPropertyChanged(nameof(ActiveContextSummary));
        OnPropertyChanged(nameof(ToolResolutionSummary));
        OnPropertyChanged(nameof(ServiceHealthTooltip));
        EditorDecorationsChanged?.Invoke();
    }

    private (ProjectScriptEntry Entry, string FilePath, string ScriptName)? ResolveTestEntry()
    {
        if (_activeProjectContext.Kind != WorkspaceKind.Project ||
            string.IsNullOrWhiteSpace(_activeProjectContext.RootDirectory) ||
            _activeProjectContext.ConfigError is not null)
        {
            return null;
        }

        var entry = ProjectScripts.FirstOrDefault(e =>
            !e.IsEnvironmentScript && string.Equals(e.Name, "test", StringComparison.Ordinal));
        if (entry is null)
        {
            return null;
        }

        var target = TestProtocol.ExtractScriptTarget(entry.Command);
        if (string.IsNullOrWhiteSpace(target))
        {
            return null;
        }

        var filePath = Path.GetFullPath(Path.Combine(_activeProjectContext.RootDirectory, target));
        if (!File.Exists(filePath))
        {
            return null;
        }

        return (entry, filePath, entry.Name);
    }

    [RelayCommand]
    public async Task RefreshTestsAsync()
    {
        var resolved = ResolveTestEntry();
        if (resolved is null)
        {
            TestCases.Clear();
            SelectedTestCase = null;
            TestStatusText = _activeProjectContext.Kind == WorkspaceKind.Project
                ? "测试: 未配置指向现存 .old8 文件的 test 脚本"
                : "测试: 需要包含 o8package.json 的项目";
            return;
        }

        _testEntryFilePath = resolved.Value.FilePath;
        if (!_lspClient.IsRunning)
        {
            await EnsureLspStartedAsync(_activeProjectContext.RootDirectory);
        }

        if (!_lspClient.IsRunning)
        {
            TestStatusText = "测试: LSP 未连接，无法静态发现";
            return;
        }

        try
        {
            var discovery = await _lspClient.DiscoverTestsAsync(_testEntryFilePath);
            if (discovery is null)
            {
                TestStatusText = "测试: 未能获取静态发现结果";
                return;
            }

            TestCases.Clear();
            SelectedTestCase = null;
            foreach (var item in discovery.Cases)
            {
                TestCases.Add(new TestCaseRowViewModel
                {
                    CaseId = item.Id,
                    Suite = item.Suite,
                    Name = item.Name,
                    FilePath = _testEntryFilePath,
                    Line = item.Line + 1,
                    Column = item.Column,
                    Status = "未运行"
                });
            }

            TestStatusText = TestCases.Count == 0
                ? "测试: 未发现 TestRunner.Describe/It 字面量用例（动态注册在运行时发现）"
                : $"测试: 发现 {TestCases.Count} 个用例";
        }
        catch (Exception ex)
        {
            TestStatusText = $"测试发现失败：{ex.Message}";
        }
    }

    [RelayCommand]
    public async Task RunAllTestsAsync()
    {
        if (TestCases.Count == 0)
        {
            await RefreshTestsAsync();
        }

        await RunTestsAsync(filters: null);
    }

    [RelayCommand]
    public async Task RunSelectedTestAsync()
    {
        if (SelectedTestCase is null)
        {
            StatusBarMessage = "请先在测试列表中选中一个用例。";
            return;
        }

        await RunTestsAsync([SelectedTestCase.CaseId]);
    }

    [RelayCommand]
    public async Task DebugSelectedTestAsync()
    {
        if (SelectedTestCase is null)
        {
            StatusBarMessage = "请先在测试列表中选中一个用例，再启动 DAP 测试调试。";
            return;
        }

        var resolved = ResolveTestEntry();
        if (resolved is null)
        {
            StatusBarMessage = "未配置可调试的 test 脚本入口。";
            return;
        }

        var testFile = resolved.Value.FilePath;
        var row = SelectedTestCase;
        if (row.Line <= 0)
        {
            StatusBarMessage = "动态发现的用例无法在静态测试树中启动单例调试，请先静态定义该用例。";
            return;
        }

        var sessionId = _debugSession.TryBeginStart($"DAP 测试：{row.Name}");
        if (sessionId is null)
        {
            return;
        }

        var sid = sessionId.Value;
        await ResetDebugSessionTokenAsync($"dap-{sid}");
        _activeDebugSessionId = sid;
        try
        {
            if (!await SaveDirtyDocumentsBeforeActionAsync(testFile))
            {
                _debugSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            var root = _activeProjectContext.RootDirectory;
            if (string.IsNullOrWhiteSpace(root))
            {
                root = Path.GetDirectoryName(testFile) ?? Directory.GetCurrentDirectory();
            }

            Debug.ClearRuntimeState();
            IsBottomDebugAreaVisible = true;
            BottomTabIndex = 4;

            var debugEnv = _workspaceService.ResolveEnvironmentVariables(BuildCurrentRunConfig(testFile), _activeProjectContext);
            var caps = await _dapClient.ConnectStdioAsync(root, debugEnv);
            if (!_debugSession.IsCurrentSession(sid)) return;
            Debug.ApplyCapabilities(caps);
            await SyncAllBreakpointsToDapAsync();

            var runId = $"test-debug-{DateTime.Now:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
            var eventsPath = Path.Combine(Path.GetTempPath(), $"old8lang-{runId}.jsonl");
            _pendingTestDebug = new PendingTestDebug(eventsPath, runId, row);
            await _dapClient.LaunchAsync(
                testFile,
                mode: "interpreter",
                stopOnEntry: Debug.StopOnEntry,
                noDebug: false,
                cwd: root,
                preprocessorSymbols: ParsePreprocessorSymbols(),
                testFilter: [row.CaseId],
                testEvents: eventsPath,
                testRunId: runId);
            if (caps.SupportsConfigurationDoneRequest)
            {
                await _dapClient.ConfigurationDoneAsync();
            }

            _debugSession.TryMarkRunning(sid);
            StatusBarMessage = $"正在调试测试 ({row.Suite} > {row.Name})";
        }
        catch (Exception ex)
        {
            _pendingTestDebug = null;
            _debugSession.CompleteFailed(sid, ex.Message);
            AppendOutput($"[DAP 测试] {ex.Message}\n");
        }
    }

    private void ProcessPendingTestDebug()
    {
        var pending = _pendingTestDebug;
        _pendingTestDebug = null;
        if (pending is null)
        {
            return;
        }

        var events = ReadTestEvents(pending.EventsPath);
        TryDeleteTempFile(pending.EventsPath);
        var summary = TestProtocol.Summarize(events);
        var caseEvent = events.FirstOrDefault(e =>
            string.Equals(e.Kind, "case", StringComparison.Ordinal) &&
            string.Equals(e.CaseId, pending.Row.CaseId, StringComparison.Ordinal));
        if (caseEvent is not null)
        {
            pending.Row.Status = caseEvent.Status ?? "unknown";
            pending.Row.DurationMs = caseEvent.DurationMs;
            pending.Row.Error = TestProtocol.StripAnsi(caseEvent.Error);
        }
        else if (!summary.Complete)
        {
            pending.Row.Status = "未完成";
            pending.Row.Error = summary.Error;
        }
        else if (string.Equals(summary.Status, "no-match", StringComparison.Ordinal))
        {
            pending.Row.Status = "未匹配";
            pending.Row.Error = "调试筛选未匹配到该用例";
        }
        else if (string.Equals(summary.Status, "failed", StringComparison.Ordinal))
        {
            pending.Row.Status = "脚本失败";
            pending.Row.Error = TestProtocol.StripAnsi(summary.Error);
        }
        else
        {
            pending.Row.Status = "未完成";
            pending.Row.Error = "调试会话未返回该用例结果";
        }

        TestRuns.Insert(0, new TestRunRecordViewModel(
            pending.RunId,
            DateTime.Now.ToString("HH:mm:ss"),
            $"调试:{summary.Status}",
            summary.Passed,
            summary.Total,
            $"DAP 单例调试：{pending.Row.Suite} > {pending.Row.Name}"));
        TestStatusText = $"测试调试: {summary.Status}（{summary.Passed}/{summary.Total} 通过）";
        AppendOutput($"[DAP 测试] {pending.Row.Suite} > {pending.Row.Name}：{pending.Row.Status}\n");
    }

    [RelayCommand]
    public async Task RerunFailedTestsAsync()
    {
        var failed = TestCases.Where(t => string.Equals(t.Status, "failed", StringComparison.Ordinal) ||
                                           string.Equals(t.Status, "未完成", StringComparison.Ordinal) ||
                                           string.Equals(t.Status, "脚本失败", StringComparison.Ordinal))
            .Select(t => t.CaseId)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (failed.Count == 0)
        {
            StatusBarMessage = "没有失败或未完成的测试用例可重跑。";
            return;
        }

        await RunTestsAsync(failed);
    }

    private async Task RunTestsAsync(IReadOnlyList<string>? filters)
    {
        var resolved = ResolveTestEntry();
        if (resolved is null)
        {
            TestStatusText = "测试: 未配置指向现存 .old8 文件的 test 脚本；可在 o8package.json 的 scripts 添加 \"test\": \"run tests/test_main.old8\"";
            StatusBarMessage = TestStatusText;
            return;
        }

        var entry = resolved.Value.Entry;
        var testFilePath = resolved.Value.FilePath;
        _testEntryFilePath = testFilePath;

        var configTab = OpenTabs.FirstOrDefault(t =>
            t.IsProjectConfig &&
            !string.IsNullOrWhiteSpace(_activeProjectContext.ConfigFilePath) &&
            string.Equals(t.FilePath, _activeProjectContext.ConfigFilePath, StringComparison.OrdinalIgnoreCase));
        if (configTab is { IsDirty: true })
        {
            if (configTab.CheckExternalModification())
            {
                StatusBarMessage = "项目配置已被外部修改，已中止测试运行；请先重载或覆盖保存。";
                return;
            }

            if (ConfirmSaveAndRunAsync is not null && !await ConfirmSaveAndRunAsync("测试"))
            {
                return;
            }

            try
            {
                await SaveTabAsync(configTab);
            }
            catch (Exception ex)
            {
                StatusBarMessage = $"保存配置失败：{ex.Message}，已中止测试运行。";
                return;
            }
        }

        var testTab = OpenTabs.FirstOrDefault(t =>
            string.Equals(t.FilePath, testFilePath, StringComparison.OrdinalIgnoreCase));
        if (testTab is { IsDirty: true })
        {
            if (ConfirmSaveAndRunAsync is not null && !await ConfirmSaveAndRunAsync(testTab.Title))
            {
                return;
            }

            try
            {
                await SaveTabAsync(testTab);
            }
            catch (Exception ex)
            {
                StatusBarMessage = $"保存测试入口失败：{ex.Message}，已中止测试运行。";
                return;
            }
        }

        var sessionLabel = filters is null ? "测试（全部）" : $"测试（{filters.Count} 个用例）";
        var sessionId = _runSession.TryBeginStart(sessionLabel);
        if (sessionId is null)
        {
            return;
        }

        var sid = sessionId.Value;
        var runId = $"test-{DateTime.Now:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
        var eventsPath = Path.Combine(Path.GetTempPath(), $"old8lang-{runId}.jsonl");
        var extraArgs = TestProtocol.BuildRunArguments(filters ?? [], eventsPath, runId);

        try
        {
            _runCts?.Cancel();
            _runCts = new CancellationTokenSource();
            var ct = _runCts.Token;

            ClearOutput();
            IsBottomDebugAreaVisible = true;
            BottomTabIndex = 4;
            IsProjectScriptRunning = true;
            ActiveProjectScript = entry;
            TestStatusText = filters is null
                ? "测试: 运行全部用例..."
                : $"测试: 运行筛选的 {filters.Count} 个用例...";
            StatusBarMessage = TestStatusText;

            if (!_runSession.TryMarkRunning(sid))
            {
                _runSession.CompleteExited(sid, null);
                return;
            }

            var commandUsesEnvFile = ProjectScriptIndex.CommandDeclaresEnvFile(entry.Command);
            var envVars = commandUsesEnvFile
                ? null
                : _workspaceService.ResolveEnvironmentVariables(BuildCurrentRunConfig(null), _activeProjectContext);
            AppendSessionOutput(sid, $">>> {(commandUsesEnvFile ? "(脚本显式 --env，跳过 IDE 环境注入) " : "")}run {entry.Name}");
            var projectRoot = _activeProjectContext.RootDirectory ?? string.Empty;

            var exitCode = await _runnerService.RunScriptAsync(
                entry.Name,
                projectRoot,
                extraArgs: extraArgs,
                environmentVariables: envVars,
                onOutput: line => AppendSessionOutput(sid, line + "\n"),
                onError: line => AppendSessionOutput(sid, "[stderr] " + line + "\n"),
                cancellationToken: ct);

            var events = ReadTestEvents(eventsPath);
            TryDeleteTempFile(eventsPath);
            ApplyTestRunResults(sid, events, filters, runId, exitCode);

            if (_runSession.CompleteExited(sid, exitCode))
            {
                AppendSessionOutput(sid, $"\n>>> 测试进程退出码：{exitCode}\n", allowAfterStop: true);
                StatusBarMessage = $"{TestStatusText}（退出码 {exitCode}）";
            }
        }
        catch (OperationCanceledException)
        {
            TryDeleteTempFile(eventsPath);
            TestRuns.Insert(0, new TestRunRecordViewModel(runId, DateTime.Now.ToString("HH:mm:ss"), "已取消（未完成）", 0, 0, "用户停止"));
            TestStatusText = "测试: 已取消（未完成）";
            if (_runSession.CompleteExited(sid, null))
            {
                AppendSessionOutput(sid, "\n>>> 已停止测试运行（未完成）。\n", allowAfterStop: true);
                StatusBarMessage = TestStatusText;
            }
        }
        catch (Exception ex)
        {
            TryDeleteTempFile(eventsPath);
            TestRuns.Insert(0, new TestRunRecordViewModel(runId, DateTime.Now.ToString("HH:mm:ss"), "失败", 0, 0, ex.Message));
            TestStatusText = $"测试运行失败：{ex.Message}";
            _runSession.CompleteFailed(sid, TestStatusText);
            AppendSessionOutput(sid, $"\n>>> 测试运行失败：{ex.Message}\n", allowAfterStop: true);
            StatusBarMessage = TestStatusText;
        }
        finally
        {
            IsProjectScriptRunning = false;
        }
    }

    private static IReadOnlyList<TestRunEventDto> ReadTestEvents(string path)
    {
        try
        {
            return File.Exists(path)
                ? TestProtocol.ParseEvents(File.ReadAllText(path, Encoding.UTF8))
                : [];
        }
        catch
        {
            return [];
        }
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 忽略临时文件清理失败
        }
    }

    private void ApplyTestRunResults(
        long sessionId,
        IReadOnlyList<TestRunEventDto> events,
        IReadOnlyList<string>? filters,
        string runId,
        int exitCode)
    {
        var summary = TestProtocol.Summarize(events);
        var caseEvents = events
            .Where(e => string.Equals(e.Kind, "case", StringComparison.Ordinal))
            .Where(e => !string.IsNullOrEmpty(e.CaseId))
            .GroupBy(e => e.CaseId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

        foreach (var row in TestCases)
        {
            if (caseEvents.TryGetValue(row.CaseId, out var ev))
            {
                row.Status = ev.Status ?? "unknown";
                row.DurationMs = ev.DurationMs;
                row.Error = TestProtocol.StripAnsi(ev.Error);
                continue;
            }

            if (filters is null || !filters.Contains(row.CaseId, StringComparer.Ordinal))
            {
                continue;
            }

            if (!summary.Complete)
            {
                row.Status = "未完成";
                row.Error = summary.Error;
            }
            else if (string.Equals(summary.Status, "no-match", StringComparison.Ordinal))
            {
                row.Status = "未匹配";
                row.Error = "筛选未匹配到该用例，未执行任何测试";
            }
            else if (string.Equals(summary.Status, "failed", StringComparison.Ordinal) && summary.Failed == 0)
            {
                row.Status = "脚本失败";
                row.Error = TestProtocol.StripAnsi(summary.Error);
            }
            else if (exitCode != 0 && summary.Passed == 0)
            {
                row.Status = "未完成";
                row.Error = $"测试进程以退出码 {exitCode} 结束，未获得用例结果";
            }
        }

        var knownCaseIds = TestCases.Select(t => t.CaseId).ToHashSet(StringComparer.Ordinal);
        foreach (var ev in caseEvents.Values)
        {
            if (knownCaseIds.Contains(ev.CaseId!) || ev.RuntimeDiscovered != true)
            {
                continue;
            }

            var row = new TestCaseRowViewModel
            {
                CaseId = ev.CaseId!,
                Suite = ev.Suite ?? "(未分组)",
                Name = ev.Case ?? "(未命名)",
                FilePath = _testEntryFilePath ?? "",
                Line = 0,
                Column = 0,
                IsRuntimeDiscovered = true,
                Status = ev.Status ?? "unknown",
                DurationMs = ev.DurationMs,
                Error = TestProtocol.StripAnsi(ev.Error)
            };
            TestCases.Add(row);
            knownCaseIds.Add(row.CaseId);
        }

        TestRuns.Insert(0, new TestRunRecordViewModel(
            runId,
            DateTime.Now.ToString("HH:mm:ss"),
            summary.Status,
            summary.Passed,
            summary.Total,
            filters is null ? "全部用例" : $"筛选 {filters.Count} 项"));
        TestStatusText = $"测试: {summary.Status}（{summary.Passed}/{summary.Total} 通过）";
        AppendSessionOutput(sessionId, $">>> 测试结果：{summary.Status}，通过 {summary.Passed}/{summary.Total}\n");

        if (!summary.Complete)
        {
            AppendSessionOutput(sessionId, $">>> {summary.Error}\n");
        }
        else if (summary.Error is not null)
        {
            AppendSessionOutput(sessionId, $">>> {TestProtocol.StripAnsi(summary.Error)}\n");
        }
    }

    [RelayCommand]
    public void RunSelectionInSession()
    {
        if (ActiveTab is not { IsOld8File: true } || ActiveTab.IsFormMode)
        {
            StatusBarMessage = "请先打开一个 .old8 源码文档，再把选区或当前语句发送到解释会话。";
            return;
        }

        RunSelectionInSessionRequested?.Invoke();
    }

    public async Task RunSnippetInSessionAsync(string code, int startLine)
    {
        if (ActiveTab is not { IsOld8File: true } tab)
        {
            StatusBarMessage = "请先打开一个 .old8 源码文档。";
            return;
        }

        var sourcePath = tab.FilePath;
        var root = _activeProjectContext.RootDirectory;
        if (string.IsNullOrWhiteSpace(root))
        {
            root = Path.GetDirectoryName(sourcePath) ?? Directory.GetCurrentDirectory();
        }

        var tool = _pathsResolver.ResolveCli(root);
        if (!tool.IsAvailable || string.IsNullOrWhiteSpace(tool.Command))
        {
            StatusBarMessage = tool.Error ?? "Old8Lang CLI 不可用，无法启动解释会话。";
            return;
        }

        var envVars = _activeProjectContext.Kind == WorkspaceKind.Project
            ? _workspaceService.ResolveEnvironmentVariables(BuildCurrentRunConfig(null), _activeProjectContext)
            : null;
        var envSignature = envVars is null
            ? ""
            : string.Join(";", envVars.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}={pair.Value}"));
        var sessionKey = $"{root}|{tool.Command}|{SelectedEnvironment}|{SelectedMode}|{envSignature}";
        if (_interpreterSession is not null &&
            !string.Equals(_sessionKey, sessionKey, StringComparison.Ordinal))
        {
            CloseInterpreterSession("项目环境或工具已变更，旧解释会话已关闭；本次发送将重新打开。");
        }

        if (_interpreterSession is null)
        {
            _sessionRoot = root;
            _sessionKey = sessionKey;
            InterpreterSessionClient? client = null;
            client = new InterpreterSessionClient(
                _pathsResolver,
                root,
                envVars,
                eventData =>
                {
                    if (string.Equals(eventData.Kind, "output", StringComparison.Ordinal) && eventData.Text is { Length: > 0 } text)
                    {
                        AppendSessionOutput(text);
                    }
                },
                stderr => AppendSessionOutput($"[stderr] {stderr}\n"),
                prompt => Dispatcher.UIThread.Invoke(() =>
                {
                    var value = StdinText;
                    StdinText = string.Empty;
                    if (string.IsNullOrEmpty(value) && prompt is { Length: > 0 })
                    {
                        StatusBarMessage = prompt;
                    }

                    return value;
                }),
                (reason, expected) => Dispatcher.UIThread.Post(() =>
                {
                    AppendSessionOutput($"[解释会话已退出] {reason}\n");
                    if (ReferenceEquals(_interpreterSession, client))
                    {
                        _interpreterSession = null;
                        _sessionKey = null;
                        _sessionRoot = null;
                        SessionStatusText = expected ? "解释会话: 已停止" : "解释会话: 已退出";
                    }

                    if (!expected)
                    {
                        StatusBarMessage = $"解释会话意外退出：{reason}";
                    }
                }));
            _interpreterSession = client;
        }

        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 5;
        var relative = path_relative(sourcePath, root);
        AppendSessionOutput($"\n>>> 解释会话 · {relative}:{startLine + 1}\n--- 发送的语句 ---\n{code}\n--- 执行结果 ---\n");
        SessionStatusText = "解释会话: 运行中...";
        StatusBarMessage = "解释会话运行中...";
        _sessionExecuting = true;
        try
        {
            var result = await _interpreterSession.ExecuteAsync(code, sourcePath, startLine);
            if (string.Equals(result.Status, "ok", StringComparison.Ordinal))
            {
                AppendSessionOutput(">>> 执行完成\n");
                SessionStatusText = "解释会话: 就绪";
                StatusBarMessage = "解释会话执行完成";
            }
            else if (string.Equals(result.Status, "cancelled", StringComparison.Ordinal))
            {
                AppendSessionOutput(">>> 当前片段已取消，解释会话与已有绑定保留\n");
                SessionStatusText = "解释会话: 就绪";
                StatusBarMessage = "解释会话当前执行已取消";
            }
            else
            {
                var error = result.Error ?? "执行失败";
                AppendSessionOutput($">>> 执行失败：{error}\n");
                SessionStatusText = "解释会话: 执行失败";
                StatusBarMessage = $"解释会话执行失败：{error.Split('\n')[0]}";
                if (!string.IsNullOrWhiteSpace(result.Source) && result.Line is { } line && line > 0)
                {
                    NavigateToLocationRequested?.Invoke(
                        result.Source,
                        line,
                        Math.Max(1, (result.Column ?? 0) + 1));
                }
            }
        }
        catch (Exception ex)
        {
            AppendSessionOutput($">>> 会话请求失败：{ex.Message}\n");
            SessionStatusText = "解释会话: 请求失败";
            StatusBarMessage = $"解释会话请求失败：{ex.Message}";
        }
        finally
        {
            _sessionExecuting = false;
        }
    }

    private static string path_relative(string filePath, string root)
    {
        try
        {
            return Path.GetRelativePath(root, filePath).Replace('\\', '/');
        }
        catch
        {
            return Path.GetFileName(filePath);
        }
    }

    private void AppendSessionOutput(string text)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _sessionBuffer.Append(text);
            if (_sessionBuffer.Length > 120_000)
            {
                _sessionBuffer.Remove(0, _sessionBuffer.Length - 90_000);
            }

            SessionOutputText = _sessionBuffer.ToString();
        });
    }

    [RelayCommand]
    public async Task ResetInterpreterSessionAsync()
    {
        if (_interpreterSession is null)
        {
            StatusBarMessage = "当前没有正在运行的 Old8Lang 解释会话。";
            return;
        }

        try
        {
            var result = await _interpreterSession.ResetAsync();
            AppendSessionOutput(string.Equals(result.Status, "ok", StringComparison.Ordinal)
                ? $">>> 解释会话已重置（resetCount={result.ResetCount ?? 0}）\n"
                : $">>> 解释会话重置失败：{result.Error ?? "未知错误"}\n");
            SessionStatusText = "解释会话: 已重置";
        }
        catch (Exception ex)
        {
            AppendSessionOutput($">>> 解释会话重置失败：{ex.Message}\n");
            StatusBarMessage = $"解释会话重置失败：{ex.Message}";
        }
    }

    [RelayCommand]
    public async Task CancelSessionExecutionAsync()
    {
        if (_interpreterSession is null || !_sessionExecuting)
        {
            StatusBarMessage = "当前没有正在执行的解释会话片段。";
            return;
        }

        try
        {
            var result = await _interpreterSession.CancelAsync();
            AppendSessionOutput(string.Equals(result.Status, "ok", StringComparison.Ordinal)
                ? ">>> 已请求取消当前片段（保留解释会话）\n"
                : $">>> 取消请求失败：{result.Error ?? "未知错误"}\n");
            StatusBarMessage = "已请求取消当前解释会话片段";
        }
        catch (Exception ex)
        {
            StatusBarMessage = $"取消解释会话片段失败：{ex.Message}";
        }
    }

    [RelayCommand]
    public void StopInterpreterSession()
    {
        if (_interpreterSession is null)
        {
            StatusBarMessage = "当前没有正在运行的 Old8Lang 解释会话。";
            return;
        }

        CloseInterpreterSession("用户停止了 Old8Lang 解释会话。");
    }

    private void CloseInterpreterSession(string reason)
    {
        if (_interpreterSession is null)
        {
            return;
        }

        var session = _interpreterSession;
        _interpreterSession = null;
        _sessionExecuting = false;
        _sessionKey = null;
        _sessionRoot = null;
        session.Dispose();
        AppendSessionOutput($">>> {reason}\n");
        SessionStatusText = "解释会话: 已停止";
    }

    public async Task RunProjectScriptAsync(ProjectScriptEntry entry)
    {
        if (entry.IsEnvironmentScript)
        {
            ProjectScriptStatus = $"{entry.DisplayLabel}：环境内脚本当前 CLI 不合并执行，已禁用运行。";
            StatusBarMessage = ProjectScriptStatus;
            return;
        }

        var workspace = _activeProjectContext;
        if (workspace.Kind != WorkspaceKind.Project || string.IsNullOrWhiteSpace(workspace.RootDirectory) || workspace.ConfigError is not null)
        {
            StatusBarMessage = workspace.ConfigError is not null
                ? $"项目配置错误，已中止脚本：{workspace.ConfigError}"
                : "请先打开包含 o8package.json 的项目目录后再运行脚本。";
            return;
        }

        var sessionId = _runSession.TryBeginStart($"脚本 {entry.DisplayLabel}");
        if (sessionId is null)
        {
            // 防重复启动
            return;
        }

        var sid = sessionId.Value;

        try
        {
            var configTab = OpenTabs.FirstOrDefault(t =>
                t.IsProjectConfig &&
                !string.IsNullOrWhiteSpace(workspace.ConfigFilePath) &&
                string.Equals(t.FilePath, workspace.ConfigFilePath, StringComparison.OrdinalIgnoreCase));
            if (configTab is not null)
            {
                var index = JsonSourceIndex.Parse(configTab.Document.Text);
                if (!index.IsValid)
                {
                    var line = index.ErrorOffset >= 0
                        ? JsonSourceIndex.LineFromOffset(configTab.Document.Text, index.ErrorOffset) + 1
                        : 1;
                    ActiveTab = configTab;
                    NavigateToLocationRequested?.Invoke(configTab.FilePath, line, 1);
                    ProjectScriptStatus = $"o8package.json 存在语法错误（第 {line} 行），已中止运行。";
                    StatusBarMessage = ProjectScriptStatus;
                    _runSession.CompleteFailed(sid, ProjectScriptStatus);
                    return;
                }

                if (configTab.IsDirty)
                {
                    if (configTab.CheckExternalModification())
                    {
                        ProjectScriptStatus = "项目配置已被外部修改，已中止运行；请先重载或覆盖保存。";
                        StatusBarMessage = ProjectScriptStatus;
                        _runSession.CompleteFailed(sid, ProjectScriptStatus);
                        return;
                    }

                    if (ConfirmSaveAndRunAsync is not null)
                    {
                        var confirmed = await ConfirmSaveAndRunAsync(entry.DisplayLabel);
                        if (!confirmed)
                        {
                            _runSession.CompleteExited(sid, null);
                            return;
                        }
                    }

                    try
                    {
                        await SaveTabAsync(configTab);
                    }
                    catch (Exception ex)
                    {
                        ProjectScriptStatus = $"保存配置失败：{ex.Message}（已中止运行，草稿保留）";
                        StatusBarMessage = ProjectScriptStatus;
                        _runSession.CompleteFailed(sid, ProjectScriptStatus);
                        return;
                    }
                }

                var latest = ProjectScriptIndex.Parse(configTab.Document.Text)
                    .FirstOrDefault(e => !e.IsEnvironmentScript && string.Equals(e.Name, entry.Name, StringComparison.Ordinal));
                if (latest is null)
                {
                    ProjectScriptStatus = $"脚本 “{entry.Name}” 已失效，请在配置中重新确认后运行。";
                    StatusBarMessage = ProjectScriptStatus;
                    _runSession.CompleteFailed(sid, ProjectScriptStatus);
                    return;
                }

                entry = latest;
            }

            _runCts?.Cancel();
            _runCts = new CancellationTokenSource();
            var ct = _runCts.Token;

            ClearOutput();
            IsBottomDebugAreaVisible = true;
            BottomTabIndex = 1;
            IsProjectScriptRunning = true;
            ActiveProjectScript = entry;
            HasLastScript = true;
            ProjectScriptStatus = $"运行中：{entry.DisplayLabel}（由脚本决定执行模式）";
            StatusBarMessage = ProjectScriptStatus;

            if (!_runSession.TryMarkRunning(sid))
            {
                _runSession.CompleteExited(sid, null);
                ProjectScriptStatus = $"{entry.DisplayLabel}：已停止";
                StatusBarMessage = ProjectScriptStatus;
                return;
            }

            // 脚本命令自带 --env 时由 CLI 决定环境文件优先级，IDE 不再注入进程环境覆盖它。
            var commandUsesEnvFile = ProjectScriptIndex.CommandDeclaresEnvFile(entry.Command);
            var envVars = commandUsesEnvFile
                ? null
                : _workspaceService.ResolveEnvironmentVariables(BuildCurrentRunConfig(null), _activeProjectContext);
            if (commandUsesEnvFile)
            {
                AppendSessionOutput(sid, ">>> 脚本命令显式使用 --env，已跳过 IDE 环境变量注入。\n");
            }

            AppendSessionOutput(sid, $">>> run {entry.Name}  (cwd={workspace.RootDirectory} · 由脚本决定执行模式)\n");

            var exitCode = await _runnerService.RunScriptAsync(
                entry.Name,
                workspace.RootDirectory,
                environmentVariables: envVars,
                onOutput: line => AppendSessionOutput(sid, line + "\n"),
                onError: line => AppendSessionOutput(sid, "[stderr] " + line + "\n"),
                cancellationToken: ct);

            if (_runSession.CompleteExited(sid, exitCode))
            {
                AppendSessionOutput(sid, $"\n>>> 进程退出，退出码：{exitCode}\n", allowAfterStop: true);
                ProjectScriptStatus = $"{entry.DisplayLabel}：退出码 {exitCode}";
                StatusBarMessage = ProjectScriptStatus;
            }
        }
        catch (OperationCanceledException)
        {
            if (_runSession.CompleteExited(sid, null))
            {
                AppendSessionOutput(sid, "\n>>> 已停止脚本。\n", allowAfterStop: true);
                ProjectScriptStatus = $"{entry.DisplayLabel}：已停止";
                StatusBarMessage = ProjectScriptStatus;
            }
        }
        catch (Exception ex)
        {
            if (_runSession.CompleteFailed(sid, ex.Message))
            {
                AppendSessionOutput(sid, $"\n>>> 脚本执行失败：{ex.Message}\n", allowAfterStop: true);
                ProjectScriptStatus = $"脚本执行失败：{ex.Message}";
                StatusBarMessage = ProjectScriptStatus;
            }
        }
        finally
        {
            if (_runSession.IsCurrentSession(sid) && _runSession.Snapshot.IsActive)
            {
                _runSession.CompleteFailed(sid, "脚本会话异常终止");
            }

            IsProjectScriptRunning = false;
        }
    }

    [RelayCommand]
    public async Task RunLastScriptAsync()
    {
        if (string.IsNullOrWhiteSpace(_lastScriptName))
        {
            StatusBarMessage = "没有可重跑的上次脚本。";
            return;
        }

        var entry = ProjectScripts.FirstOrDefault(e =>
            !e.IsEnvironmentScript && string.Equals(e.Name, _lastScriptName, StringComparison.Ordinal));
        if (entry is null)
        {
            _lastScriptName = null;
            HasLastScript = false;
            StatusBarMessage = "上次脚本已失效，请在项目树中重新选择。";
            return;
        }

        await RunProjectScriptAsync(entry);
    }

    public async Task NavigateToProjectScriptAsync(ProjectScriptEntry entry)
    {
        var configPath = _activeProjectContext.ConfigFilePath;
        if (configPath is null || !File.Exists(configPath)) return;

        await OpenFileAsync(configPath);
        ActiveProjectScript = ProjectScripts.FirstOrDefault(e =>
            e.IsEnvironmentScript == entry.IsEnvironmentScript &&
            string.Equals(e.Name, entry.Name, StringComparison.Ordinal) &&
            string.Equals(e.EnvironmentName, entry.EnvironmentName, StringComparison.Ordinal)) ?? entry;
        NavigateToLocationRequested?.Invoke(configPath, entry.KeyLine, entry.KeyColumn);
    }

    private (string? EntryPath, string? Error) ResolveProjectEntry()
    {
        if (_activeProjectContext.Kind != WorkspaceKind.Project)
        {
            return (null, "当前文档不属于项目，无法运行项目入口。");
        }

        if (_activeProjectContext.ConfigError is not null)
        {
            return (null, $"项目配置错误：{_activeProjectContext.ConfigError}");
        }

        return _workspaceService.ResolveEntryFile(BuildCurrentRunConfig(null), activeDocumentPath: null, _activeProjectContext);
    }

    private void ResetBreakpointVerification()
    {
        foreach (var breakpoint in Debug.Breakpoints)
        {
            breakpoint.State = BreakpointState.Pending;
            breakpoint.ActualLine = null;
            breakpoint.StatusMessage = null;
        }
    }

    // ==================== 内部辅助 ====================

    private void WireEvents()
    {
        _lspClient.DiagnosticsReceived += diagParams =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                var path = LspClient.FromDocumentUri(diagParams.Uri);
                var tab = OpenTabs.FirstOrDefault(t => string.Equals(t.FilePath, path, StringComparison.OrdinalIgnoreCase));
                if (tab is not null)
                {
                    if (!tab.IsOld8File)
                    {
                        return; // 非 Old8 文件不接收 LSP 语法诊断
                    }

                    if (diagParams.Version.HasValue && diagParams.Version.Value < tab.DocumentVersion)
                    {
                        return; // 丢弃过期版本的诊断
                    }

                    tab.ApplyLspDiagnostics(diagParams.Diagnostics);
                }

                RebuildProblemsList();
                EditorDecorationsChanged?.Invoke();
            });
        };

        _lspClient.TraceMessage += msg => AppendBuildLog(msg);
        _lspClient.ServerErrorReceived += err => AppendBuildLog($"[LSP stderr] {err}");
        _lspClient.ServerExited += () => Dispatcher.UIThread.Post(() => LspStatusText = "LSP: 已退出（可点击重启）");

        _runSession.StateChanged += snapshot =>
        {
            void Apply()
            {
                RunSessionState = snapshot.State;
                RunSessionStatusText = snapshot.StatusSummary;
            }

            if (Application.Current is null || Dispatcher.UIThread.CheckAccess()) Apply();
            else Dispatcher.UIThread.Post(Apply);
        };

        _debugSession.StateChanged += snapshot =>
        {
            void Apply()
            {
                Debug.ApplySessionSnapshot(snapshot);
                OnPropertyChanged(nameof(CanStartDebug));
                OnPropertyChanged(nameof(DebugStartTooltip));
            }

            if (Application.Current is null || Dispatcher.UIThread.CheckAccess()) Apply();
            else Dispatcher.UIThread.Post(Apply);
        };

        _workerClient.WorkerStderrReceived += line => AppendBuildLog("[Worker] " + line);

        _dapClient.OutputReceived += ev =>
        {
            var sid = _activeDebugSessionId;
            if (sid > 0 && _debugSession.IsCurrentSession(sid))
            {
                AppendOutput($"[{ev.Category}] {ev.Output}");
            }
        };
        _dapClient.ProtocolLog += log => AppendBuildLog(log);
        _dapClient.Terminated += () =>
        {
            var sid = _activeDebugSessionId;
            var generation = _dapClient.ConnectionGeneration;
            Dispatcher.UIThread.Post(() =>
            {
                if (sid != _activeDebugSessionId || generation != _dapClient.ConnectionGeneration) return;
                _breakpointSync.ResetSession();
                if (sid > 0)
                {
                    _debugSession.CompleteExited(sid);
                }

                ProcessPendingTestDebug();
                Debug.ClearRuntimeState();
                ResetBreakpointVerification();
                _ = ClearDebugInlineSnapshotAsync();
                EditorDecorationsChanged?.Invoke();
            });
        };
        _dapClient.Stopped += ev => Dispatcher.UIThread.Post(() => _ = HandleDapStoppedAsync(ev));
        _dapClient.Continued += _ev => Dispatcher.UIThread.Post(() =>
        {
            var sid = _activeDebugSessionId;
            if (sid > 0 && _debugSession.TryMarkRunning(sid))
            {
                Debug.ClearRuntimeState();
                _ = ClearDebugInlineSnapshotAsync();
                EditorDecorationsChanged?.Invoke();
            }
        });

        _workspaceService.ExternalFileChanged += changedPath =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                var tab = OpenTabs.FirstOrDefault(t => string.Equals(t.FilePath, changedPath, StringComparison.OrdinalIgnoreCase));
                tab?.CheckExternalModification();
                UpdateStaleState();
            });
        };
    }

    private async Task HandleDapStoppedAsync(DapStoppedEvent ev)
    {
        var sid = _activeDebugSessionId;
        var detail = string.IsNullOrEmpty(ev.Description) ? ev.Reason : $"{ev.Reason} ({ev.Description})";
        if (sid > 0 && !_debugSession.TryMarkPaused(sid, detail))
        {
            return;
        }

        await ClearDebugInlineSnapshotAsync();
        _debugPauseGeneration++;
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
            await _dapClient.SetFunctionBreakpointsAsync(Debug.FunctionBreakpoints.ToList());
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
        _debugSessionToken = token;
        _debugPauseGeneration = 0;
        _debugSnapshotFiles.Clear();
    }

    private async Task ClearDebugInlineSnapshotAsync()
    {
        _debugInlineHintsByFile.Clear();
        var files = _debugSnapshotFiles.ToArray();
        _debugSnapshotFiles.Clear();
        var token = string.IsNullOrWhiteSpace(_debugSessionToken) ? null : _debugSessionToken;
        var generation = _debugPauseGeneration;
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
            catch
            {
            }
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

        var token = _debugSessionToken;
        var generation = _debugPauseGeneration;
        var version = tab.DocumentVersion;
        var stoppedLine = Math.Max(0, frame.Line - 1);
        var updated = await _lspClient.UpdateDebugSnapshotAsync(
            sourcePath, frame.Id, stoppedLine, variables, clear: false,
            sessionId: token, pauseGeneration: generation, documentVersion: version);
        if (!updated)
        {
            return;
        }

        _debugSnapshotFiles.Add(sourcePath);
        if (token != _debugSessionToken || generation != _debugPauseGeneration || !_dapClient.IsConnected)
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
        if (token != _debugSessionToken || generation != _debugPauseGeneration ||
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
            _debugInlineHintsByFile.Remove(sourcePath);
        }
        else
        {
            _debugInlineHintsByFile[sourcePath] = hints;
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
        PreprocessorSymbols = ParsePreprocessorSymbols().ToList()
    };

    private IReadOnlyList<string> ParsePreprocessorSymbols()
        => PreprocessorSymbolsText.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private void UpdateStaleState()
    {
        var (entryPath, _) = ResolveCurrentEntry();
        if (entryPath is null) return;
        var fp = _workspaceService.ComputeBuildFingerprint(
            entryPath,
            SelectedMode,
            ParsePreprocessorSymbols(),
            SelectedEnvironment == DefaultEnvironmentLabel ? null : SelectedEnvironment);
        Artifact.CheckStale(fp);
    }

    private void RebuildProblemsList()
    {
        Problems.Clear();
        int errors = 0;
        int warnings = 0;
        var sourceFilter = ProblemSourceFilter;
        string NormalizeSourceBucket(string? source, bool projectInspection = false)
        {
            if (projectInspection) return "项目检查";
            if (source is not null && source.Contains("CLI", StringComparison.OrdinalIgnoreCase)) return "CLI 运行";
            return "语言服务";
        }

        bool SourceMatches(string bucket) => sourceFilter == "全部" || sourceFilter == bucket;

        foreach (var tab in OpenTabs)
        {
            var projectRoot = _activeProjectContext.RootDirectory;
            foreach (var d in tab.Diagnostics)
            {
                if (d.Severity == 1) errors++;
                else if (d.Severity == 2) warnings++;

                var sev = d.Severity switch
                {
                    1 => "错误",
                    2 => "警告",
                    3 => "信息",
                    _ => "提示"
                };

                if (ProblemSeverityFilter != "全部" && sev != ProblemSeverityFilter) continue;
                var source = string.IsNullOrWhiteSpace(d.Source) ? "Old8Lang LSP" : d.Source;
                if (!SourceMatches(NormalizeSourceBucket(source))) continue;
                if (!ProjectInspectionStore.MatchesProblemFilter(
                        sev, source, tab.FilePath, "全部", "全部", ProblemProjectFilter, projectRoot))
                {
                    continue;
                }

                Problems.Add(new ProblemItemViewModel(
                    sev,
                    tab.FilePath,
                    tab.Title,
                    d.Range.Start.Line + 1,
                    d.Range.Start.Character + 1,
                    d.Message,
                    source));
            }
        }

        var openPaths = OpenTabs.Select(t => t.FilePath).ToList();
        foreach (var issue in _projectInspectionStore.GetEffectiveIssues(openPaths))
        {
            var sev = issue.Severity switch
            {
                1 => "错误",
                2 => "警告",
                3 => "信息",
                _ => "提示"
            };
            if (issue.Severity == 1) errors++;
            else if (issue.Severity == 2) warnings++;
            if (ProblemSeverityFilter != "全部" && sev != ProblemSeverityFilter) continue;
            var source = string.IsNullOrWhiteSpace(issue.Source) ? "Old8Lang Project Inspection" : issue.Source;
            if (!SourceMatches("项目检查")) continue;
            if (!ProjectInspectionStore.MatchesProblemFilter(
                    sev, "项目检查", issue.FilePath, "全部", "全部", ProblemProjectFilter, issue.RootDirectory))
            {
                continue;
            }

            Problems.Add(new ProblemItemViewModel(
                sev,
                issue.FilePath,
                Path.GetFileName(issue.FilePath),
                issue.Line,
                issue.Column,
                issue.Message,
                issue.Code is { Length: > 0 } ? $"{source} [{issue.Code}]" : source));
        }

        if (_runDiagnostic is { } error)
        {
            errors++;
            if ((ProblemSeverityFilter is "全部" or "错误") && SourceMatches("CLI 运行") &&
                ProjectInspectionStore.MatchesProblemFilter(
                    "错误", "CLI 运行", error.FilePath, "全部", "全部", ProblemProjectFilter, _activeProjectContext.RootDirectory))
            {
                Problems.Insert(0, new ProblemItemViewModel("错误", error.FilePath, Path.GetFileName(error.FilePath),
                    error.Line, error.Column, error.Message, "Old8Lang CLI"));
            }
        }

        ErrorCount = errors;
        WarningCount = warnings;
    }

    partial void OnProblemSeverityFilterChanged(string value) => RebuildProblemsList();

    private void ClearRunDiagnostic()
    {
        if (_runDiagnostic is null) return;
        _runDiagnostic = null;
        RebuildProblemsList();
    }

    private void ClearOutput()
    {
        ClearRunDiagnostic();
        _outputBuffer.Clear();
        OutputText = "";
    }

    private void AppendSessionOutput(long sessionId, string text, bool allowAfterStop = false)
    {
        if (allowAfterStop)
        {
            if (!_runSession.IsCurrentSession(sessionId)) return;
        }
        else if (!_runSession.TryAcceptOutput(sessionId))
        {
            return;
        }

        AppendOutput(text);
    }

    private void AppendOutput(string text)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _outputBuffer.Append(text);
            if (_outputBuffer.Length > 200_000)
            {
                _outputBuffer.Remove(0, _outputBuffer.Length - 150_000);
            }

            OutputText = _outputBuffer.ToString();
        });
    }

    private void AppendBuildLog(string line)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _buildLogBuffer.AppendLine($"[{DateTime.Now:HH:mm:ss}] {line}");
            if (_buildLogBuffer.Length > 100_000)
            {
                _buildLogBuffer.Remove(0, _buildLogBuffer.Length - 80_000);
            }

            BuildLogText = _buildLogBuffer.ToString();
        });
    }

    private static string ComputeTextHash(string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash)[..16];
    }

    public async ValueTask DisposeAsync()
    {
        SaveSession();
        UnifiedSearch.Dispose();
        _astDebounceCts?.Cancel();
        _localDocDebounceCts?.Cancel();
        _runCts?.Cancel();
        _buildCts?.Cancel();
        _interpreterSession?.Dispose();
        _interpreterSession = null;
        _runnerService.Dispose();
        _workspaceService.Dispose();
        await _dapClient.DisposeAsync();
        await _workerClient.DisposeAsync();
        await _lspClient.DisposeAsync();
    }
}
