using Old8Lang.Ide.Services;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel : IProjectTrustHost
{
    private readonly ProjectTrustService _projectTrustService;

    public Func<string, IReadOnlyList<string>, Task<bool>>? ConfirmProjectTrustAsync { get; set; }

    string? IProjectTrustHost.CurrentProjectRoot =>
        _activeProjectContext.RootDirectory ?? _workspaceService.Current.RootDirectory;

    public async Task PushProjectConfigurationAsync()
    {
        await _projectInspectionService.PushProjectConfigurationAsync();

        // 不等待询问结果，否则打开文件会一直停在对话框上。
        _ = _projectTrustService.SyncAsync();
    }

    /// <summary>授予或撤销当前项目的信任</summary>
    public Task ChangeProjectTrustAsync() => _projectTrustService.ChangeAsync();
}
