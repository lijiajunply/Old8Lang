using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Old8Lang.NetLib;
using Old8Lang.ProjectManagement.Templates;
using Old8Lang.Tests.Shared.Processes;
using CliProcessResult = Old8Lang.Tests.Shared.Processes.ProcessResult;

namespace Old8Lang.Tests.Integration.ProjectSystem;

[Trait("Category", "PerformanceSmoke")]
internal sealed class PortConflictException(string message) : Exception(message);

internal sealed class ServerStartException(string message) : Exception(message);

internal sealed record ServerExit(int ExitCode, string StandardOutput, string StandardError);

/// <summary>
/// WebAPI 进程验收助手：独立环境、异步读写 stdout/stderr、等到监听完成的启动消息后再做 /health 探活、
/// 仅对确认端口冲突做有限重试，清理时终止残留进程树。
/// </summary>
internal sealed class WebApiCliHarness(string templatesHome)
{
    private static readonly string[] IsolatedKeys = ["OLD8_WEB_PORT", "OLD8_ENV"];

    public async Task<CliProcessResult> RunAsync(
        string workingDirectory,
        IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string?>? envOverrides = null,
        TimeSpan? timeout = null)
    {
        var environment = BuildEnvironment(envOverrides);
        return await ProcessRunner.RunAsync(
            "dotnet",
            [BuildArtifactLocator.AppAssemblyPath, .. args],
            workingDirectory,
            environment: environment,
            timeout: timeout ?? TimeSpan.FromSeconds(60));
    }

    public async Task<T> WithListeningServerAsync<T>(
        string workingDirectory,
        Func<int, IReadOnlyList<string>> argsForPort,
        Func<int, RunningWebApiProcess, Task<T>> action,
        Func<int, IReadOnlyDictionary<string, string?>?>? envForPort = null,
        Action<int>? preparePort = null,
        int maxAttempts = 3,
        TimeSpan? readyTimeout = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            var port = WebApiHttpServer.FindAvailableLoopbackPort();
            preparePort?.Invoke(port);
            RunningWebApiProcess? process = null;
            try
            {
                process = await StartListeningAsync(
                    workingDirectory,
                    argsForPort(port),
                    port,
                    envForPort?.Invoke(port),
                    readyTimeout);
                var result = await action(port, process);

                if (!process.HasExited)
                {
                    await process.SendInterruptAsync();
                    var exit = await process.WaitForExitAsync(TimeSpan.FromSeconds(10));
                    if (exit.ExitCode != 0)
                    {
                        throw new InvalidOperationException(
                            $"服务进程在 SIGINT 后未正常退出，退出码 {exit.ExitCode}。\nSTDOUT:\n{exit.StandardOutput}\nSTDERR:\n{exit.StandardError}");
                    }
                }

                return result;
            }
            catch (PortConflictException) when (attempt < maxAttempts)
            {
                // 仅在确认监听端口冲突后换端口重试。
            }
            finally
            {
                if (process is not null)
                {
                    await process.DisposeAsync();
                }
            }
        }
    }

    public Task<RunningWebApiProcess> StartListeningAtAsync(
        string workingDirectory,
        IReadOnlyList<string> args,
        int expectedPort,
        IReadOnlyDictionary<string, string?>? envOverrides = null,
        TimeSpan? readyTimeout = null)
        => StartListeningAsync(workingDirectory, args, expectedPort, envOverrides, readyTimeout);

    private async Task<RunningWebApiProcess> StartListeningAsync(
        string workingDirectory,
        IReadOnlyList<string> args,
        int port,
        IReadOnlyDictionary<string, string?>? envOverrides,
        TimeSpan? readyTimeout)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var (key, value) in BuildEnvironment(envOverrides))
        {
            if (value is null)
            {
                psi.Environment.Remove(key);
            }
            else
            {
                psi.Environment[key] = value;
            }
        }

        psi.ArgumentList.Add(BuildArtifactLocator.AppAssemblyPath);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        var process = new RunningWebApiProcess(psi);
        try
        {
            process.Start();
            await process.WaitUntilHealthyAsync(port, readyTimeout ?? TimeSpan.FromSeconds(20));
            await process.PrepareInterruptAsync();
            return process;
        }
        catch (PortConflictException)
        {
            await process.DisposeAsync();
            throw;
        }
        catch
        {
            await process.DisposeAsync();
            throw;
        }
    }

    private Dictionary<string, string?> BuildEnvironment(IReadOnlyDictionary<string, string?>? envOverrides)
    {
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var key in IsolatedKeys)
        {
            environment[key] = null;
        }

        environment[TemplateStore.StoreHomeEnvVar] = templatesHome;
        if (envOverrides is not null)
        {
            foreach (var (key, value) in envOverrides)
            {
                environment[key] = value;
            }
        }

        return environment;
    }

    public static void RewriteGeneratedPort(string projectDir, int port)
    {
        var envPath = Path.Combine(projectDir, ".old8env");
        if (File.Exists(envPath))
        {
            var content = File.ReadAllText(envPath);
            content = Regex.Replace(content, @"(?m)^OLD8_WEB_PORT=.*$", $"OLD8_WEB_PORT={port}");
            File.WriteAllText(envPath, content);
        }

        var mainPath = Path.Combine(projectDir, "src", "main.old8");
        if (File.Exists(mainPath))
        {
            var content = File.ReadAllText(mainPath);
            content = Regex.Replace(content, "portRaw <- \"\\d+\"", $"portRaw <- \"{port}\"");
            File.WriteAllText(mainPath, content);
        }
    }
}

