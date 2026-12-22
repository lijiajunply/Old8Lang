using Avalonia.Threading;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>结构化文档表单与本地诊断编排所需的宿主回调。</summary>
public interface IDocumentFormsServiceHost
{
    Task RunProjectScriptAsync(ProjectScriptEntry entry);
    Task OpenFileAsync(string filePath);
    void NavigateToLocation(string filePath, int line, int column);
    void RebuildProblemsList();
    void NotifyEditorDecorationsChanged();
}

/// <summary>
/// 结构化文档表单/本地诊断编排：项目配置与环境表单模型挂载、文本变更后刷新表单、
/// JSON/Env 本地诊断分析、200ms 防抖刷新调度及标签文档变更行为挂载。
/// </summary>
public sealed class DocumentFormsService(
    WorkspaceService workspaceService,
    DebugSessionSyncService debugSessionSync,
    IDocumentFormsServiceHost host)
{
    private CancellationTokenSource? _localDocDebounceCts;

    public void CancelPending() => _localDocDebounceCts?.Cancel();

    public void EnsureFormModels(DocumentTabViewModel tab)
    {
        if (!tab.IsFormAvailable) return;

        if (tab.IsProjectConfig)
        {
            if (tab.ProjectForm is null)
            {
                tab.ProjectForm = new ProjectFormViewModel(tab);
                tab.ProjectForm.RunScriptRequested += entry => _ = host.RunProjectScriptAsync(entry);
                tab.ProjectForm.OpenFileRequested += path => _ = host.OpenFileAsync(path);
            }

            if (!tab.ProjectForm.IsApplyingEdit)
            {
                tab.ProjectForm.ReloadFromText();
            }

            return;
        }

        if (tab.IsEnvFile && tab.EnvForm is null)
        {
            tab.EnvForm = new EnvFormViewModel(tab, workspaceService.Current.RootDirectory);
            tab.EnvForm.LocateLineRequested += line =>
                host.NavigateToLocation(tab.FilePath, line, 1);
        }
    }

    public void RefreshFormAfterTextChange(DocumentTabViewModel tab)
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

    public void RefreshLocalDocumentState(DocumentTabViewModel tab)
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

        host.RebuildProblemsList();
        host.NotifyEditorDecorationsChanged();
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

    public void ScheduleLocalDocumentRefresh(DocumentTabViewModel tab)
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
            catch (OperationCanceledException caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
        }, ct);
    }

    public void AttachTabBehaviors(DocumentTabViewModel tab)
    {
        tab.Document.Changed += (_, e) =>
        {
            if (tab.IsOld8File)
            {
                debugSessionSync.TrackBreakpointsAfterChange(tab, e);
            }

            host.NotifyEditorDecorationsChanged();
        };
    }
}
