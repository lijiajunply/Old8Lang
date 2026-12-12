using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Old8LangLib;

/// <summary>
/// 操作系统相关功能模块，提供系统信息获取和命令执行功能
/// </summary>
public static class OS
{
    /// <summary>
    /// 获取操作系统基本信息
    /// </summary>
    /// <returns>包含机器名、用户名、系统启动时间和工作集大小的字符串</returns>
    public static string OsInfo()
    {
        var sb = new StringBuilder();
        sb.Append($"MachineName: {Environment.MachineName} \n");
        sb.Append($"UserName : {Environment.UserName} \n");
        sb.Append($"TickCount : {Environment.TickCount} \n");
        sb.Append($"WorkingSet : {Environment.WorkingSet} \n");
        return sb.ToString();
    }

    /// <summary>
    /// 执行系统命令
    /// </summary>
    /// <param name="code">要执行的命令字符串</param>
    /// <returns>命令执行的标准输出结果</returns>
    /// <exception cref="ArgumentNullException">当命令字符串为空时抛出</exception>
    /// <exception cref="InvalidOperationException">当命令执行失败时抛出</exception>
    public static string Process(string code)
    {
        if (string.IsNullOrEmpty(code))
        {
            throw new ArgumentNullException(nameof(code), "命令字符串不能为空");
        }

        var isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var startInfo = new System.Diagnostics.ProcessStartInfo
        {
            // 通过系统 shell 执行，保证重定向、管道与内建命令在三种平台上语义一致。
            FileName = isWindows ? "cmd.exe" : "/bin/bash",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(isWindows ? "/c" : "-c");
        startInfo.ArgumentList.Add(code);

        using var process = System.Diagnostics.Process.Start(startInfo)
                            ?? throw new InvalidOperationException("无法启动命令解释器");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        // 统一去掉末尾换行：echo 在 Windows 输出 CRLF、Unix 输出 LF，语言层看到相同结果。
        return output.TrimEnd('\r', '\n');
    }
}