using System.Diagnostics;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>验证辅助进程确实可由测试程序集启动，并在不满足条件时按阶段报告失败。正常发送由 WebAPI 进程用例覆盖。</summary>
public sealed class WindowsConsoleInterruptTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Helper_WithoutArguments_ReportsInvalidStart()
    {
        var result = await RunHelperAsync();

        Assert.Equal(WindowsConsoleInterruptHelper.InvalidStart, result.ExitCode);
        Assert.Contains("stage: started", result.StandardError, StringComparison.Ordinal);
        Assert.Contains("Invalid arguments", result.StandardError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Helper_WithMissingEvents_NeverReportsReady()
    {
        var name = $"Local\\old8-interrupt-missing-{Guid.NewGuid():N}";

        var result = await RunHelperAsync(name + "-ready", name + "-send", "1");

        var (exitCode, message) = OperatingSystem.IsWindows()
            ? (WindowsConsoleInterruptHelper.OpenEventFailed, "OpenExisting failed: WaitHandleCannotBeOpenedException")
            : (WindowsConsoleInterruptHelper.InvalidStart, "Unsupported platform");
        Assert.Equal(exitCode, result.ExitCode);
        Assert.Contains(message, result.StandardError, StringComparison.Ordinal);
        Assert.DoesNotContain("stage: signal ready", result.StandardError, StringComparison.Ordinal);
    }

    /// <summary>目标控制台内还有其他进程时必须拒绝发送；其他平台没有命名事件，不能创建该对象。</summary>
    [Fact]
    public async Task Send_WithUnrelatedConsoleMember_IsRejected()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Throws<PlatformNotSupportedException>(() => new WindowsConsoleInterrupt(Environment.ProcessId));
            return;
        }

        // 外层 cmd 等待内层交互式 cmd，两者共用一个独立的控制台；内层输出首行后即已附加。
        using var target = new Process
        {
            StartInfo = new ProcessStartInfo("cmd.exe")
            {
                ArgumentList = { "/d", "/c", "cmd.exe /d /q" },
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true
            }
        };
        target.Start();
        try
        {
            Assert.NotNull(await target.StandardOutput.ReadLineAsync().WaitAsync(Timeout));
            using var interrupt = new WindowsConsoleInterrupt(target.Id);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(interrupt.SendAsync);

            Assert.Contains($"退出码 {WindowsConsoleInterruptHelper.UnexpectedMembers}", exception.Message,
                StringComparison.Ordinal);
            Assert.Contains("Unexpected console members: count=3", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("stage: install handler", exception.Message, StringComparison.Ordinal);
            Assert.False(target.HasExited);
        }
        finally
        {
            target.Kill(entireProcessTree: true);
        }
    }

    private static async Task<ProcessResult> RunHelperAsync(params string[] arguments)
    {
        var startInfo = WindowsConsoleInterrupt.CreateHelperStartInfo(arguments);
        var result = await ProcessRunner.RunAsync(startInfo.FileName, startInfo.ArgumentList, timeout: Timeout);
        Assert.False(result.TimedOut);
        return result;
    }
}
