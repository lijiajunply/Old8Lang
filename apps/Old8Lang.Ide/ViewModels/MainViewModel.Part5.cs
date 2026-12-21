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

partial class MainViewModel
{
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
                    ExecutionOutput.RunDiagnostic = cliError;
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
                try { File.Delete(perfJsonPath); } catch (Exception __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }
            }
        }
    }

} 
