using System.Collections.ObjectModel;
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
    string Label);

/// <summary>
/// Old8Lang Avalonia IDE 主视图模型：编排工作区、多标签文档、LSP/AST、Worker 纯构建、CLI 运行、DAP 调试与性能分析。
/// 严格不直接引用任何执行后端或 AST 活对象。
/// </summary>
public partial class MainViewModel : ViewModelBase, IAsyncDisposable
{
    private readonly ToolPathsResolver _pathsResolver = new();
    private readonly WorkspaceService _workspaceService = new();
    private readonly LspClient _lspClient;
    private readonly ProcessRunnerService _runnerService;
    private readonly ToolingWorkerClient _workerClient;
    private readonly DapClient _dapClient;

    private CancellationTokenSource? _astDebounceCts;
    private CancellationTokenSource? _localDocDebounceCts;
    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _buildCts;
    private readonly StringBuilder _outputBuffer = new();
    private readonly StringBuilder _buildLogBuffer = new();
    private string? _lastScriptName;

    public MainViewModel()
    {
        _lspClient = new LspClient(_pathsResolver);
        _runnerService = new ProcessRunnerService(_pathsResolver);
        _workerClient = new ToolingWorkerClient(_pathsResolver);
        _dapClient = new DapClient(_pathsResolver);

        Ast = new AstViewModel();
        Artifact = new ArtifactViewModel();
        Debug = new DebugViewModel();
        Profiler = new ProfilerViewModel();

        WireEvents();
    }

    public AstViewModel Ast { get; }
    public ArtifactViewModel Artifact { get; }
    public DebugViewModel Debug { get; }
    public ProfilerViewModel Profiler { get; }

    public ObservableCollection<FileTreeNode> FileTree { get; } = [];
    public ObservableCollection<DocumentTabViewModel> OpenTabs { get; } = [];
    public ObservableCollection<LspDocumentSymbol> DocumentOutline { get; } = [];
    public ObservableCollection<TextSearchMatch> SearchMatches { get; } = [];
    public ObservableCollection<LspWorkspaceSymbol> WorkspaceSymbols { get; } = [];
    public ObservableCollection<ProblemItemViewModel> Problems { get; } = [];
    public ObservableCollection<ReferenceItemViewModel> References { get; } = [];
    public ObservableCollection<string> AvailableEnvironments { get; } = ["(默认)"];
    public ObservableCollection<ProjectScriptEntry> ProjectScripts { get; } = [];

    public IReadOnlyList<ExecutionMode> AvailableModes { get; } =
        [ExecutionMode.Interpreter, ExecutionMode.Vm, ExecutionMode.Il];

    [ObservableProperty]
    private DocumentTabViewModel? _activeTab;

    [ObservableProperty]
    private ExecutionMode _selectedMode = ExecutionMode.Interpreter;

    [ObservableProperty]
    private string _selectedEnvironment = "(默认)";

    [ObservableProperty]
    private string _preprocessorSymbolsText = "";

    [ObservableProperty]
    private string _workspaceTitle = "未打开工作区（可直接打开单个 .old8 文件）";

    [ObservableProperty]
    private string _statusBarMessage = "就绪";

    [ObservableProperty]
    private string _lspStatusText = "LSP: 未连接";

    [ObservableProperty]
    private string _workerStatusText = "Worker: 待命";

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

    partial void OnThemePreferenceChanged(UiThemePreference value) =>
        IdeAppearance.ApplyTheme(Application.Current, value);

