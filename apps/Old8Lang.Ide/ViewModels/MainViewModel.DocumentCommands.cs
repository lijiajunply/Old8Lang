using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Services;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    public Task OpenFileAsync(string filePath) => _documentFileService.OpenFileAsync(filePath);

    public Task OpenFolderAsync(string folderPath) => _workspaceFolderOpenService.OpenFolderAsync(folderPath);

    public void OnActiveDocumentTextChanged(DocumentTabViewModel tab) => _documentEditService.OnActiveDocumentTextChanged(tab);



    [RelayCommand]
    public Task SaveActiveDocumentAsync() => _documentFileService.SaveActiveDocumentAsync();

    /// <summary>
    /// 全部保存（快捷键由预设绑定表决定）：按标签顺序保存已修改文档；复用外部修改冲突检测，
    /// 遇到冲突/配置无效/保存失败立即停止，绝不强制覆盖，并在状态栏列出已保存、失败与未处理项。
    /// </summary>
    [RelayCommand]
    public Task SaveAllAsync() => _documentSaveAllService.SaveAllAsync();

    /// <summary>放弃本地缓冲区，改用磁盘内容；Ctrl+Z 仍可恢复刚才的本地草稿。</summary>
    [RelayCommand]
    public Task ReloadActiveDocumentAsync() => _documentFileService.ReloadActiveDocumentAsync();

    [RelayCommand]
    public Task ForceSaveActiveDocumentAsync() => _documentFileService.ForceSaveActiveDocumentAsync();

    /// <summary>
    /// 另存为新文件：内容写入目标路径后重建标签，旧 URI 关闭 LSP 注册，
    /// 新扩展名驱动重新分类（源码 / JSON / 环境文件）并按需登记到 LSP。
    /// </summary>
    [RelayCommand]
    public Task SaveActiveDocumentAsAsync(string newPath) => _documentFileService.SaveActiveDocumentAsAsync(newPath);

    [RelayCommand]
    public Task CloseTabAsync(DocumentTabViewModel? tab) => _documentFileService.CloseTabAsync(tab);


    DocumentTabViewModel? IDocumentFileHost.ActiveTab
    {
        get => ActiveTab;
        set => ActiveTab = value;
    }

    string IDocumentFileHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    string IDocumentFileHost.WorkspaceTitle
    {
        get => WorkspaceTitle;
        set => WorkspaceTitle = value;
    }

    void IDocumentFileHost.AttachTabBehaviors(DocumentTabViewModel tab) => AttachTabBehaviors(tab);

    void IDocumentFileHost.RefreshLocalDocumentState(DocumentTabViewModel tab) => RefreshLocalDocumentState(tab);

    void IDocumentFileHost.RefreshFormAfterTextChange(DocumentTabViewModel tab) => RefreshFormAfterTextChange(tab);

    void IDocumentFileHost.RecordRecentFile(string filePath) => RecordRecentFile(filePath);

    void IDocumentFileHost.InvalidateDocumentDecorations(string filePath) => InvalidateDocumentDecorations(filePath);

    void IDocumentFileHost.RebuildProblemsList() => RebuildProblemsList();

    Task IDocumentFileHost.RefreshProjectInspectionAfterBufferClosedAsync(DocumentTabViewModel tab) =>
        RefreshProjectInspectionAfterBufferClosedAsync(tab);

    Task IDocumentFileHost.SaveActiveDocumentAsync() => SaveActiveDocumentAsync();

    Task<(bool Abort, string? SkipReason, string? AbortMessage)> IDocumentFileHost.PrepareSaveFormattingAsync(DocumentTabViewModel tab)
    {
        return PrepareSaveFormattingOutcomeAsync(tab);
    }

    private async Task<(bool Abort, string? SkipReason, string? AbortMessage)> PrepareSaveFormattingOutcomeAsync(
        DocumentTabViewModel tab)
    {
        var outcome = await PrepareSaveFormattingAsync(tab);
        return (outcome.Abort, outcome.SkipReason, outcome.AbortMessage);
    }

    DocumentTabViewModel? IDocumentEditHost.ActiveTab => ActiveTab;

    string IDocumentEditHost.PreprocessorSymbolsText => PreprocessorSymbolsText;

    void IDocumentEditHost.RecordNavigationEdit(
        string filePath, int line, int column, NavigationSelection? selection) =>
        RecordNavigationEdit(filePath, line, column, selection);

    NavigationSelection? IDocumentEditHost.CaptureTabSelection(DocumentTabViewModel tab) => MainViewModel.CaptureTabSelection(tab);

    void IDocumentEditHost.ClearRunDiagnostic() => ClearRunDiagnostic();

    void IDocumentEditHost.RebuildProblemsList() => RebuildProblemsList();

    void IDocumentEditHost.NotifyDecorationsChanged() => EditorDecorationsChanged?.Invoke();

    void IDocumentEditHost.UpdateStaleState() => UpdateStaleState();

    void IDocumentEditHost.CheckSourceHash(string text) => Profiler.CheckSourceHash(ComputeTextHash(text));

    void IDocumentEditHost.ScheduleLocalDocumentRefresh(DocumentTabViewModel tab) => ScheduleLocalDocumentRefresh(tab);

    void IWorkspaceFolderOpenHost.CloseInterpreterSession(string reason) => CloseInterpreterSession(reason);

    void IWorkspaceFolderOpenHost.OnProjectRootOrModeInvalidated() => OnProjectRootOrModeInvalidated();

    void IWorkspaceFolderOpenHost.ClearRunDiagnostic() => ClearRunDiagnostic();

    void IWorkspaceFolderOpenHost.ClearProjectSelections()
    {
        _projectSelections.Clear();
        _activeContextKey = null;
    }

    void IWorkspaceFolderOpenHost.ApplyActiveProjectContext(
        WorkspaceState state, string? documentPath, bool restoreSelection) =>
        ApplyActiveProjectContext(state, documentPath, restoreSelection);

    string IWorkspaceFolderOpenHost.DefaultEnvironmentLabel => DefaultEnvironmentLabel;

    string IWorkspaceFolderOpenHost.SelectedEnvironment
    {
        get => SelectedEnvironment;
        set => SelectedEnvironment = value;
    }

    string IWorkspaceFolderOpenHost.WorkspaceTitle
    {
        get => WorkspaceTitle;
        set => WorkspaceTitle = value;
    }

    ExecutionMode IWorkspaceFolderOpenHost.SelectedMode
    {
        get => SelectedMode;
        set => SelectedMode = value;
    }

    void IWorkspaceFolderOpenHost.LoadProjectScripts(WorkspaceState state) => LoadProjectScripts(state);

    bool IWorkspaceFolderOpenHost.HasOld8OpenTabs() => OpenTabs.Any(t => t.IsOld8File);

    Task IWorkspaceFolderOpenHost.RestartLspAsync() => RestartLspAsync();

    Task IWorkspaceFolderOpenHost.OpenFileAsync(string filePath) => OpenFileAsync(filePath);

    string IWorkspaceFolderOpenHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }
} 
