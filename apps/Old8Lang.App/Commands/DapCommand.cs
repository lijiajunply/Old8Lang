using System.Net;
using System.Net.Sockets;
using System.Text;
using Old8Lang.Bytecode.Debugger;
using Old8Lang.ModuleSystem.StandardLibrary;

namespace Old8Lang.App.Commands;

/// <summary>
/// Debug Adapter Protocol (DAP) 服务端命令：默认通过标准输入/输出提供与 VS Code 兼容的 VM 调试协议，
/// 也可用 <c>--listen</c> 以 TCP 方式远程附加。调试期间把 ExecutionOutput.Out/ExecutionOutput.Error 重定向为
/// DAP output 事件，避免普通打印破坏协议帧。
/// </summary>
public sealed class DapCommand : ICommand
{
    public string Name => "--dap";
    public string Description => "以 Debug Adapter Protocol (DAP) 模式启动 VM 调试适配器（stdio 或 --listen TCP）";
    public string Help =>
        "使用: Old8Lang.App --dap [--listen [host:]port] [--program 文件] [--wait-for-attach] [--auth-token 令牌]\n" +
        "  --listen [host:]port  监听 TCP 端口等待编辑器连接（默认仅允许回环地址；绑定非回环地址时必须提供 --auth-token）\n" +
        "  --program 文件        预先指定要调试的脚本，attach 时可省略 launch/attach 的 program 字段\n" +
        "  --wait-for-attach     一次会话结束后继续等待下一个客户端连接，直到进程被终止\n" +
        "  --auth-token 令牌     远程连接必须携带的访问令牌（客户端在 launch/attach 的 authToken 字段提供）";

    public int Execute(string[] args)
    {
        var listen = GetOption(args, "--listen");
        var program = GetOption(args, "--program");
        var authToken = GetOption(args, "--auth-token");
        var waitForAttach = args.Contains("--wait-for-attach", StringComparer.Ordinal);

        if (listen is not null && string.IsNullOrWhiteSpace(listen))
        {
            ExecutionOutput.ErrorWriteLine("[Old8Lang DAP] --listen 需要 [host:]port 参数。");
            return 1;
        }

        return listen is null
            ? RunStdio(program, authToken)
            : RunTcp(listen, program, authToken, waitForAttach);
    }

    private static int RunStdio(string? program, string? authToken)
    {
        using var server = new VmDapServer(
            Console.OpenStandardInput(),
            Console.OpenStandardOutput(),
            StandardLibraryRegistry.DefaultCatalog,
            authToken,
            program);

        return Serve(server, redirectConsole: true);
    }

    private static int RunTcp(string listen, string? program, string? authToken, bool waitForAttach)
    {
        var (address, port) = ParseListen(listen);
        if (port is <= 0 or > 65535)
        {
            ExecutionOutput.ErrorWriteLine($"[Old8Lang DAP] 无效端口: {listen}");
            return 1;
        }

        if (!IPAddress.IsLoopback(address) && string.IsNullOrWhiteSpace(authToken))
        {
            ExecutionOutput.ErrorWriteLine(
                "[Old8Lang DAP] 安全限制：绑定非回环地址时必须使用 --auth-token 指定访问令牌。");
            return 1;
        }

        var listener = new TcpListener(address, port);
        try
        {
            listener.Start();
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            ExecutionOutput.ErrorWriteLine($"[Old8Lang DAP] 无法监听 {listen}: {ex.Message}");
            return 1;
        }

        var endpoint = listener.LocalEndpoint;
        ExecutionOutput.ErrorWriteLine($"[Old8Lang DAP] 等待调试客户端连接: {endpoint}");
        if (waitForAttach)
        {
            ExecutionOutput.ErrorWriteLine("[Old8Lang DAP] --wait-for-attach 已启用：会话结束后继续监听。");
        }

        while (true)
        {
            TcpClient client;
            try
            {
                client = listener.AcceptTcpClient();
            }
            catch (SocketException ex)
            {
                ExecutionOutput.ErrorWriteLine($"[Old8Lang DAP] 接受连接失败: {ex.Message}");
                break;
            }

            using (client)
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                using var server = new VmDapServer(
                    stream,
                    stream,
                    StandardLibraryRegistry.DefaultCatalog,
                    authToken,
                    program);
                Serve(server, redirectConsole: true);
            }

            if (!waitForAttach)
            {
                break;
            }

            ExecutionOutput.ErrorWriteLine($"[Old8Lang DAP] 会话结束，继续等待下一个连接: {endpoint}");
        }

        listener.Stop();
        return 0;
    }

    private static int Serve(VmDapServer server, bool redirectConsole)
    {
        var originalOut = ExecutionOutput.Out;
        var originalErr = ExecutionOutput.Error;

        using var stdoutWriter = new DapOutputTextWriter(text => server.SendOutputEvent("stdout", text));
        using var stderrWriter = new DapOutputTextWriter(text => server.SendOutputEvent("stderr", text));

        if (redirectConsole)
        {
            Console.SetOut(stdoutWriter);
            Console.SetError(stderrWriter);
        }

        try
        {
            server.RunAsync().GetAwaiter().GetResult();
            return 0;
        }
        finally
        {
            if (redirectConsole)
            {
                Console.SetOut(originalOut);
                Console.SetError(originalErr);
            }
        }
    }

    private static (IPAddress Address, int Port) ParseListen(string listen)
    {
        var text = listen.Trim();
        var separator = text.LastIndexOf(':');
        if (separator <= 0)
        {
            return (IPAddress.Loopback, int.TryParse(text, out var portOnly) ? portOnly : 0);
        }

        var host = text[..separator];
        if (!int.TryParse(text[(separator + 1)..], out var port))
        {
            port = 0;
        }

        IPAddress address;
        if (host is "localhost")
        {
            address = IPAddress.Loopback;
        }
        else if (host is "*" or "0.0.0.0")
        {
            address = IPAddress.Any;
        }
        else if (IPAddress.TryParse(host, out var parsedAddress))
        {
            address = parsedAddress;
        }
        else
        {
            address = IPAddress.Loopback;
        }

        return (address, port);
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], name, StringComparison.Ordinal))
            {
                continue;
            }

            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                return args[i + 1];
            }

            return string.Empty;
        }

        return null;
    }

    private sealed class DapOutputTextWriter(Action<string> emit) : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            emit(value.ToString());
        }

        public override void Write(string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                emit(value);
            }
        }

        public override void WriteLine(string? value)
        {
            emit((value ?? string.Empty) + "\n");
        }
    }
}
