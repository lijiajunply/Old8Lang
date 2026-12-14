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
        CancellationToken cancellationToken = default)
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

        var cwd = workingDirectory ?? Path.GetDirectoryName(Path.GetFullPath(filePath));
        return await RunProcessAsync(args, cwd, environmentVariables, onOutput, onError, cancellationToken);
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
        if (string.IsNullOrWhiteSpace(scriptName))
        {
            throw new ArgumentException("脚本名不能为空。", nameof(scriptName));
        }

        var args = new List<string> { "run", scriptName };
        if (extraArgs is not null)
        {
            args.AddRange(extraArgs);
        }

        return await RunProcessAsync(args, projectDirectory, environmentVariables, onOutput, onError, cancellationToken);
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
            catch
            {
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
        catch
        {
        }
    }

    public void Dispose() => Stop();
}
