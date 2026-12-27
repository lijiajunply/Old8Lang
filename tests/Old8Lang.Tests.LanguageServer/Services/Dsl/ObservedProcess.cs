using System.Diagnostics;

namespace Old8Lang.Tests.LanguageServer.Services.Dsl;

/// <summary>
/// 测试期间持有句柄的进程。Windows 上句柄未释放时编号不会被复用，因此退出的一定是最初观察到的进程
/// </summary>
internal sealed class ObservedProcess : IDisposable
{
    private readonly Process _process;
    private readonly DateTime _created;

    private ObservedProcess(Process process)
    {
        _process = process;
        _ = process.SafeHandle;
        _created = process.StartTime.ToUniversalTime();
    }

    public int Id => _process.Id;

    public bool HasExited => _process.HasExited;

    public static ObservedProcess Attach(int processId) => new(Process.GetProcessById(processId));

    public bool WaitForExit() => _process.WaitForExit(15_000);

    /// <summary>编号、创建时间与退出码，写入测试输出作为证据。其他平台不能读取非子进程的退出码</summary>
    public override string ToString() =>
        $"pid={Id} created={_created:O} exited={HasExited}" +
        (HasExited && OperatingSystem.IsWindows() ? $" exitCode={_process.ExitCode} exitTime={_process.ExitTime.ToUniversalTime():O}" : "");

    public void Dispose() => _process.Dispose();
}
