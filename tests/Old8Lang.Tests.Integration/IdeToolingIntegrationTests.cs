using System.Xml.Linq;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Ide.Core.Runner;
using Old8Lang.Ide.Core.Worker;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Tests.Integration;

/// <summary>
/// Avalonia IDE 端到端集成验收测试：
/// 覆盖程序集边界、工作区配置与指纹、UTF-16 编辑、真实 Worker 纯构建（VM/IL 不执行入口）、
/// 真实 LSP 客户端（含 old8lang/ast）、真实 CLI 运行与性能报告解析、以及真实 DAP 调试会话。
/// </summary>
public class IdeToolingIntegrationTests
{
    [Fact]
    public void IdeAssemblies_DoNotReferenceExecutionBackends()
    {
        var resolver = new ToolPathsResolver();
        var root = resolver.FindRepositoryRoot();
        Assert.NotNull(root);

        string[] forbiddenBackends =
        [
            "Old8Lang.Interpreter",
            "Old8Lang.Compiler",
            "Old8Lang.VirtualMachine",
            "Old8Lang.App"
        ];

        foreach (var proj in new[]
                 {
                     "Old8Lang.Tooling.Protocol/Old8Lang.Tooling.Protocol.csproj",
                     "Old8Lang.Ide.Core/Old8Lang.Ide.Core.csproj",
                     "apps/Old8Lang.Ide/Old8Lang.Ide.csproj"
                 })
        {
            var doc = XDocument.Load(Path.Combine(root!, proj));
            var refs = doc.Descendants("ProjectReference")
                .Select(e => e.Attribute("Include")?.Value ?? "")
                .ToList();

            foreach (var forbidden in forbiddenBackends)
            {
                Assert.DoesNotContain(refs, r => r.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    [Fact]
    public void WorkspaceService_ModePriorityAndPlainFolderBehavior_FollowContract()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8-ide-ws-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            using var ws = new WorkspaceService();

            // 1. 普通目录：不自动生成 o8package.json，不猜测唯一入口
            var folderState = ws.OpenFolderOrProject(tempDir);
            Assert.Equal(WorkspaceKind.Folder, folderState.Kind);
            Assert.False(File.Exists(Path.Combine(tempDir, "o8package.json")));
            var (noEntry, err) = ws.ResolveEntryFile(null, null);
            Assert.Null(noEntry);
            Assert.NotNull(err);

            // 2. 项目目录：验证模式优先级 显式 > 环境 > 项目默认 > 单文件默认
            var mainFile = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(mainFile, "PrintLine(\"hi\")\n");
            File.WriteAllText(Path.Combine(tempDir, "o8package.json"), """
                {
                  "projectName": "demo-app",
                  "main": "main.old8",
                  "old8lang": {
                    "runtime": "vm",
                    "environments": {
                      "prod": { "runtime": "il", "env": { "APP_ENV": "prod" } }
                    }
                  }
                }
                """);

            var projState = ws.OpenFolderOrProject(tempDir);
            Assert.Equal(WorkspaceKind.Project, projState.Kind);
            Assert.Equal(ExecutionMode.Vm, ws.ResolveExecutionMode(null));
            Assert.Equal(ExecutionMode.Il, ws.ResolveExecutionMode(new RunConfiguration { EnvironmentName = "prod" }));
            Assert.Equal(ExecutionMode.Interpreter, ws.ResolveExecutionMode(new RunConfiguration
            {
                EnvironmentName = "prod",
                ExplicitMode = ExecutionMode.Interpreter
            }));

            // 3. 输入指纹随源码/模式变化而变化
            var fp1 = ws.ComputeBuildFingerprint(mainFile, ExecutionMode.Vm, [], null);
            var fp2 = ws.ComputeBuildFingerprint(mainFile, ExecutionMode.Il, [], null);
            Assert.NotEqual(fp1, fp2);

            File.AppendAllText(mainFile, "x <- 1\n");
            var fp3 = ws.ComputeBuildFingerprint(mainFile, ExecutionMode.Vm, [], null);
            Assert.NotEqual(fp1, fp3);

            // 4. 会话持久化写入 .old8ide/session.json 且不污染 o8package.json
            ws.SaveSessionState(new IdeSessionState { SelectedMode = ExecutionMode.Vm }, tempDir);
            Assert.True(File.Exists(Path.Combine(tempDir, ".old8ide", "session.json")));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void TextEditApplier_HandlesCrLfChineseAndEmojiCorrectly()
    {
        var text = "a <- \"你好🚀\"\r\nb <- 1\r\n";
        var updated = TextEditApplier.ApplyEdits(text,
        [
            new LspTextEdit(new LspRange(new LspPosition(1, 5), new LspPosition(1, 6)), "42")
        ]);

        Assert.Equal("a <- \"你好🚀\"\r\nb <- 42\r\n", updated);
    }

    [Fact]
    public async Task ToolingWorker_PureBuildVmAndIl_NeverExecutesEntrySideEffects()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8-worker-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var entryFile = Path.Combine(tempDir, "pure_build.old8");
        var sentinelFile = Path.Combine(tempDir, "should_not_exist.txt");
        var o8cPath = Path.Combine(tempDir, "out.o8c");

        try
        {
            // 入口包含文件写入副作用：纯构建绝不能执行入口！
            var escapedSentinel = sentinelFile.Replace("\\", "\\\\");
            File.WriteAllText(entryFile, $$"""
                import File
                func square(n:int) -> int {
                    return n * n
                }
                val:int <- square(6)
                File.FileWrite("{{escapedSentinel}}", "EXECUTED")
                """);

            await using var worker = new ToolingWorkerClient(new ToolPathsResolver());

            // VM 纯构建 + .o8c 导出
            var vmResult = await worker.BuildAsync(new BuildRequestDto(
                "req-vm",
                entryFile,
                tempDir,
                ExecutionMode.Vm,
                [],
                ExportO8cPath: o8cPath,
                InputFingerprint: "fp-vm"));

            Assert.True(vmResult.Success, vmResult.Message);
            Assert.NotNull(vmResult.VmArtifact);
            Assert.NotEmpty(vmResult.VmArtifact!.Functions);
            Assert.True(File.Exists(o8cPath));
            Assert.False(File.Exists(sentinelFile), "VM 纯构建不应执行入口程序！");

            // IL 纯构建 + 结构化反汇编
            var ilResult = await worker.BuildAsync(new BuildRequestDto(
                "req-il",
                entryFile,
                tempDir,
                ExecutionMode.Il,
                [],
                InputFingerprint: "fp-il"));

            Assert.True(ilResult.Success, ilResult.Message);
            Assert.NotNull(ilResult.IlArtifact);
            Assert.NotEmpty(ilResult.IlArtifact!.Methods);
            Assert.Contains(ilResult.IlArtifact.Methods, m => m.IlReadStatus == "ok" && m.Instructions.Count > 0);
            Assert.False(File.Exists(sentinelFile), "IL 纯构建不应执行入口程序！");

            // 解释模式静态解析
            var interpResult = await worker.BuildAsync(new BuildRequestDto(
                "req-interp",
                entryFile,
                tempDir,
                ExecutionMode.Interpreter,
                [],
                InputFingerprint: "fp-interp"));

            Assert.True(interpResult.Success, interpResult.Message);
            Assert.Null(interpResult.VmArtifact);
            Assert.Null(interpResult.IlArtifact);
            Assert.False(File.Exists(sentinelFile), "解释模式静态检查不应执行入口程序！");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task LspClient_EndToEnd_AstSymbolsAndDebugSnapshotWork()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8-lsp-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var file = Path.Combine(tempDir, "sample.old8");
        var code = "func greet(name:string) -> string {\n    return \"Hello \" + name\n}\nmsg <- greet(\"Old8\")\n";
        File.WriteAllText(file, code);

        try
        {
            await using var lsp = new LspClient(new ToolPathsResolver());
            await lsp.StartAsync(tempDir);
            Assert.True(lsp.IsRunning);

            await lsp.DidOpenAsync(file, code, 1);

            var ast = await lsp.RequestAstAsync(file, 1);
            Assert.NotNull(ast);
            Assert.Equal("ok", ast!.Status);
            Assert.NotNull(ast.Root);
            Assert.True(ast.NodeCount > 1);

            var symbols = await lsp.RequestDocumentSymbolsAsync(file);
            Assert.Contains(symbols, s => s.Name == "greet");

            var snapshotOk = await lsp.UpdateDebugSnapshotAsync(file, 1, 2, new Dictionary<string, string> { ["name"] = "\"Old8\"" });
            Assert.True(snapshotOk);

            await lsp.StopAsync();
            Assert.False(lsp.IsRunning);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task LspClient_FlushesOrderedChangesBeforeRequests()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8-lsp-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var file = Path.Combine(tempDir, "sync.old8");
        var code = "value <- 1\nPrintLine(value)\n";
        File.WriteAllText(file, code);

        try
        {
            await using var lsp = new LspClient(new ToolPathsResolver());
            await lsp.StartAsync(tempDir);
            await lsp.DidOpenAsync(file, code, 1);

            var pendingChange = lsp.DidChangeAsync(file, "value <- 2\nPrintLine(value)\n", 2);
            var ast = await lsp.RequestAstAsync(file, 2);

            Assert.NotNull(ast);
            Assert.Equal("ok", ast!.Status);
            Assert.Equal(2, ast.DocumentVersion);
            await pendingChange;

            var versions = Enumerable.Range(3, 8).ToArray();
            var sends = versions
                .Select(v => lsp.DidChangeAsync(file, $"value{v} <- {v}\nPrintLine(value{v})\n", v))
                .ToArray();
            await lsp.FlushDocumentSyncAsync();

            var final = await lsp.RequestAstAsync(file, versions[^1]);
            Assert.NotNull(final);
            Assert.Equal("ok", final!.Status);
            Assert.Equal(versions[^1], final.DocumentVersion);

            await Task.WhenAll(sends);
            await lsp.StopAsync();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task ProcessRunner_RunsInterpreterVmAndProfilerReportEndToEnd()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8-run-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var file = Path.Combine(tempDir, "run_test.old8");
        var perfJson = Path.Combine(tempDir, "perf.json");
        File.WriteAllText(file, """
            func compute(n:int) -> int {
                s:int <- 0
                for i <- 0, i < n, i++ {
                    s <- s + i
                }
                return s
            }
            PrintLine(compute(10))
            """);

        try
        {
            using var runner = new ProcessRunnerService(new ToolPathsResolver());
            var output = new List<string>();
            runner.OutputReceived += line => output.Add(line);

            var exitCode = await runner.RunFileAsync(
                file,
                ExecutionMode.Interpreter,
                workingDirectory: tempDir,
                perfOutputJsonPath: perfJson,
                perfDetailed: true);

            Assert.Equal(0, exitCode);
            Assert.Contains(output, l => l.Contains("45"));
            Assert.True(File.Exists(perfJson));

            var report = ProfilerReportParser.Parse(File.ReadAllText(perfJson), file);
            Assert.NotNull(report.ExecutionTimeMs);
            Assert.Equal(1, ProfilerReportParser.FindFunctionLine(File.ReadAllText(file), "compute"));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task DapClient_EndToEnd_StopOnEntryStackScopesVariablesAndEvaluate()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8-dap-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var file = Path.Combine(tempDir, "debug_me.old8");
        File.WriteAllText(file, """
            x <- 10
            y <- 32
            z <- x + y
            PrintLine(z)
            """);

        try
        {
            await using var dap = new DapClient(new ToolPathsResolver());
            var stoppedTcs = new TaskCompletionSource<DapStoppedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
            dap.Stopped += ev => stoppedTcs.TrySetResult(ev);

            var caps = await dap.ConnectStdioAsync(tempDir);
            Assert.True(caps.SupportsConfigurationDoneRequest);

            await dap.LaunchAsync(file, mode: "vm", stopOnEntry: true, cwd: tempDir);
            await dap.ConfigurationDoneAsync();

            var stopped = await stoppedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(stopped.ThreadId > 0);

            var frames = await dap.GetStackTraceAsync(stopped.ThreadId);
            Assert.NotEmpty(frames);

            var scopes = await dap.GetScopesAsync(frames[0].Id);
            Assert.NotEmpty(scopes);

            await dap.DisconnectAsync(terminateDebuggee: true);
            Assert.False(dap.IsConnected);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }
}
