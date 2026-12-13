using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Ide.Core.Runner;
using Old8Lang.Ide.Core.Worker;
using Old8Lang.Ide.Core.Workspace;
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
    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _buildCts;
    private readonly StringBuilder _outputBuffer = new();
    private readonly StringBuilder _buildLogBuffer = new();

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
    private bool _isRightInspectorVisible = true;

    [ObservableProperty]
    private bool _isBottomDebugAreaVisible = true;

    [ObservableProperty]
    private int _errorCount;

    [ObservableProperty]
    private int _warningCount;

    [ObservableProperty]
    private string _currentSymbolName = "";

    [ObservableProperty]
    private string _caretPositionText = "Ln 1, Col 1";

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

        UpdateCaretContext(value.CaretLine, value.CaretColumn);
        _ = RefreshActiveDocumentIntelligenceAsync(value);
        Profiler.CheckSourceHash(ComputeTextHash(value.Document.Text));
        EditorDecorationsChanged?.Invoke();
    }

    public async Task InitializeAsync()
    {
        var session = _workspaceService.LoadSessionState();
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

        await EnsureLspStartedAsync(_workspaceService.Current.RootDirectory);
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
            await EnsureLspStartedAsync(_workspaceService.Current.RootDirectory);
        }

        var content = await File.ReadAllTextAsync(fullPath, Encoding.UTF8);
        var tab = new DocumentTabViewModel(fullPath, content);
        OpenTabs.Add(tab);
        ActiveTab = tab;

        if (_lspClient.IsRunning)
        {
            await _lspClient.DidOpenAsync(tab.FilePath, tab.Document.Text, tab.DocumentVersion);
        }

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

        await RestartLspAsync();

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

        _astDebounceCts?.Cancel();
        _astDebounceCts = new CancellationTokenSource();
        var ct = _astDebounceCts.Token;
        var version = tab.DocumentVersion;
        var path = tab.FilePath;
        var text = tab.Document.Text;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(180, ct);
                if (_lspClient.IsRunning)
                {
                    await _lspClient.DidChangeAsync(path, text, version, ct);
                    if (!tab.IsOld8File)
                    {
                        return;
                    }

                    var snapshot = await _lspClient.RequestAstAsync(
                        path,
                        version,
                        preprocessorSignature: PreprocessorSymbolsText,
                        ct: ct);

                    if (!ct.IsCancellationRequested)
                    {
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            if (ActiveTab == tab && tab.DocumentVersion == version && tab.IsOld8File)
                            {
                                Ast.ApplySnapshot(snapshot);
                            }
                        });
                    }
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

    [RelayCommand]
    public async Task SaveActiveDocumentAsync()
    {
        if (ActiveTab is null || ActiveTab.IsReadOnly) return;
        try
        {
            ActiveTab.SaveToDisk();
            if (_lspClient.IsRunning)
            {
                await _lspClient.DidSaveAsync(ActiveTab.FilePath, ActiveTab.Document.Text);
            }

            StatusBarMessage = $"已保存：{ActiveTab.Title}";
        }
        catch (Exception ex)
        {
            StatusBarMessage = $"保存失败：{ex.Message}";
        }
    }

    [RelayCommand]
    public async Task CloseTabAsync(DocumentTabViewModel? tab)
    {
        tab ??= ActiveTab;
        if (tab is null) return;

        if (_lspClient.IsRunning && !tab.IsReadOnly)
        {
            try { await _lspClient.DidCloseAsync(tab.FilePath); } catch { }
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
        await SaveDirtyDocumentsBeforeActionAsync();
        var (entryPath, error) = ResolveCurrentEntry();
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
    public Task SyntaxCheckAsync() => RunInternalAsync(syntaxCheckOnly: true, enableProfiler: false);

    [RelayCommand]
    public Task ProfileAsync() => RunInternalAsync(syntaxCheckOnly: false, enableProfiler: true);

    private async Task RunInternalAsync(bool syntaxCheckOnly, bool enableProfiler)
    {
        await SaveDirtyDocumentsBeforeActionAsync();
        var (entryPath, error) = ResolveCurrentEntry();
        if (entryPath is null)
        {
            StatusBarMessage = error ?? "无法确定运行入口。";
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
        await SaveDirtyDocumentsBeforeActionAsync();
        var (entryPath, error) = ResolveCurrentEntry();
        if (entryPath is null)
        {
            StatusBarMessage = error ?? "无法确定调试入口。";
            return;
        }

        if (SelectedMode == ExecutionMode.Il)
        {
            Debug.StatusText = "提示：IL 源码单步不在当前支持范围内，请使用 VM 或解释模式调试。";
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
        var existing = Debug.Breakpoints.FirstOrDefault(b =>
            string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase) && b.Line == line);
        if (existing is not null)
        {
            Debug.Breakpoints.Remove(existing);
        }
        else
        {
            Debug.Breakpoints.Add(new BreakpointItemViewModel { FilePath = filePath, Line = line });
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
            if (_lspClient.IsRunning && !string.IsNullOrWhiteSpace(frame.SourcePath))
            {
                await _lspClient.UpdateDebugSnapshotAsync(frame.SourcePath, frame.Id, frame.Line, inlineSnapshot, clear: false);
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
        if (ActiveTab is null || ActiveTab.IsReadOnly || !_lspClient.IsRunning) return;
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
        await EnsureLspStartedAsync(_workspaceService.Current.RootDirectory, forceRestart: true);
        foreach (var tab in OpenTabs.Where(t => !t.IsReadOnly))
        {
            await _lspClient.DidOpenAsync(tab.FilePath, tab.Document.Text, tab.DocumentVersion);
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
    public void ToggleTheme()
    {
        if (Application.Current is null) return;
        Application.Current.RequestedThemeVariant =
            Application.Current.ActualThemeVariant == ThemeVariant.Dark
                ? ThemeVariant.Light
                : ThemeVariant.Dark;
    }

    public async Task<IReadOnlyList<LspCompletionItem>> RequestCompletionAsync(int line, int character)
    {
        if (ActiveTab is null || !_lspClient.IsRunning) return [];
        try { return await _lspClient.RequestCompletionAsync(ActiveTab.FilePath, line, character); }
        catch { return []; }
    }

    public async Task UpdateHoverAndSignatureAsync(int line, int character)
    {
        if (ActiveTab is null || !_lspClient.IsRunning) return;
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
        if (ActiveTab is null || !_lspClient.IsRunning) return;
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
        if (ActiveTab is null || !_lspClient.IsRunning) return;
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
        if (ActiveTab is null || !_lspClient.IsRunning || string.IsNullOrWhiteSpace(newName)) return false;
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
                OpenFiles = OpenTabs.Where(t => !t.IsReadOnly).Select(t => t.FilePath).ToList(),
                ActiveFile = ActiveTab is { IsReadOnly: false } ? ActiveTab.FilePath : null,
                SelectedMode = SelectedMode,
                SelectedEnvironment = SelectedEnvironment == "(默认)" ? null : SelectedEnvironment,
                PreprocessorSymbols = ParsePreprocessorSymbols().ToList(),
                Breakpoints = Debug.Breakpoints.Select(b => new PersistedBreakpoint(
                    b.FilePath, b.Line, b.Enabled, b.Condition, b.HitCondition, b.LogMessage)).ToList()
            };
            _workspaceService.SaveSessionState(state, _workspaceService.Current.RootDirectory);
        }
        catch
        {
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
                    if (diagParams.Version.HasValue && diagParams.Version.Value < tab.DocumentVersion)
                    {
                        return; // 丢弃过期版本的诊断
                    }

                    tab.Diagnostics.Clear();
                    foreach (var d in diagParams.Diagnostics) tab.Diagnostics.Add(d);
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
        foreach (var group in Debug.Breakpoints.GroupBy(b => b.FilePath, StringComparer.OrdinalIgnoreCase))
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
        var items = Debug.Breakpoints
            .Where(b => string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase) && b.Enabled)
            .ToList();

        var results = await _dapClient.SetBreakpointsAsync(
            filePath,
            items.Select(b => new DapSourceBreakpoint(b.Line, b.Condition, b.HitCondition, b.LogMessage)).ToList());

        for (int i = 0; i < items.Count && i < results.Count; i++)
        {
            items[i].Verified = results[i].Verified;
            items[i].StatusMessage = results[i].Message;
        }
    }

    private async Task ClearDebugInlineSnapshotAsync()
    {
        if (!_lspClient.IsRunning || ActiveTab is null) return;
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
        if (!_lspClient.IsRunning)
        {
            if (ActiveTab == tab && tab.IsOld8File)
            {
                Ast.ApplySnapshot(null);
            }

            return;
        }

        try
        {
            if (tab.IsOld8File)
            {
                var ast = await _lspClient.RequestAstAsync(
                    tab.FilePath,
                    tab.DocumentVersion,
                    preprocessorSignature: PreprocessorSymbolsText);
                if (ActiveTab == tab)
                {
                    Ast.ApplySnapshot(ast);
                }
            }
            else if (ActiveTab == tab)
            {
                Ast.SetUnsupportedFile(tab.Title);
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

    private async Task SaveDirtyDocumentsBeforeActionAsync()
    {
        foreach (var tab in OpenTabs.Where(t => t.IsDirty && !t.IsReadOnly))
        {
            tab.SaveToDisk();
            if (_lspClient.IsRunning)
            {
                await _lspClient.DidSaveAsync(tab.FilePath, tab.Document.Text);
            }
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
        _runCts?.Cancel();
        _buildCts?.Cancel();
        _runnerService.Dispose();
        _workspaceService.Dispose();
        await _dapClient.DisposeAsync();
        await _workerClient.DisposeAsync();
        await _lspClient.DisposeAsync();
    }
}
