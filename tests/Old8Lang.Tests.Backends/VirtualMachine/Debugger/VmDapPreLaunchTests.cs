using System.IO.Pipelines;
using System.Text.Json.Nodes;
using Old8Lang.Hosting;
using Old8Lang.Hosting.Debugging;
using Old8Lang.Modules.Official;

namespace Old8Lang.Tests.Backends.VirtualMachine.Debugger;

/// <summary>DAP 启动前缓冲的断点请求与异常暂停时的 terminate/disconnect 回归。</summary>
public class VmDapPreLaunchTests : IDisposable
{
    private readonly string _tempDir;

    public VmDapPreLaunchTests()
    {
        var hostBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(hostBuilder);
        hostBuilder.UseExternProviders(Old8Lang.Extern.Scripting.ScriptingExterns.Register);
        hostBuilder.Build().InstallAsDefault();
        _tempDir = Path.Combine(Path.GetTempPath(), "old8lang-dap-prelaunch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException)
        {
            // 忽略临时目录清理异常
        }
    }

    [Fact]
    public async Task PreLaunchBreakpointsAndExceptionBreakpoints_AreBufferedAndAppliedAfterLaunch()
    {
        var scriptPath = Path.Combine(_tempDir, "prelaunch.old8");
        File.WriteAllText(scriptPath, "a <- 1\nb <- 2\nthrow \"boom\"\n");

        var c2s = new Pipe();
        var s2c = new Pipe();
        using var server = new DapServer(c2s.Reader.AsStream(), s2c.Writer.AsStream());
        var serverTask = server.RunAsync();
        var client = new VmDapServerTests.DapClientHarness(c2s.Writer.AsStream(), s2c.Reader.AsStream());

        await client.SendRequestAsync("initialize", new JsonObject { ["adapterID"] = "old8lang" });
        await client.WaitForEventAsync("initialized");

        // launch 之前先登记行断点与异常断点，启动后都必须生效。
        var bpBeforeLaunch = await client.SendRequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = scriptPath },
            ["breakpoints"] = new JsonArray { new JsonObject { ["line"] = 2 } }
        });
        Assert.True(bpBeforeLaunch["success"]!.GetValue<bool>());
        var exceptionBeforeLaunch = await client.SendRequestAsync("setExceptionBreakpoints", new JsonObject
        {
            ["filters"] = new JsonArray { "uncaught" }
        });
        Assert.True(exceptionBeforeLaunch["success"]!.GetValue<bool>());

        Assert.True((await client.SendRequestAsync("launch", new JsonObject { ["program"] = scriptPath }))["success"]!.GetValue<bool>());
        await client.SendRequestAsync("configurationDone", new JsonObject());

        var stoppedAtBreakpoint = await client.WaitForEventAsync("stopped");
        Assert.Equal("breakpoint", stoppedAtBreakpoint["body"]!["reason"]!.GetValue<string>());
        var stack = await client.SendRequestAsync("stackTrace", new JsonObject { ["threadId"] = 1 });
        Assert.Equal(2, stack["body"]!["stackFrames"]!.AsArray()[0]!["line"]!.GetValue<int>());

        await client.SendRequestAsync("continue", new JsonObject { ["threadId"] = 1 });
        var stoppedAtException = await client.WaitForEventAsync("stopped");
        Assert.Equal("exception", stoppedAtException["body"]!["reason"]!.GetValue<string>());

        await client.SendRequestAsync("disconnect", new JsonObject());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ExceptionPause_TerminateThenDisconnect_CompletesCleanly()
    {
        var scriptPath = Path.Combine(_tempDir, "terminate_on_exception.old8");
        File.WriteAllText(scriptPath, "throw \"fatal\"\n");

        var c2s = new Pipe();
        var s2c = new Pipe();
        using var server = new DapServer(c2s.Reader.AsStream(), s2c.Writer.AsStream());
        var serverTask = server.RunAsync();
        var client = new VmDapServerTests.DapClientHarness(c2s.Writer.AsStream(), s2c.Reader.AsStream());

        await client.SendRequestAsync("initialize", new JsonObject { ["adapterID"] = "old8lang" });
        await client.WaitForEventAsync("initialized");
        await client.SendRequestAsync("launch", new JsonObject { ["program"] = scriptPath });
        await client.SendRequestAsync("setExceptionBreakpoints", new JsonObject
        {
            ["filters"] = new JsonArray { "uncaught" }
        });
        await client.SendRequestAsync("configurationDone", new JsonObject());
        var paused = await client.WaitForEventAsync("stopped");
        Assert.Equal("exception", paused["body"]!["reason"]!.GetValue<string>());

        var terminate = await client.SendRequestAsync("terminate", new JsonObject());
        Assert.True(terminate["success"]!.GetValue<bool>());
        var disconnect = await client.SendRequestAsync("disconnect", new JsonObject());
        Assert.True(disconnect["success"]!.GetValue<bool>());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ExceptionPause_DisconnectDirectly_CompletesCleanly()
    {
        var scriptPath = Path.Combine(_tempDir, "disconnect_on_exception.old8");
        File.WriteAllText(scriptPath, "throw \"fatal\"\n");

        var c2s = new Pipe();
        var s2c = new Pipe();
        using var server = new DapServer(c2s.Reader.AsStream(), s2c.Writer.AsStream());
        var serverTask = server.RunAsync();
        var client = new VmDapServerTests.DapClientHarness(c2s.Writer.AsStream(), s2c.Reader.AsStream());

        await client.SendRequestAsync("initialize", new JsonObject { ["adapterID"] = "old8lang" });
        await client.WaitForEventAsync("initialized");
        await client.SendRequestAsync("launch", new JsonObject { ["program"] = scriptPath });
        await client.SendRequestAsync("setExceptionBreakpoints", new JsonObject
        {
            ["filters"] = new JsonArray { "uncaught" }
        });
        await client.SendRequestAsync("configurationDone", new JsonObject());
        var paused = await client.WaitForEventAsync("stopped");
        Assert.Equal("exception", paused["body"]!["reason"]!.GetValue<string>());

        var disconnect = await client.SendRequestAsync("disconnect", new JsonObject());
        Assert.True(disconnect["success"]!.GetValue<bool>());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

}
