using System.Diagnostics;

namespace Old8Lang.Ide.Services;

public readonly record struct SystemAccessibilityState(
    bool ReduceMotion,
    bool ReduceTransparency,
    bool IncreaseContrast,
    bool ProbeSucceeded);

/// <summary>
/// 探测操作系统可访问性偏好（减少动画 / 降低透明 / 增加对比度）。
/// 探测失败时返回安全保守默认值，不阻塞启动。
/// </summary>
public static class SystemAccessibilityProbe
{
    public static SystemAccessibilityState Probe()
    {
        if (OperatingSystem.IsMacOS())
        {
            return ProbeMacOs();
        }

        // Windows / Linux 未提供无侵入跨平台探针时，返回 ProbeSucceeded=false，由 IDE 内显式开关控制。
        return new SystemAccessibilityState(false, false, false, ProbeSucceeded: false);
    }

    private static SystemAccessibilityState ProbeMacOs()
    {
        var reduceMotion = ReadMacUniversalAccessBool("reduceMotion", out var ok1);
        var reduceTransparency = ReadMacUniversalAccessBool("reduceTransparency", out var ok2);
        var increaseContrast = ReadMacUniversalAccessBool("increaseContrast", out var ok3);
        return new SystemAccessibilityState(
            ReduceMotion: reduceMotion,
            ReduceTransparency: reduceTransparency,
            IncreaseContrast: increaseContrast,
            ProbeSucceeded: ok1 || ok2 || ok3);
    }

    private static bool ReadMacUniversalAccessBool(string key, out bool succeeded)
    {
        succeeded = false;
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "/usr/bin/defaults",
                ArgumentList = { "read", "com.apple.universalaccess", key },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (proc is null) return false;
            if (!proc.WaitForExit(400))
            {
                try { proc.Kill(); } catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }
                return false;
            }

            if (proc.ExitCode != 0)
            {
                // 键未写入表示系统保持默认关闭
                succeeded = true;
                return false;
            }

            var output = proc.StandardOutput.ReadToEnd().Trim();
            succeeded = true;
            return output is "1" or "true" or "TRUE" or "YES";
        }
        catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) {
            return false;
        }
    }
}