/// <summary>正在监听的 Old8Lang CLI 服务进程，异步收集双路输出，清理时强杀残留进程树。</summary>
internal sealed class RunningWebApiProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _stdout = new();
    private readonly StringBuilder _stderr = new();
    private readonly object _outputLock = new();
    private WindowsConsoleInterrupt? _windowsInterrupt;

    public RunningWebApiProcess(ProcessStartInfo startInfo)
    {
        _process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        _process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (_outputLock) _stdout.AppendLine(e.Data);
        };
        _process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (_outputLock) _stderr.AppendLine(e.Data);
        };
    }

    public int Id => _process.Id;

    public bool HasExited => _process.HasExited;

    public string Stdout
    {
        get
        {
            lock (_outputLock) return _stdout.ToString();
        }
    }

    public string Stderr
    {
        get
        {
            lock (_outputLock) return _stderr.ToString();
        }
    }

    public void Start()
    {
        if (!_process.Start())
        {
            throw new InvalidOperationException("无法启动 Old8Lang.App 进程。");
        }

        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        if (OperatingSystem.IsWindows())
        {
            _windowsInterrupt = new WindowsConsoleInterrupt(_process.Id);
        }
    }

    /// <summary>等待中断辅助进程就绪，使随后的中断立即送达，不受其启动时间影响。</summary>
    public Task PrepareInterruptAsync() => _windowsInterrupt?.WaitUntilReadyAsync() ?? Task.CompletedTask;

    /// <summary>
    /// 等待服务输出监听完成的启动消息，再确认 /health 可用；两步共用同一个总时限。
    /// </summary>
    /// <remarks>
    /// 启动消息出现前不得发出任何连接：HttpListener 在 Listen 之后、初始化完成之前收到连接时，
    /// 会以 ArgumentNullException 启动失败。
    /// </remarks>
    public async Task WaitUntilHealthyAsync(int port, TimeSpan timeout)
    {
        var listeningLine = $"WebApiServer listening on http://127.0.0.1:{port}";
        var listening = false;
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        http.Timeout = TimeSpan.FromMilliseconds(700);
        var healthUri = new Uri($"http://127.0.0.1:{port}/health");
        var deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            if (_process.HasExited)
            {
                FinishOutput();
                if (IsPortConflict(Stdout + Stderr))
                {
                    throw new PortConflictException(
                        $"端口 {port} 已被占用。\nSTDOUT:\n{Stdout}\nSTDERR:\n{Stderr}");
                }

                throw new ServerStartException(
                    $"服务进程在就绪前退出，退出码 {_process.ExitCode}。\nSTDOUT:\n{Stdout}\nSTDERR:\n{Stderr}");
            }

            listening = listening || HasOutputLine(listeningLine);
            if (!listening)
            {
                await Task.Delay(20);
                continue;
            }

            try
            {
                using var response = await http.GetAsync(healthUri);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                // 单次探活超时，继续轮询直到总超时。
            }
            catch (HttpRequestException)
            {
                // 单次连接失败，继续轮询；进程退出由循环开头报告。
            }

            await Task.Delay(50);
        }

        if (IsPortConflict(Stdout + Stderr))
        {
            throw new PortConflictException(
                $"端口 {port} 已被占用。\nSTDOUT:\n{Stdout}\nSTDERR:\n{Stderr}");
        }

        throw new TimeoutException(
            $"WebAPI 进程未在 {timeout.TotalSeconds:0.#} 秒内就绪（{(listening ? "已监听，GET /health 未成功" : "未输出监听完成消息")}）。\nSTDOUT:\n{Stdout}\nSTDERR:\n{Stderr}");
    }

    public async Task SendInterruptAsync()
    {
        if (_process.HasExited)
        {
            return;
        }

        if (_windowsInterrupt is not null)
        {
            await _windowsInterrupt.SendAsync();
            return;
        }

        using var kill = Process.Start(new ProcessStartInfo("kill")
        {
            ArgumentList = { "-INT", _process.Id.ToString() },
            UseShellExecute = false,
            CreateNoWindow = true
        });
        if (kill is not null)
        {
            await kill.WaitForExitAsync();
        }
    }

    public async Task<ServerExit> WaitForExitAsync(TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await _process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException(
                $"服务进程未在 {timeout.TotalSeconds:0.#} 秒内退出。\nSTDOUT:\n{Stdout}\nSTDERR:\n{Stderr}");
        }

        FinishOutput();
        return new ServerExit(_process.ExitCode, Stdout, Stderr);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try
                {
                    await _process.WaitForExitAsync(cts.Token);
                }
                catch (OperationCanceledException)
                {
                    // 清场失败不掩盖测试断言。
                }
            }
        }
        catch (InvalidOperationException)
        {
            // 进程未启动或已退出。
        }
        finally
        {
            _windowsInterrupt?.Dispose();
            _process.Dispose();
        }
    }

    private void FinishOutput()
    {
        try
        {
            _process.WaitForExit();
        }
        catch (InvalidOperationException)
        {
            // 进程未启动。
        }
    }

    private bool HasOutputLine(string line) =>
        Stdout.Split('\n').Any(output => string.Equals(output.TrimEnd('\r'), line, StringComparison.Ordinal));

    // 产品对所有监听启动失败都提示“端口可能已被占用”，不能单凭它认定冲突，否则其他启动失败会被换端口重试掩盖。
    // 端口冲突的具体说明在各平台一致，不随系统语言变化。
    private static bool IsPortConflict(string output) =>
        output.Contains("Address already in use", StringComparison.OrdinalIgnoreCase);
}
