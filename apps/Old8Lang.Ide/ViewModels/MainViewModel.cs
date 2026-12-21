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
    private ShortcutPreset _shortcutPreset = ShortcutPreset.VSCode;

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

}
