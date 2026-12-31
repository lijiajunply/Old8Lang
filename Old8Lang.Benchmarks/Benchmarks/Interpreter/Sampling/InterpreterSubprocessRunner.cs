using System.Diagnostics;

namespace Old8Lang.Benchmarks.Benchmarks.Interpreter.Sampling;

public sealed record InterpreterSubprocessSpec(
    string FileName,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory,
    int TimeoutMs,
    string? ExpectedStandardOutput);

public sealed record InterpreterSubprocessResult(
    bool Succeeded,
    int ProcessId,
    int ExitCode,
    bool TimedOut,
    double ElapsedMs,
    string StandardOutput,
    string StandardError,
    string? Error);

/// <summary>
/// S0 子进程真实启动与管道校验：计时从启动进程到退出（含文件读取与输出），
/// 退出码非零、输出不匹配或超时一律失败，不以空程序或伪造样本替代。
/// </summary>
public static class InterpreterSubprocessRunner
{
    public static InterpreterSubprocessResult Run(InterpreterSubprocessSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (string.IsNullOrWhiteSpace(spec.FileName))
        {
            throw new ArgumentException("子进程文件名不能为空", nameof(spec));
        }

        if (spec.TimeoutMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(spec), spec.TimeoutMs, "子进程超时时间必须为正数");
        }

        var startInfo = new ProcessStartInfo(spec.FileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        if (spec.WorkingDirectory is not null)
        {
            startInfo.WorkingDirectory = spec.WorkingDirectory;
        }

        foreach (var argument in spec.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        var stopwatch = Stopwatch.StartNew();
        try
        {
            if (!process.Start())
            {
                return new InterpreterSubprocessResult(
                    false, 0, -1, false, stopwatch.Elapsed.TotalMilliseconds, string.Empty, string.Empty,
                    "无法启动子进程");
            }

            var processId = process.Id;
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            var exited = process.WaitForExit(spec.TimeoutMs);
            if (!exited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // 进程在超时判定后已自行退出，Kill 无需再执行。
                }
                catch (NotSupportedException)
                {
                    // 当前平台不支持终止整个进程树，保留原超时结果。
                }

                process.WaitForExit(5000);
                var timeoutStdout = SafeResult(stdoutTask);
                var timeoutStderr = SafeResult(stderrTask);
                stopwatch.Stop();
                return new InterpreterSubprocessResult(
                    false, processId, process.HasExited ? process.ExitCode : -1, true,
                    stopwatch.Elapsed.TotalMilliseconds, timeoutStdout, timeoutStderr,
                    $"子进程超时（{spec.TimeoutMs} ms）");
            }

            process.WaitForExit();
            var stdout = stdoutTask.GetAwaiter().GetResult();
            var stderr = stderrTask.GetAwaiter().GetResult();
            stopwatch.Stop();
            var exitCode = process.ExitCode;
            string? error = null;
            if (exitCode != 0)
            {
                error = $"子进程退出码非零：{exitCode}";
            }
            else if (spec.ExpectedStandardOutput is not null &&
                     !string.Equals(
                         NormalizeLines(spec.ExpectedStandardOutput),
                         NormalizeLines(stdout),
                         StringComparison.Ordinal))
            {
                error = $"子进程标准输出不匹配：期望 '{Escape(NormalizeLines(spec.ExpectedStandardOutput))}'，" +
                        $"实际 '{Escape(NormalizeLines(stdout))}'";
            }

            return new InterpreterSubprocessResult(
                error is null,
                processId,
                exitCode,
                false,
                stopwatch.Elapsed.TotalMilliseconds,
                stdout,
                stderr,
                error);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            stopwatch.Stop();
            return new InterpreterSubprocessResult(
                false, 0, -1, false, stopwatch.Elapsed.TotalMilliseconds, string.Empty, string.Empty,
                $"{exception.GetType().Name}: {exception.Message}");
        }
    }

    public static string NormalizeLines(string text)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        return normalized.TrimEnd('\n');
    }

    private static string Escape(string text) => text.Replace("\n", "\\n", StringComparison.Ordinal);

    private static string SafeResult(Task<string> task)
    {
        try
        {
            return task.Wait(2000) ? task.Result : string.Empty;
        }
        catch (AggregateException)
        {
            return string.Empty;
        }
    }
}

/// <summary>定位真实 Release CLI 程序集；缺失时报错，不生成替代程序。</summary>
public static class InterpreterAppLocator
{
    public const string AppDllFileName = "Old8Lang.App.dll";
    public const string OverrideEnvironmentVariable = "OLD8_INTERPRETER_APP_DLL";

    public static string? FindAppAssembly(out string? error)
    {
        error = null;
        var overridePath = Environment.GetEnvironmentVariable(OverrideEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            var fullOverride = Path.GetFullPath(overridePath);
            if (File.Exists(fullOverride))
            {
                return fullOverride;
            }

            error = $"环境变量 {OverrideEnvironmentVariable} 指向的程序集不存在：{fullOverride}";
            return null;
        }

        var direct = Path.Combine(AppContext.BaseDirectory, AppDllFileName);
        if (File.Exists(direct))
        {
            return Path.GetFullPath(direct);
        }

#if DEBUG
        const string configuration = "Debug";
#else
        const string configuration = "Release";
#endif
        foreach (var root in SearchRoots())
        {
            var candidate = Path.Combine(
                root, "apps", "Old8Lang.App", "bin", configuration, "net10.0", AppDllFileName);
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        error = $"未找到 {AppDllFileName}（需要先构建 apps/Old8Lang.App 或设置 {OverrideEnvironmentVariable}）";
        return null;
    }

    private static IEnumerable<string> SearchRoots()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(Path.GetFullPath(start));
            for (var depth = 0; depth < 10 && directory is not null; depth++, directory = directory.Parent)
            {
                yield return directory.FullName;
            }
        }
    }
}
