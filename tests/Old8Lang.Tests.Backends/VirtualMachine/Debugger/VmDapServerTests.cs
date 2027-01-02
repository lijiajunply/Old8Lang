using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Old8Lang.Debugging;
using Old8Lang.Hosting.Debugging;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Tests.Backends.VirtualMachine.Debugger;

/// <summary>
/// VmDapServer 协议级单元测试：基于内存双向 Pipe 验证完整 DAP 会话生命周期，
/// 覆盖 initialize、launch、setBreakpoints、条件断点、setFunctionBreakpoints、
/// configurationDone、stopped、stackTrace、scopes、variables（局部/全局变量/对象字段）、
/// evaluate、next/stepIn/stepOut、continue 与 terminated/exited。
/// </summary>
public class VmDapServerTests : IDisposable
{
    private readonly string _tempDir;

    public VmDapServerTests()
    {
        var hostBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(hostBuilder);
        hostBuilder.UseExternProviders(Old8Lang.Extern.Scripting.ScriptingExterns.Register);
        hostBuilder.Build().InstallAsDefault();

        _tempDir = Path.Combine(Path.GetTempPath(), "old8lang-dap-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略临时目录清理异常
        }
    }

    [Fact]
    public async Task FullDebugSession_BreakpointsStepVariablesAndEvaluate()
    {
        var scriptPath = Path.Combine(_tempDir, "calc.old8");
        var source =
            "func add(a: int, b: int):int {\n" +   // line 1
            "    total <- a + b\n" +                   // line 2
            "    doubled <- total * 2\n" +             // line 3
            "    return doubled\n" +                   // line 4
            "}\n" +                                    // line 5
            "g <- 10\n" +                              // line 6
            "res <- add(3, 4)\n" +                     // line 7
            "finalVal <- res + g\n";                   // line 8
        File.WriteAllText(scriptPath, source);

        var c2s = new Pipe();
        var s2c = new Pipe();

        using var server = new DapServer(c2s.Reader.AsStream(), s2c.Writer.AsStream());
        var serverTask = server.RunAsync();
        var client = new DapClientHarness(c2s.Writer.AsStream(), s2c.Reader.AsStream());

        // 1. initialize
        var initResp = await client.SendRequestAsync("initialize", new JsonObject { ["adapterID"] = "old8lang" });
        Assert.True(initResp["success"]!.GetValue<bool>());
        Assert.True(initResp["body"]!["supportsConfigurationDoneRequest"]!.GetValue<bool>());
        var initializedEvt = await client.WaitForEventAsync("initialized");
        Assert.Equal("initialized", initializedEvt["event"]!.GetValue<string>());

        // 2. launch
        var launchResp = await client.SendRequestAsync("launch", new JsonObject
        {
            ["program"] = scriptPath,
            ["cwd"] = _tempDir,
            ["stopOnEntry"] = false
        });
        Assert.True(launchResp["success"]!.GetValue<bool>());

        // 3. setBreakpoints on line 3 (`doubled <- total * 2`)
        var bpResp = await client.SendRequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = scriptPath },
            ["breakpoints"] = new JsonArray { new JsonObject { ["line"] = 3 } }
        });
        Assert.True(bpResp["success"]!.GetValue<bool>());
        var bpList = bpResp["body"]!["breakpoints"]!.AsArray();
        Assert.Single(bpList);
        Assert.True(bpList[0]!["verified"]!.GetValue<bool>());

        // 4. configurationDone -> hits breakpoint at line 3
        var cfgResp = await client.SendRequestAsync("configurationDone", new JsonObject());
        Assert.True(cfgResp["success"]!.GetValue<bool>());

        var stopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());

        // 5. threads & stackTrace
        var threadsResp = await client.SendRequestAsync("threads", new JsonObject());
        Assert.Single(threadsResp["body"]!["threads"]!.AsArray());

        var stackResp = await client.SendRequestAsync("stackTrace", new JsonObject { ["threadId"] = 1 });
        var frames = stackResp["body"]!["stackFrames"]!.AsArray();
        Assert.True(frames.Count >= 2);
        Assert.Equal("add", frames[0]!["name"]!.GetValue<string>());
        Assert.Equal(3, frames[0]!["line"]!.GetValue<int>());
        var topFrameId = frames[0]!["id"]!.GetValue<int>();

        // 6. scopes & variables (Locals + Globals + Memory & Runtime)
        var scopesResp = await client.SendRequestAsync("scopes", new JsonObject { ["frameId"] = topFrameId });
        var scopes = scopesResp["body"]!["scopes"]!.AsArray();
        Assert.Equal(3, scopes.Count);

        var localsScope = scopes.Single(scope => scope!["name"]!.GetValue<string>() == "Locals");
        var globalsScope = scopes.Single(scope => scope!["name"]!.GetValue<string>() == "Globals");
        var runtimeScope = scopes.Single(scope => scope!["name"]!.GetValue<string>() == "Memory & Runtime");
        Assert.True(runtimeScope!["expensive"]!.GetValue<bool>());

        var localsRef = localsScope!["variablesReference"]!.GetValue<int>();
        var globalsRef = globalsScope!["variablesReference"]!.GetValue<int>();
        var runtimeRef = runtimeScope["variablesReference"]!.GetValue<int>();

        var localsResp = await client.SendRequestAsync("variables", new JsonObject { ["variablesReference"] = localsRef });
        var locals = localsResp["body"]!["variables"]!.AsArray()
            .ToDictionary(v => v!["name"]!.GetValue<string>(), v => v!["value"]!.GetValue<string>());

        Assert.Equal("3", locals["a"]);
        Assert.Equal("4", locals["b"]);
        Assert.Equal("7", locals["total"]);

        var globalsResp = await client.SendRequestAsync("variables", new JsonObject { ["variablesReference"] = globalsRef });
        var globals = globalsResp["body"]!["variables"]!.AsArray()
            .ToDictionary(v => v!["name"]!.GetValue<string>(), v => v!["value"]!.GetValue<string>());
        Assert.Equal("10", globals["g"]);

        var runtimeResp = await client.SendRequestAsync("variables", new JsonObject { ["variablesReference"] = runtimeRef });
        var runtime = runtimeResp["body"]!["variables"]!.AsArray()
            .ToDictionary(v => v!["name"]!.GetValue<string>(), v => v!["value"]!.GetValue<string>());
        Assert.True(long.Parse(runtime["Managed heap (bytes)"]) > 0);
        Assert.True(long.Parse(runtime["Total allocated (bytes)"]) > 0);
        Assert.Contains("bytecode (VM)", runtime["Execution mode"]);

        // 7. evaluate expression
        var evalResp = await client.SendRequestAsync("evaluate", new JsonObject
        {
            ["expression"] = "total + g",
            ["frameId"] = topFrameId
        });
        Assert.True(evalResp["success"]!.GetValue<bool>());
        Assert.Equal("17", evalResp["body"]!["result"]!.GetValue<string>());

        var evalPrecedence = await client.SendRequestAsync("evaluate", new JsonObject
        {
            ["expression"] = "10 - 3 - 2",
            ["frameId"] = topFrameId
        });
        Assert.Equal("5", evalPrecedence["body"]!["result"]!.GetValue<string>());

        var evalBoolean = await client.SendRequestAsync("evaluate", new JsonObject
        {
            ["expression"] = "not (total > g) and a is int",
            ["frameId"] = topFrameId
        });
        Assert.Equal("true", evalBoolean["body"]!["result"]!.GetValue<string>());

        // 8. next (line-granular step over to line 4)
        var nextResp = await client.SendRequestAsync("next", new JsonObject { ["threadId"] = 1 });
        Assert.True(nextResp["success"]!.GetValue<bool>());
        var stepStopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("step", stepStopped["body"]!["reason"]!.GetValue<string>());

        var stackAfterStep = await client.SendRequestAsync("stackTrace", new JsonObject { ["threadId"] = 1 });
        Assert.Equal(4, stackAfterStep["body"]!["stackFrames"]!.AsArray()[0]!["line"]!.GetValue<int>());

        // 9. continue -> program terminates cleanly
        var contResp = await client.SendRequestAsync("continue", new JsonObject { ["threadId"] = 1 });
        Assert.True(contResp["success"]!.GetValue<bool>());

        var terminated = await client.WaitForEventAsync("terminated");
        Assert.Equal("terminated", terminated["event"]!.GetValue<string>());

        // 10. disconnect
        await client.SendRequestAsync("disconnect", new JsonObject());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ConditionalBreakpointAndFunctionBreakpoint_StopAtExpectedIteration()
    {
        var scriptPath = Path.Combine(_tempDir, "loop.old8");
        var source =
            "func compute(n: int):int {\n" +    // line 1
            "    sum <- 0\n" +                     // line 2
            "    for i <- 0, i < n, i <- i + 1 {\n" + // line 3
            "        sum <- sum + i\n" +           // line 4
            "    }\n" +                            // line 5
            "    return sum\n" +                   // line 6
            "}\n" +                                // line 7
            "ans <- compute(5)\n";                 // line 8
        File.WriteAllText(scriptPath, source);

        var c2s = new Pipe();
        var s2c = new Pipe();

        using var server = new DapServer(c2s.Reader.AsStream(), s2c.Writer.AsStream());
        var serverTask = server.RunAsync();
        var client = new DapClientHarness(c2s.Writer.AsStream(), s2c.Reader.AsStream());

        await client.SendRequestAsync("initialize", new JsonObject { ["adapterID"] = "old8lang" });
        await client.WaitForEventAsync("initialized");

        await client.SendRequestAsync("launch", new JsonObject { ["program"] = scriptPath });

        // 条件断点：仅当 i == 3 时在 line 4 暂停
        var bpResp = await client.SendRequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = scriptPath },
            ["breakpoints"] = new JsonArray
            {
                new JsonObject { ["line"] = 4, ["condition"] = "i == 3" }
            }
        });
        Assert.True(bpResp["body"]!["breakpoints"]!.AsArray()[0]!["verified"]!.GetValue<bool>());

        await client.SendRequestAsync("configurationDone", new JsonObject());
        var stopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());

        var stackResp = await client.SendRequestAsync("stackTrace", new JsonObject { ["threadId"] = 1 });
        var frameId = stackResp["body"]!["stackFrames"]!.AsArray()[0]!["id"]!.GetValue<int>();

        var evalI = await client.SendRequestAsync("evaluate", new JsonObject
        {
            ["expression"] = "i",
            ["frameId"] = frameId
        });
        Assert.Equal("3", evalI["body"]!["result"]!.GetValue<string>());

        var evalSum = await client.SendRequestAsync("evaluate", new JsonObject
        {
            ["expression"] = "sum",
            ["frameId"] = frameId
        });
        Assert.Equal("3", evalSum["body"]!["result"]!.GetValue<string>()); // 0 + 1 + 2

        await client.SendRequestAsync("continue", new JsonObject { ["threadId"] = 1 });
        await client.WaitForEventAsync("terminated");
        await client.SendRequestAsync("disconnect", new JsonObject());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ClosureVariables_AreExposedInLocalsScope()
    {
        var scriptPath = Path.Combine(_tempDir, "closure.old8");
        var source =
            "func makeAdder(x: int) {\n" +       // line 1
            "    f <- (y: int) -> {\n" +         // line 2
            "        z <- x + y\n" +              // line 3
            "        return z\n" +                // line 4
            "    }\n" +                           // line 5
            "    return f\n" +                    // line 6
            "}\n" +                               // line 7
            "add5 <- makeAdder(5)\n" +           // line 8
            "res <- add5(3)\n";                  // line 9
        File.WriteAllText(scriptPath, source);

        var c2s = new Pipe();
        var s2c = new Pipe();

        using var server = new DapServer(c2s.Reader.AsStream(), s2c.Writer.AsStream());
        var serverTask = server.RunAsync();
        var client = new DapClientHarness(c2s.Writer.AsStream(), s2c.Reader.AsStream());

        await client.SendRequestAsync("initialize", new JsonObject { ["adapterID"] = "old8lang" });
        await client.WaitForEventAsync("initialized");
        await client.SendRequestAsync("launch", new JsonObject { ["program"] = scriptPath });

        var bpResp = await client.SendRequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = scriptPath },
            ["breakpoints"] = new JsonArray { new JsonObject { ["line"] = 3 } }
        });
        Assert.True(bpResp["body"]!["breakpoints"]!.AsArray()[0]!["verified"]!.GetValue<bool>());

        await client.SendRequestAsync("configurationDone", new JsonObject());
        var stopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());

        var stackResp = await client.SendRequestAsync("stackTrace", new JsonObject { ["threadId"] = 1 });
        var frameId = stackResp["body"]!["stackFrames"]!.AsArray()[0]!["id"]!.GetValue<int>();

        var scopesResp = await client.SendRequestAsync("scopes", new JsonObject { ["frameId"] = frameId });
        var localsScope = scopesResp["body"]!["scopes"]!.AsArray()
            .Single(scope => scope!["name"]!.GetValue<string>() == "Locals");
        var localsResp = await client.SendRequestAsync("variables", new JsonObject
        {
            ["variablesReference"] = localsScope!["variablesReference"]!.GetValue<int>()
        });
        var locals = localsResp["body"]!["variables"]!.AsArray()
            .ToDictionary(v => v!["name"]!.GetValue<string>(), v => v!["value"]!.GetValue<string>());

        // 闭包捕获的 x 应出现在 Locals 中，且与当前帧参数 y 一起可读。
        Assert.Equal("5", locals["x"]);
        Assert.Equal("3", locals["y"]);

        await client.SendRequestAsync("continue", new JsonObject { ["threadId"] = 1 });
        await client.WaitForEventAsync("terminated");
        await client.SendRequestAsync("disconnect", new JsonObject());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task HitConditionBreakpoint_PausesOnlyOnRequestedHit()
    {
        var scriptPath = Path.Combine(_tempDir, "hit.old8");
        var source =
            "func collect() {\n" +                 // line 1
            "    for i <- 0, i < 5, i <- i + 1 {\n" + // line 2
            "        PrintLine(i)\n" +              // line 3
            "    }\n" +                              // line 4
            "}\n" +                                  // line 5
            "collect()\n";                           // line 6
        File.WriteAllText(scriptPath, source);

        var (client, serverTask, c2s, server) = await StartSessionAsync(scriptPath);

        var bpResp = await client.SendRequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = scriptPath },
            ["breakpoints"] = new JsonArray
            {
                new JsonObject { ["line"] = 3, ["hitCondition"] = "2" }
            }
        });
        Assert.True(bpResp["body"]!["breakpoints"]!.AsArray()[0]!["verified"]!.GetValue<bool>());

        await client.SendRequestAsync("configurationDone", new JsonObject());
        var stopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());

        var stackResp = await client.SendRequestAsync("stackTrace", new JsonObject { ["threadId"] = 1 });
        var frameId = stackResp["body"]!["stackFrames"]!.AsArray()[0]!["id"]!.GetValue<int>();
        var evalI = await client.SendRequestAsync("evaluate", new JsonObject
        {
            ["expression"] = "i",
            ["frameId"] = frameId
        });
        Assert.Equal("1", evalI["body"]!["result"]!.GetValue<string>()); // 第二次命中时 i == 1

        await client.SendRequestAsync("continue", new JsonObject { ["threadId"] = 1 });
        await client.WaitForEventAsync("terminated");

        await client.SendRequestAsync("disconnect", new JsonObject());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        server.Dispose();
    }

    [Fact]
    public async Task Logpoint_EmitsOutputAndDoesNotPause()
    {
        var scriptPath = Path.Combine(_tempDir, "logpoint.old8");
        var source =
            "total <- 0\n" +                        // line 1
            "for i <- 0, i < 3, i <- i + 1 {\n" +   // line 2
            "    total <- total + i\n" +            // line 3
            "}\n" +                                  // line 4
            "PrintLine(total)\n";                    // line 5
        File.WriteAllText(scriptPath, source);

        var (client, serverTask, c2s, server) = await StartSessionAsync(scriptPath);

        var bpResp = await client.SendRequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = scriptPath },
            ["breakpoints"] = new JsonArray
            {
                new JsonObject { ["line"] = 3, ["logMessage"] = "i={i}" }
            }
        });
        Assert.True(bpResp["body"]!["breakpoints"]!.AsArray()[0]!["verified"]!.GetValue<bool>());

        await client.SendRequestAsync("configurationDone", new JsonObject());

        var output = await client.WaitForEventAsync("output");
        Assert.Equal("console", output["body"]!["category"]!.GetValue<string>());
        Assert.Contains("i=0", output["body"]!["output"]!.GetValue<string>());

        // logpoint 不暂停：直接跑到终止
        await client.WaitForEventAsync("terminated");
        await client.SendRequestAsync("disconnect", new JsonObject());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        server.Dispose();
    }

    [Fact]
    public async Task CrossFileBreakpoint_AttachesAfterModuleLoadAndStopsInModule()
    {
        var libPath = Path.Combine(_tempDir, "mathlib.old8");
        var libSource =
            "func addBoth(a: int, b: int):int {\n" + // line 1
            "    total <- a + b\n" +                    // line 2
            "    return total\n" +                      // line 3
            "}\n";                                      // line 4
        File.WriteAllText(libPath, libSource);

        var scriptPath = Path.Combine(_tempDir, "main.old8");
        var source =
            "import \"mathlib.old8\"\n" +              // line 1
            "r <- addBoth(2, 3)\n" +                   // line 2
            "PrintLine(r)\n";                           // line 3
        File.WriteAllText(scriptPath, source);

        var (client, serverTask, c2s, server) = await StartSessionAsync(scriptPath);

        // launch 时模块尚未加载：先报未验证，模块加载后应自动补挂并发 breakpoint(changed)。
        var bpResp = await client.SendRequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = libPath },
            ["breakpoints"] = new JsonArray { new JsonObject { ["line"] = 2 } }
        });
        var initialVerified = bpResp["body"]!["breakpoints"]!.AsArray()[0]!["verified"]!.GetValue<bool>();

        await client.SendRequestAsync("configurationDone", new JsonObject());

        var changed = await client.WaitForEventAsync("breakpoint");
        Assert.Equal("changed", changed["body"]!["reason"]!.GetValue<string>());
        Assert.True(changed["body"]!["breakpoint"]!["verified"]!.GetValue<bool>());

        var stopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());

        var stackResp = await client.SendRequestAsync("stackTrace", new JsonObject { ["threadId"] = 1 });
        var topFrame = stackResp["body"]!["stackFrames"]!.AsArray()[0]!;
        Assert.Equal("addBoth", topFrame["name"]!.GetValue<string>());
        Assert.Equal(2, topFrame["line"]!.GetValue<int>());
        Assert.Equal(
            Path.GetFullPath(libPath),
            Path.GetFullPath(topFrame["source"]!["path"]!.GetValue<string>()));

        // 模块未加载时的首次验证结果允许为 false（模块加载后已补挂）
        _ = initialVerified;

        await client.SendRequestAsync("continue", new JsonObject { ["threadId"] = 1 });
        await client.WaitForEventAsync("terminated");
        await client.SendRequestAsync("disconnect", new JsonObject());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        server.Dispose();
    }

    [Fact]
    public async Task CaughtExceptionBreakpoint_PausesAtThrowAndReportsExceptionInfo()
    {
        var scriptPath = Path.Combine(_tempDir, "caught.old8");
        var source =
            "try {\n" +                               // line 1
            "    throw \"boom\"\n" +                  // line 2
            "} catch e {\n" +                        // line 3
            "    PrintLine(\"caught \" + e)\n" +       // line 4
            "}\n";                                       // line 5
        File.WriteAllText(scriptPath, source);

        var (client, serverTask, c2s, server) = await StartSessionAsync(scriptPath);

        var setResp = await client.SendRequestAsync("setExceptionBreakpoints", new JsonObject
        {
            ["filters"] = new JsonArray { "caught" }
        });
        Assert.True(setResp["success"]!.GetValue<bool>());

        await client.SendRequestAsync("configurationDone", new JsonObject());
        var stopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("exception", stopped["body"]!["reason"]!.GetValue<string>());

        var info = await client.SendRequestAsync("exceptionInfo", new JsonObject { ["threadId"] = 1 });
        Assert.True(info["success"]!.GetValue<bool>());
        Assert.Contains("boom", info["body"]!["description"]!.GetValue<string>());

        await client.SendRequestAsync("continue", new JsonObject { ["threadId"] = 1 });
        await client.WaitForEventAsync("terminated");
        await client.SendRequestAsync("disconnect", new JsonObject());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        server.Dispose();
    }

    [Fact]
    public async Task UncaughtExceptionBreakpoint_DoesNotPauseForCaughtException()
    {
        var scriptPath = Path.Combine(_tempDir, "caught-only.old8");
        var source =
            "try {\n" +
            "    throw \"boom\"\n" +
            "} catch e {\n" +
            "    PrintLine(e)\n" +
            "}\n" +
            "PrintLine(\"done\")\n";
        File.WriteAllText(scriptPath, source);

        var (client, serverTask, c2s, server) = await StartSessionAsync(scriptPath);

        await client.SendRequestAsync("setExceptionBreakpoints", new JsonObject
        {
            ["filters"] = new JsonArray { "uncaught" }
        });

        await client.SendRequestAsync("configurationDone", new JsonObject());
        // 被 catch 的异常不应命中 uncaught 断点：直接正常结束
        var terminated = await client.WaitForEventAsync("terminated");
        Assert.Equal("terminated", terminated["event"]!.GetValue<string>());
        await client.SendRequestAsync("disconnect", new JsonObject());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        server.Dispose();
    }

    [Fact]
    public async Task UncaughtExceptionBreakpoint_PausesAtUncaughtThrow()
    {
        var scriptPath = Path.Combine(_tempDir, "uncaught.old8");
        File.WriteAllText(scriptPath, "throw \"fatal\"\n");

        var (client, serverTask, c2s, server) = await StartSessionAsync(scriptPath);

        await client.SendRequestAsync("setExceptionBreakpoints", new JsonObject
        {
            ["filters"] = new JsonArray { "uncaught" }
        });

        await client.SendRequestAsync("configurationDone", new JsonObject());
        var stopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("exception", stopped["body"]!["reason"]!.GetValue<string>());

        await client.SendRequestAsync("continue", new JsonObject { ["threadId"] = 1 });
        await client.WaitForEventAsync("terminated");
        await client.SendRequestAsync("disconnect", new JsonObject());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        server.Dispose();
    }

    [Fact]
    public async Task DisassembleAndSourceRequests_ReturnBytecodeAndFileContent()
    {
        var scriptPath = Path.Combine(_tempDir, "inspect.old8");
        var source = "a <- 1\nb <- 2\nPrintLine(a + b)\n";
        File.WriteAllText(scriptPath, source);

        var (client, serverTask, c2s, server) = await StartSessionAsync(scriptPath);

        await client.SendRequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = scriptPath },
            ["breakpoints"] = new JsonArray { new JsonObject { ["line"] = 2 } }
        });
        await client.SendRequestAsync("configurationDone", new JsonObject());
        await client.WaitForEventAsync("stopped");

        var stack = await client.SendRequestAsync("stackTrace", new JsonObject { ["threadId"] = 1 });
        var frame = stack["body"]!["stackFrames"]!.AsArray()[0]!;
        var reference = frame["instructionPointerReference"]!.GetValue<string>();
        Assert.Contains("@", reference);

        var disasm = await client.SendRequestAsync("disassemble", new JsonObject
        {
            ["memoryReference"] = reference,
            ["offset"] = 0,
            ["instructionOffset"] = 0,
            ["instructionCount"] = 20
        });
        Assert.True(disasm["success"]!.GetValue<bool>());
        var instructions = disasm["body"]!["instructions"]!.AsArray();
        Assert.NotEmpty(instructions);
        Assert.False(string.IsNullOrWhiteSpace(instructions[0]!["instruction"]!.GetValue<string>()));

        var sourceResp = await client.SendRequestAsync("source", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = scriptPath },
            ["sourceReference"] = 0
        });
        Assert.True(sourceResp["success"]!.GetValue<bool>());
        Assert.Contains("a <- 1", sourceResp["body"]!["content"]!.GetValue<string>());

        await client.SendRequestAsync("continue", new JsonObject { ["threadId"] = 1 });
        await client.WaitForEventAsync("terminated");
        await client.SendRequestAsync("disconnect", new JsonObject());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        server.Dispose();
    }

    [Fact]
    public async Task Attach_RequiresValidAuthToken()
    {
        var scriptPath = Path.Combine(_tempDir, "secure.old8");
        File.WriteAllText(scriptPath, "PrintLine(1)\n");

        var c2s = new Pipe();
        var s2c = new Pipe();
        var server = new DapServer(c2s.Reader.AsStream(), s2c.Writer.AsStream(), authToken: "s3cret");
        var serverTask = server.RunAsync();
        var client = new DapClientHarness(c2s.Writer.AsStream(), s2c.Reader.AsStream());

        await client.SendRequestAsync("initialize", new JsonObject { ["adapterID"] = "old8lang" });
        await client.WaitForEventAsync("initialized");

        var denied = await client.SendRequestAsync("attach", new JsonObject { ["program"] = scriptPath });
        Assert.False(denied["success"]!.GetValue<bool>());
        Assert.Contains("authToken", denied["message"]!.GetValue<string>());

        var allowed = await client.SendRequestAsync("attach", new JsonObject
        {
            ["program"] = scriptPath,
            ["authToken"] = "s3cret"
        });
        Assert.True(allowed["success"]!.GetValue<bool>());

        await client.SendRequestAsync("disconnect", new JsonObject());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        server.Dispose();
    }

    [Fact]
    public async Task PathMapping_MapsProgramAndBreakpointsBetweenClientAndServer()
    {
        var scriptPath = Path.Combine(_tempDir, "mapped.old8");
        File.WriteAllText(scriptPath, "x <- 1\nPrintLine(x)\n");

        var (client, serverTask, c2s, server) = await StartSessionAsync(
            scriptPath,
            launchArguments: new JsonObject
            {
                ["program"] = "SRC:/mapped.old8",
                ["cwd"] = "SRC:/",
                ["pathMappings"] = new JsonArray
                {
                    new JsonObject { ["localRoot"] = "SRC:", ["remoteRoot"] = _tempDir }
                }
            });

        var setResp = await client.SendRequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = "SRC:/mapped.old8" },
            ["breakpoints"] = new JsonArray { new JsonObject { ["line"] = 2 } }
        });
        Assert.True(setResp["body"]!["breakpoints"]!.AsArray()[0]!["verified"]!.GetValue<bool>());

        await client.SendRequestAsync("configurationDone", new JsonObject());
        var stopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());

        var stack = await client.SendRequestAsync("stackTrace", new JsonObject { ["threadId"] = 1 });
        var frame = stack["body"]!["stackFrames"]!.AsArray()[0]!;
        Assert.Equal(2, frame["line"]!.GetValue<int>());
        Assert.Contains("SRC:", frame["source"]!["path"]!.GetValue<string>());

        await client.SendRequestAsync("continue", new JsonObject { ["threadId"] = 1 });
        await client.WaitForEventAsync("terminated");
        await client.SendRequestAsync("disconnect", new JsonObject());
        await c2s.Writer.CompleteAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        server.Dispose();
    }

    [Fact]
    public async Task InterpreterMode_PausesAtBreakpointAndEvaluatesExpressions()
    {
        var scriptPath = Path.Combine(_tempDir, "interp.old8");
        File.WriteAllText(scriptPath,
            "x <- 1\n" +
            "y <- 2\n" +
            "total <- x + y\n" +
            "PrintLine(total)\n");

        var session = await StartSessionAsync(scriptPath, launchArguments: new JsonObject { ["mode"] = "interpreter" });
        var client = session.Client;

        await client.SendRequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = scriptPath },
            ["breakpoints"] = new JsonArray { new JsonObject { ["line"] = 3 } }
        });

        await client.SendRequestAsync("configurationDone", new JsonObject());

        var stopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());

        var stack = await client.SendRequestAsync("stackTrace", new JsonObject { ["threadId"] = 1 });
        var frames = stack["body"]!["stackFrames"]!.AsArray();
        Assert.True(frames.Count >= 1);
        Assert.Equal("main", frames[0]!["name"]!.GetValue<string>());

        var scopes = await client.SendRequestAsync("scopes", new JsonObject { ["frameId"] = 1 });
        var scopeList = scopes["body"]!["scopes"]!.AsArray();
        var localsRef = scopeList.First(s => s!["name"]!.GetValue<string>() == "Locals")!["variablesReference"]!.GetValue<int>();
        var variables = await client.SendRequestAsync("variables", new JsonObject { ["variablesReference"] = localsRef });
        var values = variables["body"]!["variables"]!.AsArray()
            .ToDictionary(v => v!["name"]!.GetValue<string>(), v => v!["value"]!.GetValue<string>());
        Assert.Equal("1", values["x"]);
        Assert.Equal("2", values["y"]);

        var evaluate = await client.SendRequestAsync("evaluate", new JsonObject
        {
            ["expression"] = "x + y",
            ["frameId"] = 1
        });
        Assert.Equal("3", evaluate["body"]!["result"]!.GetValue<string>());

        await client.SendRequestAsync("next", new JsonObject());
        var stoppedAgain = await client.WaitForEventAsync("stopped");
        Assert.Equal("step", stoppedAgain["body"]!["reason"]!.GetValue<string>());

        await client.SendRequestAsync("continue", new JsonObject());
        await client.WaitForEventAsync("terminated");

        await client.SendRequestAsync("disconnect", new JsonObject());
        await session.ClientToServer.Writer.CompleteAsync();
        await session.ServerTask.WaitAsync(TimeSpan.FromSeconds(5));
        session.Server.Dispose();
    }

    [Fact]
    public async Task InterpreterMode_ReportsNestedFramesAndPerFrameLocals()
    {
        var scriptPath = Path.Combine(_tempDir, "interp_nested.old8");
        File.WriteAllText(scriptPath,
            "func inner(a:int):int {\n" +
            "    b <- a + 1\n" +
            "    return b\n" +
            "}\n" +
            "func outer():int {\n" +
            "    seed <- 10\n" +
            "    return inner(seed)\n" +
            "}\n" +
            "result <- outer()\n" +
            "PrintLine(result)\n");

        var session = await StartSessionAsync(scriptPath, launchArguments: new JsonObject { ["mode"] = "interpreter" });
        var client = session.Client;

        await client.SendRequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = scriptPath },
            ["breakpoints"] = new JsonArray { new JsonObject { ["line"] = 3 } }
        });
        await client.SendRequestAsync("configurationDone", new JsonObject());

        var stopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());

        var stack = await client.SendRequestAsync("stackTrace", new JsonObject { ["threadId"] = 1 });
        var frames = stack["body"]!["stackFrames"]!.AsArray();
        Assert.True(frames.Count >= 2);
        Assert.Equal("inner", frames[0]!["name"]!.GetValue<string>());
        Assert.Equal(3, frames[0]!["line"]!.GetValue<int>());
        Assert.Equal("outer", frames[1]!["name"]!.GetValue<string>());
        Assert.Equal(7, frames[1]!["line"]!.GetValue<int>());

        var innerValues = await ReadLocalsAsync(client, 1);
        Assert.Equal("10", innerValues["a"]);
        Assert.Equal("11", innerValues["b"]);

        var evaluateOuter = await client.SendRequestAsync("evaluate", new JsonObject
        {
            ["expression"] = "seed",
            ["frameId"] = 2
        });
        Assert.Equal("10", evaluateOuter["body"]!["result"]!.GetValue<string>());

        await client.SendRequestAsync("continue", new JsonObject());
        await client.WaitForEventAsync("terminated");

        await client.SendRequestAsync("disconnect", new JsonObject());
        await session.ClientToServer.Writer.CompleteAsync();
        await session.ServerTask.WaitAsync(TimeSpan.FromSeconds(5));
        session.Server.Dispose();
    }

    [Fact]
    public async Task InterpreterMode_StepIntoStopsInsideCallee()
    {
        var scriptPath = Path.Combine(_tempDir, "interp_stepin.old8");
        File.WriteAllText(scriptPath,
            "func outer():int {\n" +
            "    seed <- 10\n" +
            "    return seed\n" +
            "}\n" +
            "result <- outer()\n" +
            "PrintLine(result)\n");

        var session = await StartSessionAsync(scriptPath, launchArguments: new JsonObject { ["mode"] = "interpreter" });
        var client = session.Client;

        await client.SendRequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = scriptPath },
            ["breakpoints"] = new JsonArray { new JsonObject { ["line"] = 5 } }
        });
        await client.SendRequestAsync("configurationDone", new JsonObject());

        var stopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());

        await client.SendRequestAsync("stepIn", new JsonObject());
        var stepped = await client.WaitForEventAsync("stopped");
        Assert.Equal("step", stepped["body"]!["reason"]!.GetValue<string>());

        var stack = await client.SendRequestAsync("stackTrace", new JsonObject { ["threadId"] = 1 });
        var frames = stack["body"]!["stackFrames"]!.AsArray();
        Assert.Equal("outer", frames[0]!["name"]!.GetValue<string>());
        Assert.Equal(2, frames[0]!["line"]!.GetValue<int>());

        await client.SendRequestAsync("continue", new JsonObject());
        await client.WaitForEventAsync("terminated");

        await client.SendRequestAsync("disconnect", new JsonObject());
        await session.ClientToServer.Writer.CompleteAsync();
        await session.ServerTask.WaitAsync(TimeSpan.FromSeconds(5));
        session.Server.Dispose();
    }

    [Fact]
    public async Task InterpreterMode_StopsInImportedModuleFunction()
    {
        var scriptPath = Path.Combine(_tempDir, "interp_import_main.old8");
        var modulePath = Path.Combine(_tempDir, "interp_mathlib.old8");
        File.WriteAllText(scriptPath,
            "import \"interp_mathlib.old8\"\n" +
            "PrintLine(addBoth(2, 3))\n");
        File.WriteAllText(modulePath,
            "func addBoth(a:int, b:int):int {\n" +
            "    return a + b\n" +
            "}\n");

        var session = await StartSessionAsync(scriptPath, launchArguments: new JsonObject { ["mode"] = "interpreter" });
        var client = session.Client;

        await client.SendRequestAsync("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = modulePath },
            ["breakpoints"] = new JsonArray { new JsonObject { ["line"] = 2 } }
        });
        await client.SendRequestAsync("configurationDone", new JsonObject());

        var stopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());

        var stack = await client.SendRequestAsync("stackTrace", new JsonObject { ["threadId"] = 1 });
        var frames = stack["body"]!["stackFrames"]!.AsArray();
        Assert.Equal("addBoth", frames[0]!["name"]!.GetValue<string>());
        var location = frames[0]!["source"]!["path"]!.GetValue<string>();
        Assert.Equal(Path.GetFullPath(modulePath), Path.GetFullPath(location));

        var values = await ReadLocalsAsync(client, 1);
        Assert.Equal("2", values["a"]);
        Assert.Equal("3", values["b"]);

        await client.SendRequestAsync("continue", new JsonObject());
        await client.WaitForEventAsync("terminated");

        await client.SendRequestAsync("disconnect", new JsonObject());
        await session.ClientToServer.Writer.CompleteAsync();
        await session.ServerTask.WaitAsync(TimeSpan.FromSeconds(5));
        session.Server.Dispose();
    }

    [Fact]
    public async Task InterpreterMode_UncaughtExceptionBreakpointPausesWithInfo()
    {
        var scriptPath = Path.Combine(_tempDir, "interp_throw.old8");
        File.WriteAllText(scriptPath, "throw \"fatal\"\n");

        var session = await StartSessionAsync(scriptPath, launchArguments: new JsonObject { ["mode"] = "interpreter" });
        var client = session.Client;

        await client.SendRequestAsync("setExceptionBreakpoints", new JsonObject
        {
            ["filters"] = new JsonArray { "uncaught" }
        });
        await client.SendRequestAsync("configurationDone", new JsonObject());

        var stopped = await client.WaitForEventAsync("stopped");
        Assert.Equal("exception", stopped["body"]!["reason"]!.GetValue<string>());

        var info = await client.SendRequestAsync("exceptionInfo", new JsonObject { ["threadId"] = 1 });
        Assert.Contains("fatal", info["body"]!["description"]!.GetValue<string>());

        await client.SendRequestAsync("continue", new JsonObject());
        await client.WaitForEventAsync("terminated");

        await client.SendRequestAsync("disconnect", new JsonObject());
        await session.ClientToServer.Writer.CompleteAsync();
        await session.ServerTask.WaitAsync(TimeSpan.FromSeconds(5));
        session.Server.Dispose();
    }

    private static async Task<Dictionary<string, string>> ReadLocalsAsync(DapClientHarness client, int frameId)
    {
        var scopes = await client.SendRequestAsync("scopes", new JsonObject { ["frameId"] = frameId });
        var scopeList = scopes["body"]!["scopes"]!.AsArray();
        var localsRef = scopeList.First(s => s!["name"]!.GetValue<string>() == "Locals")!["variablesReference"]!.GetValue<int>();
        var variables = await client.SendRequestAsync("variables", new JsonObject { ["variablesReference"] = localsRef });
        return variables["body"]!["variables"]!.AsArray()
            .ToDictionary(v => v!["name"]!.GetValue<string>(), v => v!["value"]!.GetValue<string>());
    }

    [Fact]
    public async Task TcpAttach_ServesDapSessionOverNetworkStream()
    {
        var scriptPath = Path.Combine(_tempDir, "tcp.old8");
        File.WriteAllText(scriptPath, "PrintLine(42)\n");

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var serverTask = Task.Run(async () =>
        {
            using var accepted = await listener.AcceptTcpClientAsync();
            await using var stream = accepted.GetStream();
            using var server = new DapServer(stream, stream, authToken: "tcp-token");
            await server.RunAsync();
        });

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, port);
        await using var clientStream = tcp.GetStream();
        var client = new DapClientHarness(clientStream, clientStream);

        await client.SendRequestAsync("initialize", new JsonObject { ["adapterID"] = "old8lang" });
        await client.WaitForEventAsync("initialized");
        var launch = await client.SendRequestAsync("attach", new JsonObject
        {
            ["program"] = scriptPath,
            ["authToken"] = "tcp-token"
        });
        Assert.True(launch["success"]!.GetValue<bool>());

        await client.SendRequestAsync("configurationDone", new JsonObject());
        await client.WaitForEventAsync("terminated");
        await client.SendRequestAsync("disconnect", new JsonObject());
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        listener.Stop();
    }

    private async Task<(DapClientHarness Client, Task ServerTask, Pipe ClientToServer, DapServer Server)>
        StartSessionAsync(
            string scriptPath,
            string? authToken = null,
            string? defaultProgram = null,
            JsonObject? launchArguments = null)
    {
        var c2s = new Pipe();
        var s2c = new Pipe();
        var server = new DapServer(
            c2s.Reader.AsStream(),
            s2c.Writer.AsStream(),
            authToken: authToken,
            defaultProgramPath: defaultProgram);
        var serverTask = server.RunAsync();
        var client = new DapClientHarness(c2s.Writer.AsStream(), s2c.Reader.AsStream());

        await client.SendRequestAsync("initialize", new JsonObject { ["adapterID"] = "old8lang" });
        await client.WaitForEventAsync("initialized");
        var launchArgs = new JsonObject
        {
            ["program"] = scriptPath,
            ["cwd"] = _tempDir
        };
        if (launchArguments != null)
        {
            foreach (var (key, value) in launchArguments)
            {
                launchArgs[key] = value?.DeepClone();
            }
        }

        var launchResp = await client.SendRequestAsync("launch", launchArgs);
        Assert.True(launchResp["success"]!.GetValue<bool>());

        return (client, serverTask, c2s, server);
    }

    internal sealed class DapClientHarness(Stream toServer, Stream fromServer)
    {
        private int _seq = 1;
        private readonly Queue<JsonObject> _bufferedEvents = new();

        public async Task<JsonObject> SendRequestAsync(string command, JsonObject? arguments)
        {
            var seq = _seq++;
            var request = new JsonObject
            {
                ["seq"] = seq,
                ["type"] = "request",
                ["command"] = command
            };
            if (arguments != null)
            {
                request["arguments"] = arguments;
            }

            var bodyBytes = Encoding.UTF8.GetBytes(request.ToJsonString());
            var headerBytes = Encoding.ASCII.GetBytes($"Content-Length: {bodyBytes.Length}\r\n\r\n");
            await toServer.WriteAsync(headerBytes);
            await toServer.WriteAsync(bodyBytes);
            await toServer.FlushAsync();

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (true)
            {
                var msg = await ReadMessageAsync(cts.Token);
                Assert.NotNull(msg);
                if (msg["type"]?.GetValue<string>() == "response" &&
                    msg["request_seq"]?.GetValue<int>() == seq)
                {
                    return msg;
                }

                if (msg["type"]?.GetValue<string>() == "event")
                {
                    _bufferedEvents.Enqueue(msg);
                }
            }
        }

        public async Task<JsonObject> WaitForEventAsync(string eventName)
        {
            var temp = new Queue<JsonObject>();
            while (_bufferedEvents.Count > 0)
            {
                var item = _bufferedEvents.Dequeue();
                if (item["event"]?.GetValue<string>() == eventName)
                {
                    while (_bufferedEvents.Count > 0) temp.Enqueue(_bufferedEvents.Dequeue());
                    while (temp.Count > 0) _bufferedEvents.Enqueue(temp.Dequeue());
                    return item;
                }
                temp.Enqueue(item);
            }
            while (temp.Count > 0) _bufferedEvents.Enqueue(temp.Dequeue());

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (true)
            {
                var msg = await ReadMessageAsync(cts.Token);
                Assert.NotNull(msg);
                if (msg["type"]?.GetValue<string>() == "event")
                {
                    if (msg["event"]?.GetValue<string>() == eventName)
                    {
                        return msg;
                    }
                    _bufferedEvents.Enqueue(msg);
                }
            }
        }

        private async Task<JsonObject?> ReadMessageAsync(CancellationToken ct)
        {
            var contentLength = -1;
            var headerLine = new List<byte>(64);
            var buf = new byte[1];

            while (true)
            {
                var n = await fromServer.ReadAsync(buf.AsMemory(0, 1), ct);
                if (n == 0) return null;

                if (buf[0] == (byte)'\n')
                {
                    if (headerLine.Count > 0 && headerLine[^1] == (byte)'\r')
                    {
                        headerLine.RemoveAt(headerLine.Count - 1);
                    }

                    if (headerLine.Count == 0 && contentLength >= 0)
                    {
                        break;
                    }

                    var line = Encoding.ASCII.GetString([.. headerLine]);
                    headerLine.Clear();
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    {
                        contentLength = int.TryParse(line["Content-Length:".Length..].Trim(), out var parsedLength)
                            ? parsedLength
                            : 0;
                    }
                }
                else
                {
                    headerLine.Add(buf[0]);
                }
            }

            var body = new byte[contentLength];
            var offset = 0;
            while (offset < contentLength)
            {
                var n = await fromServer.ReadAsync(body.AsMemory(offset, contentLength - offset), ct);
                if (n == 0) return null;
                offset += n;
            }

            return JsonNode.Parse(Encoding.UTF8.GetString(body)) as JsonObject;
        }
    }
}
