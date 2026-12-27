using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// Windows 上向指定进程的控制台发送 Ctrl+Break，触发 <see cref="Console.CancelKeyPress"/>，
/// 与其他平台的 <c>kill -INT</c> 对应。
/// </summary>
/// <remarks>
/// 发送前必须先附加到目标的控制台，而一个进程同时只能附加一个控制台，所以由独立的辅助进程完成，
/// 不改变测试进程自身的控制台与控制信号设置。辅助进程由 <see cref="WindowsConsoleInterruptHelper"/> 实现并提前启动，收到通知后立即发送。
/// 不使用 Ctrl+C：以 CREATE_NEW_PROCESS_GROUP 启动的进程及其后代会忽略它，而发送调用仍报告成功；Ctrl+Break 不受影响。
/// 事件会送达控制台内的全部进程，因此发送前核实其中只有目标与辅助进程，否则不发送。
/// 调用方在释放本对象之前须保持目标的 <see cref="Process"/> 对象存活，避免进程编号被重用。
/// </remarks>
internal sealed class WindowsConsoleInterrupt : IDisposable
{
    private static readonly TimeSpan HelperTimeout = TimeSpan.FromSeconds(30);
    private readonly EventWaitHandle _ready;
    private readonly EventWaitHandle _send;
    private readonly Process _helper;
    private readonly StringBuilder _output = new();

    public WindowsConsoleInterrupt(int processId)
    {
        var name = $"Local\\old8-interrupt-{Guid.NewGuid():N}";
        _ready = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-ready");
        _send = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-send");
        var startInfo = CreateHelperStartInfo(
            name + "-ready", name + "-send", processId.ToString(CultureInfo.InvariantCulture));
        _helper = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        _helper.OutputDataReceived += (_, e) => AppendOutput(e.Data);
        _helper.ErrorDataReceived += (_, e) => AppendOutput(e.Data);
        _helper.Exited += (_, _) => StopWaiting();
        try
        {
            _helper.Start();
        }
        catch (Win32Exception exception)
        {
            _helper.Dispose();
            _ready.Dispose();
            _send.Dispose();
            throw new InvalidOperationException("无法启动 Ctrl+Break 辅助进程。", exception);
        }

        _helper.StandardInput.Close();
        _helper.BeginOutputReadLine();
        _helper.BeginErrorReadLine();
    }

    /// <summary>以本测试程序集的入口点启动辅助进程；程序集及其 runtimeconfig 由测试项目构建生成。</summary>
    internal static ProcessStartInfo CreateHelperStartInfo(params string[] helperArguments)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add(typeof(WindowsConsoleInterruptHelper).Assembly.Location);
        startInfo.ArgumentList.Add(WindowsConsoleInterruptHelper.Marker);
        foreach (var argument in helperArguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    public async Task WaitUntilReadyAsync()
    {
        var signaled = await Task.Run(() => _ready.WaitOne(HelperTimeout));
        if (!signaled || _helper.HasExited)
        {
            throw new InvalidOperationException($"Ctrl+Break 辅助进程未就绪。{Describe()}");
        }
    }

    /// <summary>
    /// 发送 Ctrl+Break；辅助进程确认自己也收到该事件才算发送成功，否则抛出异常，不改用强制结束。
    /// 目标是否正常退出由调用方检查。
    /// </summary>
    public async Task SendAsync()
    {
        await WaitUntilReadyAsync();
        _send.Set();
        try
        {
            await _helper.WaitForExitAsync().WaitAsync(HelperTimeout);
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException($"Ctrl+Break 辅助进程未在时限内结束。{Describe()}", exception);
        }

        if (_helper.ExitCode != 0)
        {
            throw new InvalidOperationException($"无法发送 Ctrl+Break。{Describe()}");
        }
    }

    public void Dispose()
    {
        try
        {
            if (!_helper.HasExited)
            {
                _helper.Kill(entireProcessTree: true);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // 辅助进程恰好退出。
        }

        _helper.Dispose();
        _ready.Dispose();
        _send.Dispose();
    }

    /// <summary>辅助进程在就绪前退出时结束等待，由等待方检查退出状态。</summary>
    private void StopWaiting()
    {
        try
        {
            _ready.Set();
        }
        catch (ObjectDisposedException)
        {
            // 已经释放，没有等待方。
        }
    }

    private void AppendOutput(string? line)
    {
        if (line is null) return;
        lock (_output) _output.AppendLine(line);
    }

    private string Describe()
    {
        lock (_output)
        {
            return _helper.HasExited ? $"退出码 {_helper.ExitCode}。\n{_output}" : $"辅助进程仍在运行。\n{_output}";
        }
    }
}
