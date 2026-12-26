using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Runner;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Worker;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.Services;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

/// <summary>
/// Old8Lang Avalonia IDE 主视图模型：编排工作区、多标签文档、LSP/AST、Worker 纯构建、CLI 运行、DAP 调试与性能分析。
/// 严格不直接引用任何执行后端或 AST 活对象。
/// </summary>
public partial class MainViewModel : ViewModelBase, IAsyncDisposable, ITestRunHost, IDocumentFileHost, IDocumentEditHost, IWorkspaceFolderOpenHost, IRunConfigurationHost, IStartupHost, IWorkspaceFileOperationsHost, IBreakpointEditHost, IInterpreterSessionHost, IWorkspaceBuildHost, IWorkspaceIndexStatusHost, IFormattedDocumentHost, IWorkspaceEditDocumentHost, ILanguageServiceLifecycleHost, IProjectInspectionHost, IUnifiedSearchHost, INavigationHistoryHost, ILspTextQueryHost, ILspNavigationQueryHost, ILspDocumentDecorationsHost, ILspHierarchySessionHost, IGlobalSettingsHost, ISourceNavigationHost, IDocumentFormsServiceHost, IChangeSignatureImpactHost, ICommandExecutionHost, ISessionPersistenceHost, IDebugSessionLifecycleHost
{
    private readonly ToolPathsResolver _pathsResolver = new();
    private readonly WorkspaceService _workspaceService = new();
    private readonly LspClient _lspClient;
    private readonly ILspFeatureGateway _lspFeatureGateway;
    private readonly TestDiscoveryService _testDiscoveryService;
    private readonly DocumentSaveService _documentSaveService;
    private readonly LspDocumentSessionService _lspDocumentSession;
    private readonly TestRunCoordinator _testRunCoordinator;
    private readonly DocumentSaveAllService _documentSaveAllService;
    private readonly DocumentFileService _documentFileService;
    private readonly DocumentEditService _documentEditService;
    private readonly WorkspaceFolderOpenService _workspaceFolderOpenService;
    private readonly RunConfigurationService _runConfigurationService;
    private readonly StartupService _startupService;
    private readonly WorkspaceFileOperationsService _workspaceFileOperationsService;
    private readonly BreakpointEditService _breakpointEditService;
    private readonly InterpreterSessionService _interpreterSessionService;
    private readonly WorkspaceBuildService _workspaceBuildService;
    private readonly WorkspaceIndexStatusService _workspaceIndexStatusService;
    private readonly DocumentFormatService _documentFormatService;
    private readonly ProjectInspectionService _projectInspectionService;
    private readonly NavigationHistoryService _navigationHistoryService;
    private readonly LspTextQueryService _lspTextQueryService;
    private readonly LspNavigationQueryService _lspNavigationQueryService;
    internal TimeSpan FormattingRequestTimeout { get; set; } = TimeSpan.FromSeconds(10);
    internal bool IsLspRequestAvailable => _lspClient.IsRunning || _lspFeatureGateway.IsRequestAvailable;
    public bool IsLspStillChecking => _workspaceIndexIncomplete || _projectInspectionService.IsInspecting;
    public event Action<DocumentTabViewModel>? FormattingStarted;
    public event Action<DocumentTabViewModel>? FormattingApplied;
    private readonly ProcessRunnerService _runnerService;
    private readonly ToolingWorkerClient _workerClient;
    private readonly DapClient _dapClient;
    private readonly DebugSessionSyncService _debugSessionSync;
    private const string DefaultEnvironmentLabel = WorkspaceExplorerViewModel.DefaultEnvironmentLabel;
    private WorkspaceState _activeProjectContext = new();
    private string? _activeContextKey;
    private bool _isSwitchingProjectContext;
    private readonly Dictionary<string, ProjectContextSelection> _projectSelections = new(
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
    private sealed record ProjectContextSelection(ExecutionMode Mode, string Environment, string? TargetId);
    private CancellationTokenSource? _runCts;
    private readonly ExecutionSessionController _runSession = new();
    private readonly DebugSessionController _debugSession = new();
    private string? _lastScriptName;
    public WorkspaceExplorerViewModel WorkspaceExplorer { get; } = new();
    public DocumentTabsViewModel DocumentTabs { get; } = new();
    public LspNavigationCoordinator LspNavigation { get; } = new();
    public DebugSessionViewModel DebugSession { get; } = new();
    public TestExplorerViewModel TestExplorer { get; } = new();
    public ExecutionOutputViewModel ExecutionOutput { get; } = new();
    public DebugViewModel Debug => DebugSession.Debug;

    public MainViewModel() : this(null, null) { }
    public MainViewModel(IdeSettingsStore? settingsStore) : this(settingsStore, null) { }

    public MainViewModel(IdeSettingsStore? settingsStore, ILspFeatureGateway? lspFeatureGateway)
    {
        var resolvedSettingsStore = settingsStore ?? new IdeSettingsStore();
        _lspClient = new LspClient(_pathsResolver);
        _lspDocumentDecorationsService = new LspDocumentDecorationsService(_lspClient, this);
        _lspFeatureGateway = lspFeatureGateway ?? new LspClientFeatureGateway(
            _lspClient,
            isCall => isCall ? _lspDocumentDecorationsService.Capabilities.CallHierarchy : _lspDocumentDecorationsService.Capabilities.TypeHierarchy);
        _lspHierarchySessionService = new LspHierarchySessionService(_lspFeatureGateway, this);
        _globalSettingsService = new GlobalSettingsService(_pathsResolver, resolvedSettingsStore, this);
        var formattingService = new DocumentFormattingService(_lspFeatureGateway, () => FormattingRequestTimeout);
        _testDiscoveryService = new TestDiscoveryService(_lspClient);
        _documentSaveService = new DocumentSaveService(
            _lspClient,
            () => OpenTabs,
            () => _activeProjectContext,
            labels => ConfirmSaveDirtyFilesAsync is not null ? ConfirmSaveDirtyFilesAsync(labels) : null,
            () => RefreshWorkspaceIndexStatusAsync(),
            RefreshWorkspaceFromSavedConfig,
            () => _ = RefreshTestsAsync(),
            message => StatusBarMessage = message);
        _runnerService = new ProcessRunnerService(_pathsResolver);
        _workerClient = new ToolingWorkerClient(_pathsResolver);
        _dapClient = new DapClient(_pathsResolver);
        _testRunCoordinator = new TestRunCoordinator(_runnerService, _workspaceService, _runSession, TestExplorer, this);
        _documentSaveAllService = new DocumentSaveAllService(
            () => OpenTabs,
            async tab =>
            {
                var outcome = await PrepareSaveFormattingAsync(tab);
                return (outcome.Abort, outcome.SkipReason, outcome.AbortMessage);
            },
            tab => _documentSaveService.SaveTabAsync(tab),
            message => StatusBarMessage = message);
        _debugSessionSync = new DebugSessionSyncService(
            _dapClient,
            _lspClient,
            DebugSession,
            _debugSession,
            new FileBreakpointSyncCoordinator(),
            FindOpenTabByPath,
            SelectDebugFrameAsync,
            AppendBuildLog,
            () => EditorDecorationsChanged?.Invoke());

        Ast = new AstViewModel();
        _lspDocumentSession = new LspDocumentSessionService(
            _lspClient,
            Ast,
            DocumentTabs.DocumentOutline,
            () => ActiveTab,
            () => PreprocessorSymbolsText,
            text => LspStatusText = text,
            AppendBuildLog,
            OnLspStarted,
            PushProjectConfigurationAsync,
            RefreshWorkspaceIndexStatusAsync,
            text => CurrentSymbolName = text,
            UpdateCaretContext);
        _documentFileService = new DocumentFileService(
            _workspaceService,
            _lspClient,
            _lspDocumentSession,
            _documentSaveService,
            this);
        _documentEditService = new DocumentEditService(
            _lspClient,
            _lspDocumentDecorationsService,
            Ast,
            DebugSession,
            this,
            AppendBuildLog);
        _workspaceFolderOpenService = new WorkspaceFolderOpenService(
            _workspaceService,
            WorkspaceExplorer,
            this);
        _runConfigurationService = new RunConfigurationService(_workspaceService, this);
        _startupService = new StartupService(_workspaceService, resolvedSettingsStore, _lspClient, this);
        _workspaceFileOperationsService = new WorkspaceFileOperationsService(
            _workspaceService, WorkspaceExplorer, _dapClient, _debugSessionSync, this);
        _breakpointEditService = new BreakpointEditService(_dapClient, _debugSessionSync, DebugSession, this);
        _debugSessionLifecycleService = new DebugSessionLifecycleService(_dapClient, _lspClient, _workspaceService, _debugSession, DebugSession, _debugSessionSync, _runConfigurationService, _documentSaveService, TestExplorer, this);
        _interpreterSessionService = new InterpreterSessionService(_workspaceService, _pathsResolver, _runConfigurationService, this);
        _workspaceBuildService = new WorkspaceBuildService(_runConfigurationService, _documentSaveService, _workspaceService, _workerClient, this);
        _workspaceIndexStatusService = new WorkspaceIndexStatusService(_lspClient, this);
        _documentFormatService = new DocumentFormatService(formattingService, this);
        _projectInspectionService = new ProjectInspectionService(_lspClient, _lspDocumentSession, _workspaceService, this);
        _projectTrustService = new ProjectTrustService(
            _lspClient, new ProjectTrustStore(resolvedSettingsStore.SettingsFilePath), this);
        _navigationHistoryService = new NavigationHistoryService(this);
        _sourceNavigationService = new SourceNavigationService(_navigationHistoryService, this);
        _documentFormsService = new DocumentFormsService(_workspaceService, _debugSessionSync, this);
        _sessionPersistenceService = new SessionPersistenceService(_workspaceService, _runConfigurationService, this);
        _lspTextQueryService = new LspTextQueryService(_lspClient, _lspFeatureGateway, this);
        _lspNavigationQueryService = new LspNavigationQueryService(_lspClient, this);
        Artifact = new ArtifactViewModel();
        ExecutionOutput.PropertyChanged += (_, e) => OnPropertyChanged(e.PropertyName);
        TestExplorer.PropertyChanged += (_, e) =>
            OnPropertyChanged(e.PropertyName == nameof(TestExplorerViewModel.StatusText)
                ? nameof(TestStatusText)
                : e.PropertyName);
        Profiler = new ProfilerViewModel();
        CommandRegistry = IdeCommandRegistry.CreateDefault();
        _commandExecutionService = new CommandExecutionService(_workspaceService, CommandRegistry, _recentHistoryService, this);
        var unifiedSearchService = new UnifiedSearchService(_workspaceService, _lspClient, this);
        UnifiedSearch = new UnifiedSearchViewModel(
            CommandRegistry,
            BuildCommandContext,
            () => [.. _recentHistoryService.RecentFiles],
            () => [.. _recentHistoryService.RecentCommandIds],
            ct => Task.Run(() => _workspaceService.ListWorkspaceFiles(cancellationToken: ct), ct),
            unifiedSearchService.SearchSymbolsAsync,
            unifiedSearchService.ExecuteItemAsync);
        Settings = new SettingsViewModel(
            CommandRegistry,
            resolvedSettingsStore.SettingsFilePath,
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
    public ProfilerViewModel Profiler { get; }
    public IdeCommandRegistry CommandRegistry { get; }
    public UnifiedSearchViewModel UnifiedSearch { get; }
    public SettingsViewModel Settings { get; }
    public NewProjectViewModel NewProject { get; }
    public IdeSettings CurrentSettings { get; private set; } = IdeSettings.CreateDefault();
    public event Action<IdeSettings>? SettingsApplied;
    public event Action<ShortcutPreset>? ShortcutPresetChanged;

    public ObservableCollection<FileTreeNode> FileTree => WorkspaceExplorer.FileTree;
    public ObservableCollection<DocumentTabViewModel> OpenTabs => DocumentTabs.OpenTabs;
    public ObservableCollection<LspDocumentSymbol> DocumentOutline => DocumentTabs.DocumentOutline;
    public ObservableCollection<TextSearchMatch> SearchMatches => DocumentTabs.SearchMatches;
    public ObservableCollection<LspWorkspaceSymbol> WorkspaceSymbols => DocumentTabs.WorkspaceSymbols;
    public ObservableCollection<ProblemItemViewModel> Problems => LspNavigation.Problems;
    public ObservableCollection<ReferenceItemViewModel> References => LspNavigation.References;
    public ObservableCollection<string> AvailableEnvironments => WorkspaceExplorer.AvailableEnvironments;
    public ObservableCollection<ProjectScriptEntry> ProjectScripts => WorkspaceExplorer.ProjectScripts;
    public ObservableCollection<RunTargetOption> RunTargets => WorkspaceExplorer.RunTargets;
    public ObservableCollection<TestCaseRowViewModel> TestCases => TestExplorer.TestCases;
    public ObservableCollection<TestRunRecordViewModel> TestRuns => TestExplorer.TestRuns;

    public TestCaseRowViewModel? SelectedTestCase
    {
        get => TestExplorer.SelectedTestCase;
        set
        {
            if (ReferenceEquals(TestExplorer.SelectedTestCase, value)) return;
            TestExplorer.SelectedTestCase = value;
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    public partial RunTargetOption? SelectedRunTarget { get; set; }

    [ObservableProperty]
    public partial ExecutionSessionState RunSessionState { get; set; } = ExecutionSessionState.Idle;

    [ObservableProperty]
    public partial string RunSessionStatusText { get; set; } = "空闲";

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
    public partial DocumentTabViewModel? ActiveTab { get; set; }

    [ObservableProperty]
    public partial ExecutionMode SelectedMode { get; set; } = ExecutionMode.Interpreter;

    [ObservableProperty]
    public partial string SelectedEnvironment { get; set; } = DefaultEnvironmentLabel;

    [ObservableProperty]
    public partial string PreprocessorSymbolsText { get; set; } = "";

    [ObservableProperty]
    public partial string WorkspaceTitle { get; set; } = "未打开工作区（可直接打开单个 .old8 文件）";

    [ObservableProperty]
    public partial string StatusBarMessage { get; set; } = "就绪";

    [ObservableProperty]
    public partial string SessionStatusText { get; set; } = "解释会话: 空闲";

    private string? _testEntryFilePath;
    private string _workspaceIndexDetailText = "";
    private bool _workspaceIndexIncomplete;

    [ObservableProperty]
    public partial string LspStatusText { get; set; } = "LSP: 未连接";

    [ObservableProperty]
    public partial string WorkerStatusText { get; set; } = "Worker: 待命";

    [ObservableProperty]
    public partial string WorkspaceIndexStatusText { get; set; } = "索引: 未连接";

    [ObservableProperty]
    public partial string SearchQuery { get; set; } = "";

    [ObservableProperty]
    public partial string WorkspaceSymbolQuery { get; set; } = "";

    [ObservableProperty]
    public partial string ProblemSeverityFilter { get; set; } = "全部";

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial bool IsBuilding { get; set; }

    [ObservableProperty]
    public partial bool LspTraceEnabled { get; set; }

    [ObservableProperty]
    public partial int LeftTabIndex { get; set; } // 0=Files, 1=Outline, 2=Search, 3=Debug

    [ObservableProperty]
    public partial int RightTabIndex { get; set; } // 0=AST, 1=VM, 2=IL

    [ObservableProperty]
    public partial int BottomTabIndex { get; set; } // 0=Problems, 1=Output, 2=Build/LSP, 3=Profiler

    [ObservableProperty]
    public partial bool IsLeftSidebarVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool IsRightInspectorVisible { get; set; }

    [ObservableProperty]
    public partial bool IsBottomDebugAreaVisible { get; set; } = true;

    [ObservableProperty]
    public partial UiThemePreference ThemePreference { get; set; } = UiThemePreference.System;

    [ObservableProperty]
    public partial UiDensity DensityPreference { get; set; } = UiDensity.Standard;

    [ObservableProperty]
    public partial bool HighContrastEnabled { get; set; }

    [ObservableProperty]
    public partial UiMotionPreference MotionPreference { get; set; } = UiMotionPreference.System;

    [ObservableProperty]
    public partial bool DoubleShiftSearchEnabled { get; set; } = true;

    [ObservableProperty]
    public partial int DoubleShiftWindowMs { get; set; } = NavigationSettings.DefaultDoubleShiftWindowMs;

    [ObservableProperty]
    public partial ShortcutPreset ShortcutPreset { get; set; } = ShortcutPreset.VSCode;

    [ObservableProperty]
    public partial bool UseIslandsLayout { get; set; } = true;

    [ObservableProperty]
    public partial bool EnableWindowTransparency { get; set; } = true;

    [ObservableProperty]
    public partial double LeftPaneWidth { get; set; } = LayoutRules.DefaultLeftWidth;

    [ObservableProperty]
    public partial double RightPaneWidth { get; set; } = LayoutRules.DefaultRightWidth;

    [ObservableProperty]
    public partial double BottomPaneHeight { get; set; } = LayoutRules.DefaultBottomHeight;

    [ObservableProperty]
    public partial int ErrorCount { get; set; }

    [ObservableProperty]
    public partial int WarningCount { get; set; }

    [ObservableProperty]
    public partial string CurrentSymbolName { get; set; } = "";

    [ObservableProperty]
    public partial string CaretPositionText { get; set; } = "Ln 1, Col 1";

    [ObservableProperty]
    public partial ProjectScriptEntry? ActiveProjectScript { get; set; }

    [ObservableProperty]
    public partial string ProjectScriptStatus { get; set; } = "未选择脚本";

    [ObservableProperty]
    public partial bool HasLastScript { get; set; }

    [ObservableProperty]
    public partial bool IsProjectScriptRunning { get; set; }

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
        _ = value;
        OnPropertyChanged(nameof(WorkspaceDisplayName));
        OnPropertyChanged(nameof(WorkspaceFullPathTooltip));
    }

    partial void OnLspStatusTextChanged(string value)
    {
        _ = value;
        OnPropertyChanged(nameof(IsLspConnected));
        OnPropertyChanged(nameof(ServiceHealthBadgeText));
        OnPropertyChanged(nameof(ServiceHealthTooltip));
    }

    partial void OnWorkerStatusTextChanged(string value)
    {
        _ = value;
        OnPropertyChanged(nameof(ServiceHealthTooltip));
    }

    partial void OnWorkspaceIndexStatusTextChanged(string value)
    {
        _ = value;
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
