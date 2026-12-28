using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// 测试程序集的入口点。测试平台直接加载程序集，不经过这里；只有 <see cref="WindowsConsoleInterrupt"/>
/// 以 <c>dotnet Old8Lang.Tests.Integration.dll &lt;标记&gt; ...</c> 启动它时，才作为独立辅助进程运行。
/// 辅助代码随本程序集一起编译，运行时不再编译任何代码。
/// </summary>
internal static class WindowsConsoleInterruptHelper
{
    public const string Marker = "--old8-console-interrupt-helper";

    // 每个失败阶段对应唯一退出码；阶段名同时写入 stderr。
    public const int InvalidStart = 10;
    public const int AttachFailed = 11;
    public const int HandlerFailed = 12;
    public const int SendFailed = 13;
    public const int UnexpectedMembers = 14;
    public const int NotConfirmed = 15;
    public const int OpenEventFailed = 16;
    public const int ReadyFailed = 17;
    public const int NotRequested = 18;

    /// <summary>当前进程是否为辅助进程；模块初始化器早于入口点执行，据此跳过与辅助进程无关的装配。</summary>
    public static bool IsCurrentProcess => Environment.GetCommandLineArgs() is [_, Marker, ..];

    internal static int Main(string[] args)
    {
        // 与测试 SDK 默认生成的空入口点一致。
        if (args is not [Marker, ..]) return 0;

        // 附加到目标控制台之前取得，保证始终写入启动时重定向的管道。
        var log = Console.Error;
        log.WriteLine("stage: started");
        if (args is not [_, var readyName, var sendName, var targetText] || !uint.TryParse(targetText, out var target))
        {
            log.WriteLine("Invalid arguments: expected <ready event> <send event> <target process id>.");
            return InvalidStart;
        }

        if (!OperatingSystem.IsWindows())
        {
            log.WriteLine("Unsupported platform: Windows is required.");
            return InvalidStart;
        }

        return WindowsConsole.Run(readyName, sendName, target, log);
    }

    [SupportedOSPlatform("windows")]
    private static class WindowsConsole
    {
        private const uint CtrlBreakEvent = 1;

        // 只防止测试进程异常消失后遗留辅助进程；正常情况下由测试进程通知发送或清场。
        private static readonly TimeSpan SendRequestTimeout = TimeSpan.FromMinutes(10);

        private delegate bool ControlHandler(uint controlType);

        // 静态引用使本机回调在进程退出前一直有效。
        private static readonly ControlHandler Handler = OnControl;
        private static readonly ManualResetEvent Received = new(false);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeConsole();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(uint processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetConsoleProcessList([Out] uint[] processIds, uint count);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetConsoleCtrlHandler(ControlHandler handler, bool add);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GenerateConsoleCtrlEvent(uint controlType, uint groupId);

        public static int Run(string readyName, string sendName, uint target, TextWriter log)
        {
            log.WriteLine("stage: open events");
            EventWaitHandle ready;
            EventWaitHandle send;
            try
            {
                ready = EventWaitHandle.OpenExisting(readyName);
                send = EventWaitHandle.OpenExisting(sendName);
            }
            catch (Exception exception) when (exception is WaitHandleCannotBeOpenedException or IOException
                                                  or UnauthorizedAccessException or ArgumentException)
            {
                log.WriteLine($"OpenExisting failed: {exception.GetType().Name}, HResult=0x{exception.HResult:X8}");
                return OpenEventFailed;
            }

            using (ready)
            using (send)
            {
                log.WriteLine("stage: signal ready");
                if (!ready.Set()) return Fail(log, ReadyFailed, "SetEvent(ready)");
                log.WriteLine("stage: wait for send request");
                if (!send.WaitOne(SendRequestTimeout))
                {
                    log.WriteLine("No send request was received.");
                    return NotRequested;
                }
            }

            return Send(target, log);
        }

        private static int Send(uint target, TextWriter log)
        {
            log.WriteLine("stage: attach");
            FreeConsole();
            if (!AttachConsole(target)) return Fail(log, AttachFailed, "AttachConsole");
            log.WriteLine("stage: check members");
            if (!HasOnlyTargetAndSelf(target, log)) return UnexpectedMembers;
            log.WriteLine("stage: install handler");
            if (!SetConsoleCtrlHandler(Handler, true)) return Fail(log, HandlerFailed, "SetConsoleCtrlHandler");
            log.WriteLine("stage: recheck members and send");
            if (!HasOnlyTargetAndSelf(target, log)) return UnexpectedMembers;
            if (!GenerateConsoleCtrlEvent(CtrlBreakEvent, 0)) return Fail(log, SendFailed, "GenerateConsoleCtrlEvent");
            log.WriteLine("stage: confirm delivery");
            if (Received.WaitOne(5000)) return 0;
            log.WriteLine("CTRL_BREAK was not delivered to the attached console.");
            return NotConfirmed;
        }

        private static bool HasOnlyTargetAndSelf(uint target, TextWriter log)
        {
            var self = (uint)Environment.ProcessId;
            var members = new uint[16];
            var count = GetConsoleProcessList(members, (uint)members.Length);
            var code = Marshal.GetLastPInvokeError();
            if (count == 2 && ((members[0] == target && members[1] == self) ||
                               (members[0] == self && members[1] == target)))
            {
                return true;
            }

            log.WriteLine($"Unexpected console members: count={count}, Win32={code}, " +
                          $"expected={target},{self}, actual={string.Join(",", members)}");
            return false;
        }

        private static int Fail(TextWriter log, int exitCode, string operation)
        {
            log.WriteLine($"{operation} failed, Win32={Marshal.GetLastPInvokeError()}");
            return exitCode;
        }

        private static bool OnControl(uint controlType)
        {
            if (controlType != CtrlBreakEvent) return false;
            Received.Set();
            return true;
        }
    }
}
