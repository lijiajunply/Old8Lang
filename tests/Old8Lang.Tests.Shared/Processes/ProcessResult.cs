using System.Text;

namespace Old8Lang.Tests.Shared.Processes;

/// <summary>子进程退出状态与原始流；文本按 UTF-8 解码失败替换，字节保留原样。</summary>
public sealed record ProcessResult(
    int ExitCode,
    byte[] StandardOutputBytes,
    byte[] StandardErrorBytes,
    bool TimedOut,
    TimeSpan Duration)
{
    public string StandardOutput => Encoding.UTF8.GetString(StandardOutputBytes);

    public string StandardError => Encoding.UTF8.GetString(StandardErrorBytes);

    public void Deconstruct(out int exitCode, out string stdout, out string stderr)
    {
        exitCode = ExitCode;
        stdout = StandardOutput;
        stderr = StandardError;
    }
}
