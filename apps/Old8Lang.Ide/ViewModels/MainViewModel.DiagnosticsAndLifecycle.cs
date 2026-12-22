using System.Security.Cryptography;
using System.Text;
using Avalonia.Threading;
using Old8Lang.Ide.Services;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    private void UpdateStaleState()
    {
        var (entryPath, _) = _runConfigurationService.ResolveCurrentEntry();
        if (entryPath is null) return;
        var fp = _workspaceService.ComputeBuildFingerprint(
            entryPath,
            SelectedMode,
            _runConfigurationService.ParsePreprocessorSymbols(),
            SelectedEnvironment == DefaultEnvironmentLabel ? null : SelectedEnvironment);
        Artifact.CheckStale(fp);
    }

    private void RebuildProblemsList()
    {
        var result = IdeProblemListBuilder.Build(
            [.. OpenTabs],
            _projectInspectionService.Store,
            ExecutionOutput.RunDiagnostic,
            ProblemSourceFilter,
            ProblemSeverityFilter,
            ProblemProjectFilter,
            _activeProjectContext.RootDirectory);
        LspNavigation.ReplaceProblems(result.Problems);
        ErrorCount = result.Errors;
        WarningCount = result.Warnings;
    }

    partial void OnProblemSeverityFilterChanged(string value)
    {
        _ = value;
        RebuildProblemsList();
    }

    private void ClearRunDiagnostic()
    {
        if (ExecutionOutput.RunDiagnostic is null) return;
        ExecutionOutput.RunDiagnostic = null;
        RebuildProblemsList();
    }

    private void ClearOutput()
    {
        ClearRunDiagnostic();
        ExecutionOutput.ClearOutput();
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
        Dispatcher.UIThread.Post(() => ExecutionOutput.AppendOutput(text));
    }

    private void AppendBuildLog(string line)
    {
        Dispatcher.UIThread.Post(() => ExecutionOutput.AppendBuildLog(line));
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
        _documentEditService.CancelPending();
        _documentFormsService.CancelPending();
        _runCts?.Cancel();
        _workspaceBuildService.Cancel();
        _interpreterSessionService.DisposeSession();
        _runnerService.Dispose();
        _workspaceService.Dispose();
        await _dapClient.DisposeAsync();
        await _workerClient.DisposeAsync();
        await _lspClient.DisposeAsync();
    }

    // 子 ViewModel 文本属性转发
    public string TestStatusText
    {
        get => TestExplorer.StatusText;
        set
        {
            if (string.Equals(TestExplorer.StatusText, value, StringComparison.Ordinal)) return;
            TestExplorer.StatusText = value;
            OnPropertyChanged();
        }
    }

    public string OutputText
    {
        get => ExecutionOutput.OutputText;
        set
        {
            if (string.Equals(ExecutionOutput.OutputText, value, StringComparison.Ordinal)) return;
            ExecutionOutput.OutputText = value;
            OnPropertyChanged();
        }
    }

    public string BuildLogText
    {
        get => ExecutionOutput.BuildLogText;
        set
        {
            if (string.Equals(ExecutionOutput.BuildLogText, value, StringComparison.Ordinal)) return;
            ExecutionOutput.BuildLogText = value;
            OnPropertyChanged();
        }
    }

    public string StdinText
    {
        get => ExecutionOutput.StdinText;
        set
        {
            if (string.Equals(ExecutionOutput.StdinText, value, StringComparison.Ordinal)) return;
            ExecutionOutput.StdinText = value;
            OnPropertyChanged();
        }
    }

    public string SessionOutputText
    {
        get => ExecutionOutput.SessionOutputText;
        set
        {
            if (string.Equals(ExecutionOutput.SessionOutputText, value, StringComparison.Ordinal)) return;
            ExecutionOutput.SessionOutputText = value;
            OnPropertyChanged();
        }
    }

} 
