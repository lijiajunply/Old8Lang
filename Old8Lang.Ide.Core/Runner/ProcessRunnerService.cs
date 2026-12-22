using System.Diagnostics;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Core.Runner;

/// <summary>
/// 独立子进程运行器：执行 <c>-f</c> / <c>-il</c> / <c>-vm</c> / <c>-s</c> 及 <c>--perf</c>，
/// 支持实时 stdout/stderr 流式输出、stdin 输入、取消与进程树清理。
/// </summary>
public sealed class ProcessRunnerService(ToolPathsResolver pathsResolver) : IDisposable
{
    private Process? _activeProcess;
    private readonly Lock _gate = new();

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _activeProcess is { HasExited: false };
            }
        }
    }

    public event Action<string>? OutputReceived;
    public event Action<string>? ErrorReceived;

    public async Task<int> RunFileAsync(
        string filePath,
        ExecutionMode mode,
        IReadOnlyList<string>? preprocessorSymbols = null,
        IReadOnlyList<string>? extraArgs = null,
        string? workingDirectory = null,
        IReadOnlyDictionary<string, string>? environmentVariables = null,
        bool syntaxCheckOnly = false,
        string? perfOutputJsonPath = null,
        bool perfDetailed = false,
        Action<string>? onOutput = null,
        Action<string>? onError = null,
        CancellationToken cancellationToken = default,
        string? environmentName = null)
    {
        var args = BuildRunArguments(
            filePath,
            mode,
            preprocessorSymbols,
            extraArgs,
            syntaxCheckOnly,
            perfOutputJsonPath,
            perfDetailed,
            environmentName);

        var cwd = workingDirectory ?? Path.GetDirectoryName(Path.GetFullPath(filePath));
        return await RunProcessAsync(args, cwd, environmentVariables, onOutput, onError, cancellationToken);
    }

    /// <summary>
    /// 构造与 VS Code 扩展一致的 CLI 参数数组：模式或 -s、目标文件、显式环境名、预处理符号、性能参数与附加参数。
    /// 未显式选择环境时不传 --env，让 CLI 按项目默认处理。
    /// </summary>
    public static List<string> BuildRunArguments(
        string filePath,
        ExecutionMode mode,
        IReadOnlyList<string>? preprocessorSymbols = null,
        IReadOnlyList<string>? extraArgs = null,
        bool syntaxCheckOnly = false,
        string? perfOutputJsonPath = null,
        bool perfDetailed = false,
        string? environmentName = null)
    {
        var args = new List<string>();
        if (syntaxCheckOnly)
        {
            args.Add("-s");
        }
        else
        {
            args.Add(mode switch
            {
                ExecutionMode.Il => "-il",
                ExecutionMode.Vm => "-vm",
                _ => "-f"
            });
        }

        args.Add(filePath);

        if (!string.IsNullOrWhiteSpace(environmentName))
        {
            args.Add("--env");
            args.Add(environmentName.Trim());
        }

        if (preprocessorSymbols is not null)
        {
            foreach (var sym in preprocessorSymbols.Where(s => !string.IsNullOrWhiteSpace(s)))
            {
                args.Add("-D");
                args.Add(sym.Trim());
            }
        }

        if (!string.IsNullOrWhiteSpace(perfOutputJsonPath))
        {
            args.Add("--perf");
            if (perfDetailed && mode == ExecutionMode.Interpreter)
            {
                args.Add("--perf-detailed");
            }
            args.Add("--perf-output");
            args.Add(perfOutputJsonPath);
        }

        if (extraArgs is not null)
        {
            args.AddRange(extraArgs);
        }

        return args;
    }

    /// <summary>
    /// 在项目根目录执行 <c>Old8Lang.App run &lt;script-name&gt;</c>，运行 <c>o8package.json</c>
    /// 顶层 <c>scripts</c> 中的条目；工作目录固定为项目根。
    /// </summary>
    public async Task<int> RunScriptAsync(
        string scriptName,
        string projectDirectory,
        IReadOnlyList<string>? extraArgs = null,
        IReadOnlyDictionary<string, string>? environmentVariables = null,
        Action<string>? onOutput = null,
        Action<string>? onError = null,
        CancellationToken cancellationToken = default)
    {
        var args = BuildScriptArguments(scriptName, extraArgs);
        return await RunProcessAsync(args, projectDirectory, environmentVariables, onOutput, onError, cancellationToken);
    }

    /// <summary>
    /// 构造顶层脚本调用参数：仅 <c>run &lt;script&gt;</c> 与额外参数，不强加模式或 --env 标志。
    /// </summary>
    public static List<string> BuildScriptArguments(
        string scriptName,
        IReadOnlyList<string>? extraArgs = null)
    {
        if (string.IsNullOrWhiteSpace(scriptName))
        {
            throw new ArgumentException("脚本名不能为空。", nameof(scriptName));
        }

        var args = new List<string> { "run", scriptName.Trim() };
        if (extraArgs is not null)
        {
            args.AddRange(extraArgs);
        }

        return args;
    }

    private async Task<int> RunProcessAsync(
        List<string> args,
        string? cwd,
        IReadOnlyDictionary<string, string>? environmentVariables,
        Action<string>? onOutput,
        Action<string>? onError,
        CancellationToken cancellationToken)
    {
        var psi = pathsResolver.CreateCliStartInfo(args, cwd);
        if (environmentVariables is not null)
        {
            foreach (var (k, v) in environmentVariables)
            {
                psi.Environment[k] = v;
            }
        }

        if (args.Count > 0 && args[0] is "-s" or "-f" or "-il" or "-vm")
            psi.Environment["OLD8_EDITOR_DIAGNOSTICS"] = "1";

        Stop();

        var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 Old8Lang.App 子进程。");
        lock (_gate)
        {
            _activeProcess = process;
        }

        using var reg = cancellationToken.Register(Stop);

        var outputHandler = onOutput ?? (line => OutputReceived?.Invoke(line));
        var errorHandler = onError ?? (line => ErrorReceived?.Invoke(line));
        var stdoutTask = PumpStreamAsync(process.StandardOutput, outputHandler);
        var stderrTask = PumpStreamAsync(process.StandardError, errorHandler);

        try
        {
            await process.WaitForExitAsync(cancellationToken);
            await Task.WhenAll(stdoutTask, stderrTask);
            return process.ExitCode;
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_activeProcess, process))
                {
                    _activeProcess = null;
                }
            }

            process.Dispose();
        }
    }

    public async Task WriteStandardInputAsync(string text)
    {
        Process? proc;
        lock (_gate)
        {
            proc = _activeProcess;
        }

        if (proc is { HasExited: false })
        {
            await proc.StandardInput.WriteLineAsync(text);
            await proc.StandardInput.FlushAsync();
        }
    }

    public void Stop()
    {
        Process? proc;
        lock (_gate)
        {
            proc = _activeProcess;
        }

        if (proc is { HasExited: false })
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) {
                // 进程可能已退出
            }
        }
    }

    private static async Task PumpStreamAsync(StreamReader reader, Action<string> callback)
    {
        try
        {
            while (true)
            {
                var line = await reader.ReadLineAsync();
                if (line is null) break;
                callback(line);
            }
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) { Trace.TraceWarning("{0}", caughtException); }
    }

    public void Dispose() => Stop();
}