    partial void OnDensityPreferenceChanged(UiDensity value) =>
        IdeAppearance.ApplyDensity(Application.Current, value);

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
    }

    [RelayCommand]
    public void ToggleLeftSidebar() => IsLeftSidebarVisible = !IsLeftSidebarVisible;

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
    public void ShowProjectSearch()
    {
        IsLeftSidebarVisible = true;
        LeftTabIndex = 2;
    }

    [RelayCommand]
    public void ToggleDensity() =>
        DensityPreference = DensityPreference == UiDensity.Standard ? UiDensity.Compact : UiDensity.Standard;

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

    public IReadOnlyList<string> SeverityFilterOptions { get; } = ["全部", "错误", "警告"];

    public event Action<string, int, int>? NavigateToLocationRequested;
    public event Action? EditorDecorationsChanged;
    public event Action? LayoutResetRequested;

    partial void OnSelectedModeChanged(ExecutionMode value)
    {
        if (value == ExecutionMode.Interpreter && RightTabIndex != 0)
        {
            RightTabIndex = 0;
        }

        UpdateStaleState();
    }

    partial void OnSelectedEnvironmentChanged(string value) => UpdateStaleState();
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
        EditorDecorationsChanged?.Invoke();
    }

    public async Task InitializeAsync()
    {
        var session = _workspaceService.ResolveStartupSession(_workspaceService.LoadSessionState());
        var uiPreferences = IdeUiPreferences.FromSession(session);
        ThemePreference = uiPreferences.Theme;
        DensityPreference = uiPreferences.Density;
        LeftPaneWidth = uiPreferences.LeftPaneWidth;
        RightPaneWidth = uiPreferences.RightPaneWidth;
        BottomPaneHeight = uiPreferences.BottomPaneHeight;
        IsLeftSidebarVisible = uiPreferences.IsLeftSidebarVisible;
        IsRightInspectorVisible = uiPreferences.IsRightInspectorVisible;
        IsBottomDebugAreaVisible = uiPreferences.IsBottomDebugAreaVisible;
        LeftTabIndex = uiPreferences.LeftTabIndex;
        RightTabIndex = uiPreferences.RightTabIndex;
        BottomTabIndex = uiPreferences.BottomTabIndex;
        IdeAppearance.Apply(Application.Current, ThemePreference, DensityPreference);

        if (session.SelectedMode is { } savedMode)
        {
            SelectedMode = savedMode;
        }

        if (session.PreprocessorSymbols.Count > 0)
        {
            PreprocessorSymbolsText = string.Join(";", session.PreprocessorSymbols);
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
                await _lspClient.DidOpenAsync(tab.FilePath, tab.Document.Text, tab.DocumentVersion);
                tab.IsLspOpened = true;
            }
        }

        RefreshLocalDocumentState(tab);
        await RefreshActiveDocumentIntelligenceAsync(tab);
        StatusBarMessage = $"已打开：{fullPath}";
    }

    public async Task OpenFolderAsync(string folderPath)
    {
        var state = _workspaceService.OpenFolderOrProject(folderPath);
        FileTree.Clear();
        foreach (var node in _workspaceService.BuildFileTree())
        {
            FileTree.Add(node);
        }

        AvailableEnvironments.Clear();
        AvailableEnvironments.Add("(默认)");
        foreach (var env in state.AvailableEnvironments)
        {
            AvailableEnvironments.Add(env);
        }

        SelectedEnvironment = "(默认)";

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

        LoadProjectScripts(state);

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
            await SaveTabAsync(tab);
            tab.LocalStatusMessage = "已保存到磁盘。";
            StatusBarMessage = $"已保存：{tab.Title}";
        }
        catch (Exception ex)
        {
            tab.LocalStatusMessage = $"保存失败：{ex.Message}（缓冲区与草稿已保留）";
            StatusBarMessage = $"保存失败：{ex.Message}";
        }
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

        var idx = OpenTabs.IndexOf(tab);
        OpenTabs.Remove(tab);
        if (ActiveTab == tab)
        {
            ActiveTab = OpenTabs.Count > 0 ? OpenTabs[Math.Clamp(idx - 1, 0, OpenTabs.Count - 1)] : null;
        }
    }

    [RelayCommand]
    public async Task BuildAsync()
    {
        if (!await SaveDirtyDocumentsBeforeActionAsync()) return;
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

        _buildCts?.Cancel();
        _buildCts = new CancellationTokenSource();
        var ct = _buildCts.Token;

        IsBuilding = true;
        WorkerStatusText = "Worker: 编译中...";
        BottomTabIndex = 2;

        try
        {
            var symbols = ParsePreprocessorSymbols();
            var envName = SelectedEnvironment == "(默认)" ? null : SelectedEnvironment;
            var fingerprint = _workspaceService.ComputeBuildFingerprint(entryPath, SelectedMode, symbols, envName);
            var envVars = _workspaceService.ResolveEnvironmentVariables(BuildCurrentRunConfig(entryPath));

            var request = new BuildRequestDto(
                RequestId: Guid.NewGuid().ToString("N")[..10],
                EntryFilePath: entryPath,
                RootDirectory: _workspaceService.Current.RootDirectory ?? Path.GetDirectoryName(entryPath),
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
        var envName = SelectedEnvironment == "(默认)" ? null : SelectedEnvironment;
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
    public Task RunAsync() => RunInternalAsync(syntaxCheckOnly: false, enableProfiler: false);

    [RelayCommand]
    public Task RunProjectEntryAsync() => RunInternalAsync(syntaxCheckOnly: false, enableProfiler: false, projectEntryOnly: true);

    [RelayCommand]
    public Task SyntaxCheckAsync() => RunInternalAsync(syntaxCheckOnly: true, enableProfiler: false);

    [RelayCommand]
    public Task ProfileAsync() => RunInternalAsync(syntaxCheckOnly: false, enableProfiler: true);

    private async Task RunInternalAsync(bool syntaxCheckOnly, bool enableProfiler, bool projectEntryOnly = false)
    {
        if (!await SaveDirtyDocumentsBeforeActionAsync()) return;
        var (entryPath, error) = projectEntryOnly ? ResolveProjectEntry() : ResolveCurrentEntry();
        if (entryPath is null)
        {
            StatusBarMessage = error ?? "无法确定运行入口。";
            return;
        }

        if (!DocumentClassifier.IsOld8Source(entryPath))
        {
            StatusBarMessage = "运行入口必须是 .old8 源码文件。";
            return;
        }

        _runCts?.Cancel();
        _runCts = new CancellationTokenSource();
        var ct = _runCts.Token;

        ClearOutput();
        BottomTabIndex = enableProfiler ? 3 : 1;
        IsRunning = true;

        string? perfJsonPath = enableProfiler
            ? Path.Combine(Path.GetTempPath(), $"old8lang-perf-{Guid.NewGuid():N}.json")
            : null;
        string? sourceHash = enableProfiler && File.Exists(entryPath)
            ? ComputeTextHash(await File.ReadAllTextAsync(entryPath, ct))
            : null;

        try
        {
            var symbols = ParsePreprocessorSymbols();
            var runCfg = BuildCurrentRunConfig(entryPath);
            var envVars = _workspaceService.ResolveEnvironmentVariables(runCfg);

            var actionLabel = syntaxCheckOnly ? "语法检查" : enableProfiler ? "性能分析" : $"运行 ({SelectedMode})";
            AppendOutput($">>> {actionLabel}: {entryPath}\n");
            StatusBarMessage = $"正在{actionLabel}...";

            var exitCode = await _runnerService.RunFileAsync(
                entryPath,
                SelectedMode,
                symbols,
                workingDirectory: runCfg.WorkingDirectory,
                environmentVariables: envVars,
                syntaxCheckOnly: syntaxCheckOnly,
                perfOutputJsonPath: perfJsonPath,
                perfDetailed: enableProfiler && SelectedMode == ExecutionMode.Interpreter,
                cancellationToken: ct);

            AppendOutput($"\n>>> 进程退出，退出码：{exitCode}\n");
            StatusBarMessage = $"{actionLabel}完成（退出码 {exitCode}）";

            if (enableProfiler && perfJsonPath is not null && File.Exists(perfJsonPath))
            {
                var json = await File.ReadAllTextAsync(perfJsonPath, Encoding.UTF8, ct);
                var report = ProfilerReportParser.Parse(json, entryPath, sourceHash);
                Profiler.ApplyReport(report, SelectedMode.ToString());
                BottomTabIndex = 3;
            }
        }
        catch (OperationCanceledException)
        {
            AppendOutput("\n>>> 已停止运行。\n");
            StatusBarMessage = "运行已停止";
        }
        catch (Exception ex)
        {
            AppendOutput($"\n>>> 执行失败：{ex.Message}\n");
            StatusBarMessage = $"执行失败：{ex.Message}";
        }
        finally
        {
            IsRunning = false;
            if (perfJsonPath is not null && File.Exists(perfJsonPath))
            {
                try { File.Delete(perfJsonPath); } catch { }
            }
        }
    }

    [RelayCommand]
    public void StopRun()
    {
        _runCts?.Cancel();
        _runnerService.Stop();
        IsRunning = false;
        StatusBarMessage = "已请求停止进程";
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
    public async Task StartDebugAsync()
    {
        if (!await SaveDirtyDocumentsBeforeActionAsync()) return;
        var (entryPath, error) = ResolveCurrentEntry();
        if (entryPath is null)
        {
            StatusBarMessage = error ?? "无法确定调试入口。";
            return;
        }

        if (SelectedMode == ExecutionMode.Il)
        {
            Debug.StatusText = "IL 模式暂不支持源码断点调试：已禁用以 IL 启动调试。请切换到 VM 或解释模式；IL 仍可用运行命令与错误定位。";
            StatusBarMessage = Debug.StatusText;
            return;
        }

        if (!DocumentClassifier.IsOld8Source(entryPath))
        {
            Debug.StatusText = "调试入口必须是 .old8 源码文件。";
            StatusBarMessage = Debug.StatusText;
            return;
        }

        try
        {
            Debug.ResetSession();
            Debug.IsDebugging = true;
            Debug.StatusText = $"正在启动 DAP ({Debug.DebugMode})...";
            BottomTabIndex = 1;

            var caps = await _dapClient.ConnectStdioAsync(_workspaceService.Current.RootDirectory);
            Debug.ApplyCapabilities(caps);

            await SyncAllBreakpointsToDapAsync();
            await _dapClient.LaunchAsync(
                entryPath,
                mode: Debug.DebugMode,
                stopOnEntry: Debug.StopOnEntry,
                noDebug: Debug.NoDebug,
                cwd: _workspaceService.Current.RootDirectory ?? Path.GetDirectoryName(entryPath),
                preprocessorSymbols: ParsePreprocessorSymbols());

            if (caps.SupportsConfigurationDoneRequest)
            {
                await _dapClient.ConfigurationDoneAsync();
            }

            Debug.StatusText = $"正在调试 ({Debug.DebugMode})：{Path.GetFileName(entryPath)}";
            StatusBarMessage = Debug.StatusText;
        }
        catch (Exception ex)
        {
            Debug.ResetSession();
            Debug.StatusText = $"调试启动失败：{ex.Message}";
            AppendOutput($"[DAP] {ex.Message}\n");
        }
    }

    [RelayCommand]
    public async Task AttachRemoteDebugAsync()
    {
        try
        {
            Debug.ResetSession();
            Debug.IsDebugging = true;
            Debug.StatusText = $"正在连接远程 DAP {Debug.RemoteHost}:{Debug.RemotePort}...";

            var mappings = new List<DapPathMapping>();
            if (!string.IsNullOrWhiteSpace(_workspaceService.Current.RootDirectory) &&
                !string.IsNullOrWhiteSpace(Debug.RemoteRootPath))
            {
                mappings.Add(new DapPathMapping(_workspaceService.Current.RootDirectory, Debug.RemoteRootPath));
            }

            var caps = await _dapClient.ConnectTcpAsync(Debug.RemoteHost, Debug.RemotePort, mappings);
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

            Debug.StatusText = $"已附加到远程 {Debug.RemoteHost}:{Debug.RemotePort}";
        }
        catch (Exception ex)
        {
            Debug.ResetSession();
            Debug.StatusText = $"远程附加失败：{ex.Message}";
        }
    }

    [RelayCommand]
    public async Task DebugContinueAsync()
    {
        if (!_dapClient.IsConnected) return;
        await ClearDebugInlineSnapshotAsync();
        Debug.ClearRuntimeState();
        await _dapClient.ContinueAsync(Debug.ActiveThreadId);
        EditorDecorationsChanged?.Invoke();
    }

    [RelayCommand]
    public async Task DebugPauseAsync()
    {
        if (!_dapClient.IsConnected) return;
        await _dapClient.PauseAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task DebugStepOverAsync()
    {
        if (!_dapClient.IsConnected) return;
        await ClearDebugInlineSnapshotAsync();
        await _dapClient.StepOverAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task DebugStepInAsync()
    {
        if (!_dapClient.IsConnected) return;
        await ClearDebugInlineSnapshotAsync();
        await _dapClient.StepInAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task DebugStepOutAsync()
    {
        if (!_dapClient.IsConnected) return;
        await ClearDebugInlineSnapshotAsync();
        await _dapClient.StepOutAsync(Debug.ActiveThreadId);
    }

    [RelayCommand]
    public async Task StopDebugAsync()
    {
        await ClearDebugInlineSnapshotAsync();
        await _dapClient.DisconnectAsync(terminateDebuggee: true);
        Debug.ResetSession();
        EditorDecorationsChanged?.Invoke();
    }

    [RelayCommand]
    public async Task EvaluateWatchAsync()
    {
        if (!_dapClient.IsConnected || string.IsNullOrWhiteSpace(Debug.WatchExpression)) return;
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
            Debug.Breakpoints.Remove(existing);
        }
        else
        {
            Debug.Breakpoints.Add(new BreakpointItemViewModel
            {
                FilePath = filePath,
                Line = line,
                State = BreakpointState.Pending
            });
        }

        if (_dapClient.IsConnected)
        {
            await SyncFileBreakpointsToDapAsync(filePath);
        }

        EditorDecorationsChanged?.Invoke();
    }

    public async Task SelectDebugFrameAsync(DapStackFrame frame)
    {
        Debug.SelectedFrame = frame;
        Debug.ScopesAndVariables.Clear();

        if (!_dapClient.IsConnected) return;

        try
        {
            var scopes = await _dapClient.GetScopesAsync(frame.Id);
            var inlineSnapshot = new Dictionary<string, string>(StringComparer.Ordinal);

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

            // D08：将当前暂停帧变量同步到 LSP InlineValues
            if (_lspClient.IsRunning && frame.SourcePath is { } sourcePath &&
                DocumentClassifier.IsOld8Source(sourcePath))
            {
                await _lspClient.UpdateDebugSnapshotAsync(sourcePath, frame.Id, frame.Line, inlineSnapshot, clear: false);
            }

            // D06：如果支持反汇编且存在指令指针，拉取反汇编
            Debug.Disassembly.Clear();
            if (Debug.SupportsDisassemble && !string.IsNullOrWhiteSpace(frame.InstructionPointerReference))
            {
                var insts = await _dapClient.DisassembleAsync(frame.InstructionPointerReference, 40);
                foreach (var i in insts) Debug.Disassembly.Add(i);
            }

            // 跳转到源码或拉取只读 sourceReference
            if (!string.IsNullOrWhiteSpace(frame.SourcePath) && File.Exists(frame.SourcePath))
            {
                await OpenFileAsync(frame.SourcePath);
                NavigateToLocationRequested?.Invoke(frame.SourcePath, frame.Line, Math.Max(1, frame.Column));
            }
            else if (frame.SourceReference > 0)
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
                }
            }

            EditorDecorationsChanged?.Invoke();
        }
        catch (Exception ex)
        {
            AppendBuildLog($"[DAP] 加载栈帧失败：{ex.Message}");
        }
    }

    // ==================== 语言服务命令 (E01-E12) ====================

    [RelayCommand]
    public async Task FormatActiveDocumentAsync()
    {
        if (ActiveTab is not { IsOld8File: true, IsReadOnly: false } || !_lspClient.IsRunning) return;
        try
        {
            var edits = await _lspClient.RequestFormattingAsync(ActiveTab.FilePath);
            if (edits.Count == 0) return;

            var updated = TextEditApplier.ApplyEdits(ActiveTab.Document.Text, edits);
            ActiveTab.Document.Text = updated;
            StatusBarMessage = "已格式化文档";
        }
        catch (Exception ex)
        {
            StatusBarMessage = $"格式化失败：{ex.Message}";
        }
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

        if (ActiveTab is not null)
        {
            await RefreshActiveDocumentIntelligenceAsync(ActiveTab);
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
    {
        if (ActiveTab is null || !ActiveTab.IsOld8File || !_lspClient.IsRunning) return [];
        try
        {
            return await _lspClient.RequestCompletionAsync(ActiveTab.FilePath, line, character, triggerKind, triggerCharacter, ct);
        }
        catch
        {
            return [];
        }
    }

    /// <summary>
    /// 悬停查询：只对已同步的 .old8 文档发起，返回 Markdown 文本；不可用时返回 null。
    /// </summary>
    public async Task<string?> RequestHoverTextAsync(int line, int character, CancellationToken ct = default)
    {
        if (ActiveTab is null || !ActiveTab.IsOld8File || !_lspClient.IsRunning) return null;
        try
        {
            var hover = await _lspClient.RequestHoverAsync(ActiveTab.FilePath, line, character, ct);
            return hover?.MarkdownContent;
        }
        catch
        {
            return null;
        }
    }

    public async Task UpdateHoverAndSignatureAsync(int line, int character)
    {
        if (ActiveTab is not { IsOld8File: true } || !_lspClient.IsRunning) return;
        try
        {
            var hover = await _lspClient.RequestHoverAsync(ActiveTab.FilePath, line, character);
            HoverInfoText = hover?.MarkdownContent ?? "";

            var sig = await _lspClient.RequestSignatureHelpAsync(ActiveTab.FilePath, line, character);
            SignatureHelpText = sig is null ? "" : $"{sig.ActiveSignatureLabel}  [参数 {sig.ActiveParameter + 1}]";
        }
        catch
        {
        }
    }

    public async Task GoToDefinitionAsync(int line, int character)
    {
        if (ActiveTab is not { IsOld8File: true } || !_lspClient.IsRunning) return;
        var locs = await _lspClient.RequestDefinitionAsync(ActiveTab.FilePath, line, character);
        var first = locs.FirstOrDefault();
        if (first is null)
        {
            StatusBarMessage = "未找到符号定义";
            return;
        }

        var path = LspClient.FromDocumentUri(first.Uri);
        await OpenFileAsync(path);
        NavigateToLocationRequested?.Invoke(path, first.Range.Start.Line + 1, first.Range.Start.Character + 1);
    }

    public async Task FindReferencesAsync(int line, int character)
    {
        if (ActiveTab is not { IsOld8File: true } || !_lspClient.IsRunning) return;
        References.Clear();
        var locs = await _lspClient.RequestReferencesAsync(ActiveTab.FilePath, line, character);
        foreach (var l in locs)
        {
            var path = LspClient.FromDocumentUri(l.Uri);
            References.Add(new ReferenceItemViewModel(
                path,
                Path.GetFileName(path),
                l.Range.Start.Line + 1,
                l.Range.Start.Character + 1,
                $"{Path.GetFileName(path)}:{l.Range.Start.Line + 1}:{l.Range.Start.Character + 1}"));
        }

        StatusBarMessage = $"找到 {References.Count} 处引用";
    }

    public async Task<bool> ApplyWorkspaceEditSafelyAsync(LspWorkspaceEdit edit)
    {
        // 先检测所有受影响文件是否存在外部磁盘冲突，避免静默覆盖
        foreach (var (uri, _) in edit.Changes)
        {
            var path = LspClient.FromDocumentUri(uri);
            var openTab = OpenTabs.FirstOrDefault(t => string.Equals(t.FilePath, path, StringComparison.OrdinalIgnoreCase));
            if (openTab is not null && openTab.CheckExternalModification())
            {
                StatusBarMessage = $"重命名/修复已中止：{openTab.Title} 存在外部修改冲突。";
                return false;
            }
        }

        foreach (var (uri, edits) in edit.Changes)
        {
            var path = LspClient.FromDocumentUri(uri);
            var openTab = OpenTabs.FirstOrDefault(t => string.Equals(t.FilePath, path, StringComparison.OrdinalIgnoreCase));
            if (openTab is not null)
            {
                openTab.Document.Text = TextEditApplier.ApplyEdits(openTab.Document.Text, edits);
                openTab.IsDirty = true;
            }
            else if (File.Exists(path))
            {
                var content = await File.ReadAllTextAsync(path, Encoding.UTF8);
                var updated = TextEditApplier.ApplyEdits(content, edits);
                await File.WriteAllTextAsync(path, updated, new UTF8Encoding(false));
            }
        }

        return true;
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
        if (ok) StatusBarMessage = $"已重命名为 {newName}（影响 {edit.Changes.Count} 个文件）";
        return ok;
    }

    public async Task JumpToSourceAsync(string? filePath, int line, int column = 1)
    {
        if (line <= 0) return;
        if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
        {
            await OpenFileAsync(filePath);
            NavigateToLocationRequested?.Invoke(filePath, line, Math.Max(1, column));
        }
        else if (ActiveTab is not null)
        {
            NavigateToLocationRequested?.Invoke(ActiveTab.FilePath, line, Math.Max(1, column));
        }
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
                SelectedMode = SelectedMode,
                SelectedEnvironment = SelectedEnvironment == "(默认)" ? null : SelectedEnvironment,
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
        }

        var seenLines = new HashSet<int>();
        for (var i = breakpoints.Count - 1; i >= 0; i--)
        {
            if (!seenLines.Add(breakpoints[i].Line))
            {
                Debug.Breakpoints.Remove(breakpoints[i]);
            }
        }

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
    }

    private void RefreshWorkspaceFromSavedConfig()
    {
        var root = _workspaceService.Current.RootDirectory;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return;

        var state = _workspaceService.OpenFolderOrProject(root);

        AvailableEnvironments.Clear();
        AvailableEnvironments.Add("(默认)");
        foreach (var env in state.AvailableEnvironments)
        {
            AvailableEnvironments.Add(env);
        }

        if (SelectedEnvironment != "(默认)" && !state.AvailableEnvironments.Contains(SelectedEnvironment, StringComparer.Ordinal))
        {
            SelectedEnvironment = "(默认)";
        }

        if (state.Kind == WorkspaceKind.Project && state.ProjectConfig is not null)
        {
            var projName = state.ProjectConfig.ProjectName ?? Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar));
            WorkspaceTitle = state.ConfigError is null
                ? $"项目：{projName} ({state.RootDirectory})"
                : $"项目配置错误：{state.ConfigError}";
        }

        LoadProjectScripts(state);
        UpdateStaleState();
        EditorDecorationsChanged?.Invoke();
    }

    public async Task RunProjectScriptAsync(ProjectScriptEntry entry)
    {
        if (entry.IsEnvironmentScript)
        {
            ProjectScriptStatus = $"{entry.DisplayLabel}：环境内脚本当前 CLI 不合并执行，已禁用运行。";
            StatusBarMessage = ProjectScriptStatus;
            return;
        }

        var workspace = _workspaceService.Current;
        if (workspace.Kind != WorkspaceKind.Project || string.IsNullOrWhiteSpace(workspace.RootDirectory))
        {
            StatusBarMessage = "请先打开包含 o8package.json 的项目目录后再运行脚本。";
            return;
        }

        var configTab = OpenTabs.FirstOrDefault(t => t.IsProjectConfig);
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
                return;
            }

            if (configTab.IsDirty)
            {
                if (configTab.CheckExternalModification())
                {
                    ProjectScriptStatus = "项目配置已被外部修改，已中止运行；请先重载或覆盖保存。";
                    StatusBarMessage = ProjectScriptStatus;
                    return;
                }

                if (ConfirmSaveAndRunAsync is not null)
                {
                    var confirmed = await ConfirmSaveAndRunAsync(entry.DisplayLabel);
                    if (!confirmed) return;
                }

                try
                {
                    await SaveTabAsync(configTab);
                }
                catch (Exception ex)
                {
                    ProjectScriptStatus = $"保存配置失败：{ex.Message}（已中止运行，草稿保留）";
                    StatusBarMessage = ProjectScriptStatus;
                    return;
                }
            }

            var latest = ProjectScriptIndex.Parse(configTab.Document.Text)
                .FirstOrDefault(e => !e.IsEnvironmentScript && string.Equals(e.Name, entry.Name, StringComparison.Ordinal));
            if (latest is null)
            {
                ProjectScriptStatus = $"脚本 “{entry.Name}” 已失效，请在配置中重新确认后运行。";
                StatusBarMessage = ProjectScriptStatus;
                return;
            }

            entry = latest;
        }

        _runCts?.Cancel();
        _runCts = new CancellationTokenSource();
        var ct = _runCts.Token;

        ClearOutput();
        BottomTabIndex = 1;
        IsRunning = true;
        IsProjectScriptRunning = true;
        ActiveProjectScript = entry;
        HasLastScript = true;
        ProjectScriptStatus = $"运行中：{entry.DisplayLabel}";
        StatusBarMessage = ProjectScriptStatus;

        try
        {
            // 脚本命令自带 --env 时由 CLI 决定环境文件优先级，IDE 不再注入进程环境覆盖它。
            var commandUsesEnvFile = ProjectScriptIndex.CommandDeclaresEnvFile(entry.Command);
            var envVars = commandUsesEnvFile
                ? null
                : _workspaceService.ResolveEnvironmentVariables(BuildCurrentRunConfig(null));
            if (commandUsesEnvFile)
            {
                AppendOutput(">>> 脚本命令显式使用 --env，已跳过 IDE 环境变量注入。\n");
            }

            AppendOutput($">>> run {entry.Name}  (cwd={workspace.RootDirectory})\n");

            var exitCode = await _runnerService.RunScriptAsync(
                entry.Name,
                workspace.RootDirectory,
                environmentVariables: envVars,
                cancellationToken: ct);

            AppendOutput($"\n>>> 进程退出，退出码：{exitCode}\n");
            ProjectScriptStatus = $"{entry.DisplayLabel}：退出码 {exitCode}";
            StatusBarMessage = ProjectScriptStatus;
        }
        catch (OperationCanceledException)
        {
            AppendOutput("\n>>> 已停止脚本。\n");
            ProjectScriptStatus = $"{entry.DisplayLabel}：已停止";
            StatusBarMessage = ProjectScriptStatus;
        }
        catch (Exception ex)
        {
            AppendOutput($"\n>>> 脚本执行失败：{ex.Message}\n");
            ProjectScriptStatus = $"脚本执行失败：{ex.Message}";
            StatusBarMessage = ProjectScriptStatus;
        }
        finally
        {
            IsRunning = false;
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
        var configPath = _workspaceService.Current.ConfigFilePath;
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
        if (_workspaceService.Current.Kind != WorkspaceKind.Project)
        {
            return (null, "当前工作区不是项目模式，无法运行项目入口。");
        }

        return _workspaceService.ResolveEntryFile(BuildCurrentRunConfig(null), activeDocumentPath: null);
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

        _runnerService.OutputReceived += line => AppendOutput(line + "\n");
        _runnerService.ErrorReceived += line => AppendOutput("[stderr] " + line + "\n");
        _workerClient.WorkerStderrReceived += line => AppendBuildLog("[Worker] " + line);

        _dapClient.OutputReceived += ev => AppendOutput($"[{ev.Category}] {ev.Output}");
        _dapClient.ProtocolLog += log => AppendBuildLog(log);
        _dapClient.Terminated += () => Dispatcher.UIThread.Post(() =>
        {
            Debug.ResetSession();
            ResetBreakpointVerification();
            _ = ClearDebugInlineSnapshotAsync();
            EditorDecorationsChanged?.Invoke();
        });
        _dapClient.Stopped += ev => Dispatcher.UIThread.Post(() => _ = HandleDapStoppedAsync(ev));
        _dapClient.Continued += _ => Dispatcher.UIThread.Post(() =>
        {
            Debug.ClearRuntimeState();
            EditorDecorationsChanged?.Invoke();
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
        Debug.IsPaused = true;
        Debug.ActiveThreadId = ev.ThreadId;
        Debug.StatusText = $"已暂停：{ev.Reason}" + (string.IsNullOrEmpty(ev.Description) ? "" : $" ({ev.Description})");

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

    private async Task SyncFileBreakpointsToDapAsync(string filePath)
    {
        var all = Debug.Breakpoints
            .Where(b => string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var enabled = all.Where(b => b.Enabled).ToList();

        var results = await _dapClient.SetBreakpointsAsync(
            filePath,
            enabled.Select(b => new DapSourceBreakpoint(b.Line, b.Condition, b.HitCondition, b.LogMessage)).ToList());

        for (int i = 0; i < enabled.Count; i++)
        {
            if (i < results.Count)
            {
                var result = results[i];
                enabled[i].ActualLine = result.Line;
                enabled[i].StatusMessage = result.Message;
                enabled[i].State = result.Verified ? BreakpointState.Verified : BreakpointState.Rejected;
            }
            else
            {
                enabled[i].State = BreakpointState.Pending;
                enabled[i].StatusMessage = "适配器未返回该断点的绑定结果";
            }
        }

        foreach (var disabled in all.Where(b => !b.Enabled))
        {
            disabled.State = BreakpointState.Pending;
            disabled.ActualLine = null;
            disabled.StatusMessage = null;
        }

        EditorDecorationsChanged?.Invoke();
    }

    private async Task ClearDebugInlineSnapshotAsync()
    {
        if (!_lspClient.IsRunning || ActiveTab is not { IsOld8File: true }) return;
        try
        {
            await _lspClient.UpdateDebugSnapshotAsync(ActiveTab.FilePath, 0, 0, null, clear: true);
        }
        catch
        {
        }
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

    private async Task<bool> SaveDirtyDocumentsBeforeActionAsync()
    {
        var dirtyTabs = OpenTabs.Where(t => t.IsDirty && !t.IsReadOnly).ToList();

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

        foreach (var tab in dirtyTabs)
        {
            if (tab.CheckExternalModification())
            {
                tab.LocalStatusMessage = "磁盘文件已被外部修改，已暂停批量保存；请重载或覆盖保存后重试。";
                StatusBarMessage = $"{tab.Title} 存在外部修改冲突，已中止当前操作。";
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
        }

        tab.EnvForm?.MaskAllRevealed();
        tab.ProjectForm?.MaskAllRevealed();

        if (tab.IsProjectConfig)
        {
            RefreshWorkspaceFromSavedConfig();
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
        => _workspaceService.ResolveEntryFile(BuildCurrentRunConfig(null), ActiveTab?.FilePath);

    private RunConfiguration BuildCurrentRunConfig(string? entryOverride) => new()
    {
        EntryFilePath = entryOverride,
        ExplicitMode = SelectedMode,
        EnvironmentName = SelectedEnvironment == "(默认)" ? null : SelectedEnvironment,
        WorkingDirectory = _workspaceService.Current.RootDirectory ?? (ActiveTab is not null ? Path.GetDirectoryName(ActiveTab.FilePath) : null),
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
            SelectedEnvironment == "(默认)" ? null : SelectedEnvironment);
        Artifact.CheckStale(fp);
    }

    private void RebuildProblemsList()
    {
        Problems.Clear();
        int errors = 0;
        int warnings = 0;
        foreach (var tab in OpenTabs)
        {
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

                Problems.Add(new ProblemItemViewModel(
                    sev,
                    tab.FilePath,
                    tab.Title,
                    d.Range.Start.Line + 1,
                    d.Range.Start.Character + 1,
                    d.Message,
                    d.Source));
            }
        }

        ErrorCount = errors;
        WarningCount = warnings;
    }

    private void ClearOutput()
    {
        _outputBuffer.Clear();
        OutputText = "";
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
        _astDebounceCts?.Cancel();
        _localDocDebounceCts?.Cancel();
        _runCts?.Cancel();
        _buildCts?.Cancel();
        _runnerService.Dispose();
        _workspaceService.Dispose();
        await _dapClient.DisposeAsync();
        await _workerClient.DisposeAsync();
        await _lspClient.DisposeAsync();
    }
}
