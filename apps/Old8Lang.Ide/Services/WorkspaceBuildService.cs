using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Worker;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Services;

/// <summary>工作区纯构建与字节码导出编排所需的宿主状态与界面回调。</summary>
public interface IWorkspaceBuildHost
{
    string StatusBarMessage { get; set; }
    string WorkerStatusText { get; set; }
    bool IsBuilding { get; set; }
    int BottomTabIndex { get; set; }
    int RightTabIndex { get; set; }
    ExecutionMode SelectedMode { get; }
    string SelectedEnvironment { get; }
    string DefaultEnvironmentLabel { get; }
    WorkspaceState ActiveProjectContext { get; }
    DocumentTabViewModel? ActiveTab { get; }
    ArtifactViewModel Artifact { get; }
    void AppendBuildLog(string line);
}

/// <summary>
/// 工作区纯构建与导出编排：入口解析、脏文档保存、Worker BuildRequest 构造与派发、
/// 构建产物/状态应用及构建日志输出。
/// </summary>
public sealed class WorkspaceBuildService(
    RunConfigurationService runConfigurationService,
    DocumentSaveService documentSaveService,
    WorkspaceService workspaceService,
    ToolingWorkerClient workerClient,
    IWorkspaceBuildHost host)
{
    private CancellationTokenSource? _buildCts;

    public void Cancel() => _buildCts?.Cancel();

    public async Task BuildAsync()
    {
        var (entryPath, error) = runConfigurationService.ResolveCurrentEntry();
        if (entryPath is null)
        {
            host.StatusBarMessage = error ?? "无法解析构建入口。";
            host.AppendBuildLog($"[Build] {host.StatusBarMessage}");
            return;
        }

        if (!DocumentClassifier.IsOld8Source(entryPath))
        {
            host.StatusBarMessage = "构建入口必须是 .old8 源码文件。";
            host.AppendBuildLog($"[Build] {host.StatusBarMessage}");
            return;
        }

        if (!await documentSaveService.SaveDirtyDocumentsBeforeActionAsync(entryPath)) return;
        (entryPath, error) = runConfigurationService.ResolveCurrentEntry();
        if (entryPath is null)
        {
            host.StatusBarMessage = error ?? "无法解析构建入口。";
            host.AppendBuildLog($"[Build] {host.StatusBarMessage}");
            return;
        }

        _buildCts?.Cancel();
        _buildCts = new CancellationTokenSource();
        var ct = _buildCts.Token;

        host.IsBuilding = true;
        host.WorkerStatusText = "Worker: 编译中...";
        host.BottomTabIndex = 2;

        try
        {
            var symbols = runConfigurationService.ParsePreprocessorSymbols();
            var envName = host.SelectedEnvironment == host.DefaultEnvironmentLabel ? null : host.SelectedEnvironment;
            var fingerprint = workspaceService.ComputeBuildFingerprint(entryPath, host.SelectedMode, symbols, envName);
            var envVars = workspaceService.ResolveEnvironmentVariables(
                runConfigurationService.BuildCurrentRunConfig(entryPath),
                host.ActiveProjectContext);

            var request = new BuildRequestDto(
                RequestId: Guid.NewGuid().ToString("N")[..10],
                EntryFilePath: entryPath,
                RootDirectory: host.ActiveProjectContext.RootDirectory ?? workspaceService.Current.RootDirectory ?? Path.GetDirectoryName(entryPath),
                Mode: host.SelectedMode,
                PreprocessorSymbols: symbols,
                EnvironmentName: envName,
                EnvironmentVariables: envVars,
                EnableTypeChecking: true,
                EnableTypeInference: true,
                InputFingerprint: fingerprint);

            host.AppendBuildLog($"[Build] 纯构建开始：mode={host.SelectedMode}, entry={entryPath}, fingerprint={fingerprint}");
            var result = await workerClient.BuildAsync(request, ct: ct);

            if (ct.IsCancellationRequested) return;

            host.Artifact.ApplyBuildResult(result);
            host.WorkerStatusText = workerClient.IsRunning ? "Worker: 运行中" : "Worker: 待命";
            host.AppendBuildLog($"[Build] 完成：success={result.Success}, status={result.Status}, compile={result.CompileTimeMs:0.0}ms");

            // 编译成功后自动切换到对应产物分析视图（解释模式保留 AST）
            if (result.Success && host.ActiveTab is { IsOld8File: true })
            {
                host.RightTabIndex = host.SelectedMode switch
                {
                    ExecutionMode.Vm => 1,
                    ExecutionMode.Il => 2,
                    _ => 0
                };
            }

            host.StatusBarMessage = result.Success
                ? $"构建成功 ({host.SelectedMode})"
                : $"构建失败：{result.Message}";
        }
        catch (OperationCanceledException)
        {
            host.AppendBuildLog("[Build] 构建已取消。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
        {
            host.AppendBuildLog($"[Build] 异常：{ex.Message}");
            host.StatusBarMessage = $"构建异常：{ex.Message}";
        }
        finally
        {
            host.IsBuilding = false;
        }
    }

    public async Task ExportO8cAsync(string outputPath)
    {
        var (entryPath, error) = runConfigurationService.ResolveCurrentEntry();
        if (entryPath is null)
        {
            host.StatusBarMessage = error ?? "无有效入口";
            return;
        }

        if (!DocumentClassifier.IsOld8Source(entryPath))
        {
            host.StatusBarMessage = "导出入口必须是 .old8 源码文件。";
            return;
        }

        var symbols = runConfigurationService.ParsePreprocessorSymbols();
        var envName = host.SelectedEnvironment == host.DefaultEnvironmentLabel ? null : host.SelectedEnvironment;
        var request = new BuildRequestDto(
            RequestId: Guid.NewGuid().ToString("N")[..10],
            EntryFilePath: entryPath,
            RootDirectory: workspaceService.Current.RootDirectory ?? Path.GetDirectoryName(entryPath),
            Mode: ExecutionMode.Vm,
            PreprocessorSymbols: symbols,
            EnvironmentName: envName,
            ExportO8cPath: outputPath);

        var result = await workerClient.BuildAsync(request);
        host.Artifact.ApplyBuildResult(result);
        host.StatusBarMessage = result.Success ? $"已导出字节码：{outputPath}" : $"导出失败：{result.Message}";
    }
}
