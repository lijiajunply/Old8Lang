using Avalonia.Threading;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Sessions;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Services;

/// <summary>持久的解释会话编排所需的宿主状态、输出与导航回调。</summary>
public interface IInterpreterSessionHost
{
    DocumentTabViewModel? ActiveTab { get; }
    WorkspaceState ActiveProjectContext { get; }
    string SelectedEnvironment { get; }
    ExecutionMode SelectedMode { get; }
    string StdinText { get; set; }
    string StatusBarMessage { get; set; }
    string SessionStatusText { get; set; }
    void AppendSessionOutput(string text);
    void NavigateToLocation(string filePath, int line, int column);
    void ActivateInterpreterPanel();
}

/// <summary>
/// 持久解释会话编排：按项目环境/工具签名复用或重建会话进程、发送代码片段并回写结果状态，
/// 支持重置、取消当前片段、停止与释放会话。
/// </summary>
public sealed class InterpreterSessionService(
    WorkspaceService workspaceService,
    ToolPathsResolver pathsResolver,
    RunConfigurationService runConfigurationService,
    IInterpreterSessionHost host)
{
    private InterpreterSessionClient? _session;
    private bool _sessionExecuting;
    private string? _sessionKey;
    private string? _sessionRoot;

    public bool HasActiveSession => _session is not null;

    public void Close(string reason)
    {
        if (_session is null)
        {
            return;
        }

        var session = _session;
        _session = null;
        _sessionExecuting = false;
        _sessionKey = null;
        _sessionRoot = null;
        session.Dispose();
        host.AppendSessionOutput($">>> {reason}\n");
        host.SessionStatusText = "解释会话: 已停止";
    }

    public void CloseIfRootChanged(string? root, string reason)
    {
        if (_session is not null &&
            !string.Equals(_sessionRoot, root, StringComparison.OrdinalIgnoreCase))
        {
            Close(reason);
        }
    }

    public void DisposeSession()
    {
        _session?.Dispose();
        _session = null;
        _sessionExecuting = false;
        _sessionKey = null;
        _sessionRoot = null;
    }

    public async Task RunSnippetInSessionAsync(string code, int startLine)
    {
        if (host.ActiveTab is not { IsOld8File: true } tab)
        {
            host.StatusBarMessage = "请先打开一个 .old8 源码文档。";
            return;
        }

        var sourcePath = tab.FilePath;
        var root = host.ActiveProjectContext.RootDirectory;
        if (string.IsNullOrWhiteSpace(root))
        {
            root = Path.GetDirectoryName(sourcePath) ?? Directory.GetCurrentDirectory();
        }

        var tool = pathsResolver.ResolveCli(root);
        if (!tool.IsAvailable || string.IsNullOrWhiteSpace(tool.Command))
        {
            host.StatusBarMessage = tool.Error ?? "Old8Lang CLI 不可用，无法启动解释会话。";
            return;
        }

        var envVars = host.ActiveProjectContext.Kind == WorkspaceKind.Project
            ? workspaceService.ResolveEnvironmentVariables(
                runConfigurationService.BuildCurrentRunConfig(null),
                host.ActiveProjectContext)
            : null;
        var envSignature = envVars is null
            ? ""
            : string.Join(";", envVars.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}={pair.Value}"));
        var sessionKey = $"{root}|{tool.Command}|{host.SelectedEnvironment}|{host.SelectedMode}|{envSignature}";
        if (_session is not null &&
            !string.Equals(_sessionKey, sessionKey, StringComparison.Ordinal))
        {
            Close("项目环境或工具已变更，旧解释会话已关闭；本次发送将重新打开。");
        }

        if (_session is null)
        {
            _sessionRoot = root;
            _sessionKey = sessionKey;
            InterpreterSessionClient? client = null;
            client = new InterpreterSessionClient(
                pathsResolver,
                root,
                envVars,
                eventData =>
                {
                    if (string.Equals(eventData.Kind, "output", StringComparison.Ordinal) && eventData.Text is { Length: > 0 } text)
                    {
                        host.AppendSessionOutput(text);
                    }
                },
                stderr => host.AppendSessionOutput($"[stderr] {stderr}\n"),
                prompt => Dispatcher.UIThread.Invoke(() =>
                {
                    var value = host.StdinText;
                    host.StdinText = string.Empty;
                    if (string.IsNullOrEmpty(value) && prompt is { Length: > 0 })
                    {
                        host.StatusBarMessage = prompt;
                    }

                    return value;
                }),
                (reason, expected) => Dispatcher.UIThread.Post(() =>
                {
                    host.AppendSessionOutput($"[解释会话已退出] {reason}\n");
                    // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                    if (ReferenceEquals(_session, client))
                    {
                        _session = null;
                        _sessionKey = null;
                        _sessionRoot = null;
                        host.SessionStatusText = expected ? "解释会话: 已停止" : "解释会话: 已退出";
                    }

                    if (!expected)
                    {
                        host.StatusBarMessage = $"解释会话意外退出：{reason}";
                    }
                }));
            _session = client;
        }

        host.ActivateInterpreterPanel();
        var relative = PathRelative(sourcePath, root);
        host.AppendSessionOutput($"\n>>> 解释会话 · {relative}:{startLine + 1}\n--- 发送的语句 ---\n{code}\n--- 执行结果 ---\n");
        host.SessionStatusText = "解释会话: 运行中...";
        host.StatusBarMessage = "解释会话运行中...";
        _sessionExecuting = true;
        try
        {
            var result = await _session.ExecuteAsync(code, sourcePath, startLine);
            if (string.Equals(result.Status, "ok", StringComparison.Ordinal))
            {
                host.AppendSessionOutput(">>> 执行完成\n");
                host.SessionStatusText = "解释会话: 就绪";
                host.StatusBarMessage = "解释会话执行完成";
            }
            else if (string.Equals(result.Status, "cancelled", StringComparison.Ordinal))
            {
                host.AppendSessionOutput(">>> 当前片段已取消，解释会话与已有绑定保留\n");
                host.SessionStatusText = "解释会话: 就绪";
                host.StatusBarMessage = "解释会话当前执行已取消";
            }
            else
            {
                var error = result.Error ?? "执行失败";
                host.AppendSessionOutput($">>> 执行失败：{error}\n");
                host.SessionStatusText = "解释会话: 执行失败";
                host.StatusBarMessage = $"解释会话执行失败：{error.Split('\n')[0]}";
                if (!string.IsNullOrWhiteSpace(result.Source) && result.Line is { } line && line > 0)
                {
                    host.NavigateToLocation(result.Source, line, Math.Max(1, (result.Column ?? 0) + 1));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            host.AppendSessionOutput($">>> 会话请求失败：{ex.Message}\n");
            host.SessionStatusText = "解释会话: 请求失败";
            host.StatusBarMessage = $"解释会话请求失败：{ex.Message}";
        }
        finally
        {
            _sessionExecuting = false;
        }
    }

    public async Task ResetInterpreterSessionAsync()
    {
        if (_session is null)
        {
            host.StatusBarMessage = "当前没有正在运行的 Old8Lang 解释会话。";
            return;
        }

        try
        {
            var result = await _session.ResetAsync();
            host.AppendSessionOutput(string.Equals(result.Status, "ok", StringComparison.Ordinal)
                ? $">>> 解释会话已重置（resetCount={result.ResetCount ?? 0}）\n"
                : $">>> 解释会话重置失败：{result.Error ?? "未知错误"}\n");
            host.SessionStatusText = "解释会话: 已重置";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            host.AppendSessionOutput($">>> 解释会话重置失败：{ex.Message}\n");
            host.StatusBarMessage = $"解释会话重置失败：{ex.Message}";
        }
    }

    public async Task CancelSessionExecutionAsync()
    {
        if (_session is null || !_sessionExecuting)
        {
            host.StatusBarMessage = "当前没有正在执行的解释会话片段。";
            return;
        }

        try
        {
            var result = await _session.CancelAsync();
            host.AppendSessionOutput(string.Equals(result.Status, "ok", StringComparison.Ordinal)
                ? ">>> 已请求取消当前片段（保留解释会话）\n"
                : $">>> 取消请求失败：{result.Error ?? "未知错误"}\n");
            host.StatusBarMessage = "已请求取消当前解释会话片段";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            host.StatusBarMessage = $"取消解释会话片段失败：{ex.Message}";
        }
    }

    public void StopInterpreterSession()
    {
        if (_session is null)
        {
            host.StatusBarMessage = "当前没有正在运行的 Old8Lang 解释会话。";
            return;
        }

        Close("用户停止了 Old8Lang 解释会话。");
    }

    private static string PathRelative(string filePath, string root)
    {
        try
        {
            return Path.GetRelativePath(root, filePath).Replace('\\', '/');
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return Path.GetFileName(filePath);
        }
    }
}
