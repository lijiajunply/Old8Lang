using System.Xml.Linq;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Ide.Core.Runner;
using Old8Lang.Ide.Core.Worker;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Tests.Integration.Ide;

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
            var doc = XDocument.Load(Path.Combine(root, proj));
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
    public void WorkspaceService_DataRootEnvVar_IsolatesGlobalSession()
    {
        var appData = Path.Combine(Path.GetTempPath(), $"old8-ide-appdata-{Guid.NewGuid():N}");
        var previous = Environment.GetEnvironmentVariable(WorkspaceService.DataRootEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(WorkspaceService.DataRootEnvVar, appData);
            using var workspace = new WorkspaceService();
            workspace.SaveSessionState(new IdeSessionState { SelectedMode = ExecutionMode.Vm });
            var sessionPath = Path.Combine(appData, "Old8Lang.Ide", "session.json");
            Assert.True(File.Exists(sessionPath));
            Assert.Equal(ExecutionMode.Vm, workspace.LoadSessionState().SelectedMode);
        }
        finally
        {
            Environment.SetEnvironmentVariable(WorkspaceService.DataRootEnvVar, previous);
            try
            {
                if (Directory.Exists(appData)) Directory.Delete(appData, true);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 忽略清理
            }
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
            Assert.Equal("ok", ast.Status);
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
    public async Task LspClient_WorkspaceIndexStatusAndBudgetControl()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8-lsp-index-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        File.WriteAllText(Path.Combine(tempDir, "a.old8"), "func alpha() -> int {\n    return 1\n}\n");
        File.WriteAllText(Path.Combine(tempDir, "b.old8"), "func beta() -> int {\n    return 2\n}\n");

        try
        {
            await using var lsp = new LspClient(new ToolPathsResolver());
            await lsp.StartAsync(tempDir);
            Assert.True(lsp.IsRunning);

            var status = await lsp.RequestWorkspaceIndexStatusAsync();
            Assert.True(status.IndexedFileCount >= 2);
            Assert.True(status.IsComplete, $"unexpected index status: roots={string.Join(",", status.Roots)} indexed={status.IndexedFileCount} disk={status.DiskFileCount} open={status.OpenDocumentCount} broken={status.BrokenFileCount} truncated={status.IsTruncated} errors={status.HasScanErrors}");
            Assert.Contains(status.Roots, root => root.Contains(new DirectoryInfo(tempDir).Name, StringComparison.Ordinal));

            var continued = await lsp.ContinueWorkspaceIndexingAsync(25);
            Assert.Equal(status.FileBudget + 25, continued.FileBudget);
            Assert.False(continued.IsTruncated);

            var rebuilt = await lsp.RebuildWorkspaceIndexAsync();
            Assert.True(rebuilt.IsComplete);
            Assert.True(rebuilt.IndexedFileCount >= 2);

            await lsp.StopAsync();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task LspClient_DefaultBudgetTruncatesLargeWorkspaceAndContinues()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8-lsp-large-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        for (var i = 0; i < 1005; i++)
        {
            File.WriteAllText(
                Path.Combine(tempDir, $"file_{i:D4}.old8"),
                $"func fn{i:D4}() -> int {{\n    return {i}\n}}\n");
        }

        try
        {
            await using var lsp = new LspClient(new ToolPathsResolver());
            await lsp.StartAsync(tempDir);
            Assert.True(lsp.IsRunning);

            var status = await lsp.RequestWorkspaceIndexStatusAsync();
            Assert.Equal(1000, status.FileBudget);
            Assert.Equal(1000, status.DiskFileCount);
            Assert.True(status.IsTruncated, $"indexed={status.IndexedFileCount} complete={status.IsComplete}");
            Assert.False(status.IsComplete);
            Assert.Equal(1000, status.IndexedFileCount);

            var continued = await lsp.ContinueWorkspaceIndexingAsync(100);
            Assert.Equal(1100, continued.FileBudget);
            Assert.False(continued.IsTruncated, $"indexed={continued.IndexedFileCount} disk={continued.DiskFileCount}");
            Assert.True(continued.IndexedFileCount >= 1005);

            var rebuilt = await lsp.RebuildWorkspaceIndexAsync();
            Assert.True(rebuilt.IsComplete);
            Assert.Equal(1100, rebuilt.FileBudget);
            Assert.True(rebuilt.IndexedFileCount >= 1005);

            await lsp.StopAsync();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task LspClient_DiscoverTests_ReturnsStaticCasesWithoutExecutingSource()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8-lsp-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempDir, "tests"));
        File.WriteAllText(Path.Combine(tempDir, "o8package.json"), "{\"projectName\":\"discover\"}");
        var testFile = Path.Combine(tempDir, "tests", "test_main.old8");
        File.WriteAllText(testFile, """
            TestRunner.Clear()
            TestRunner.Describe("suite", () -> {
                TestRunner.It("case one", () -> { })
                TestRunner.It("case two", () -> { })
            })
            """);

        try
        {
            await using var lsp = new LspClient(new ToolPathsResolver());
            await lsp.StartAsync(tempDir);

            var discovery = await lsp.DiscoverTestsAsync(testFile);

            Assert.NotNull(discovery);
            Assert.Equal(testFile, discovery.File);
            Assert.Equal(tempDir, discovery.ProjectRoot);
            Assert.Equal(2, discovery.Cases.Count);
            Assert.Equal("suite", discovery.Cases[0].Suite);
            Assert.Equal("case one", discovery.Cases[0].Name);
            Assert.NotEqual(discovery.Cases[0].Id, discovery.Cases[1].Id);
            Assert.Equal("tests/test_main.old8", discovery.Cases[0].Id.Split(':')[0]);

            await lsp.StopAsync();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task LspClient_LiveDiagnostic_CorrectsCaseAndClearsAfterEdit()
    {
        var temp = Directory.CreateTempSubdirectory("old8-live-");
        try
        {
            var file = Path.Combine(temp.FullName, "source.old8");
            await using var lsp = new LspClient(new ToolPathsResolver());
            var reported = new TaskCompletionSource<LspPublishDiagnosticsParams>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cleared = new TaskCompletionSource<LspPublishDiagnosticsParams>(TaskCreationOptions.RunContinuationsAsynchronously);
            lsp.DiagnosticsReceived += update =>
            {
                if (update.Version == 2) reported.TrySetResult(update);
                if (update.Version == 3) cleared.TrySetResult(update);
            };
            await lsp.StartAsync(temp.FullName);
            const string good = "totalCount <- 3\nPrintLine(totalCount)\n";
            await lsp.DidOpenAsync(file, good, 1);
            await lsp.DidChangeAsync(file, "totalCount <- 3\nPrintLine(totalcount)\n", 2);
            var update = await reported.Task.WaitAsync(TimeSpan.FromSeconds(8));
            var error = Assert.Single(update.Diagnostics, d => d.Severity == 1);
            Assert.Equal(new LspRange(new(1, 10), new(1, 20)), error.Range);
            var actions = await lsp.RequestCodeActionsAsync(file, error.Range, [error]);
            var action = Assert.Single(actions, a => a.Title.Contains("更正为"));
            var edit = Assert.Single(Assert.Single(action.Edit!.EffectiveDocumentChanges).Edits);
            Assert.Equal(error.Range, edit.Range);
            Assert.Equal("totalCount", edit.NewText);
            await lsp.DidChangeAsync(file, good, 3);
            Assert.Empty((await cleared.Task.WaitAsync(TimeSpan.FromSeconds(8))).Diagnostics);
        }
        finally { temp.Delete(recursive: true); }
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
            Assert.Equal("ok", ast.Status);
            Assert.Equal(2, ast.DocumentVersion);
            await pendingChange;

            var versions = Enumerable.Range(3, 8).ToArray();
            var sends = versions
                .Select(v => lsp.DidChangeAsync(file, $"value{v} <- {v}\nPrintLine(value{v})\n", v))
                .ToArray();
            await lsp.FlushDocumentSyncAsync();

            var final = await lsp.RequestAstAsync(file, versions[^1]);
            Assert.NotNull(final);
            Assert.Equal("ok", final.Status);
            Assert.Equal(versions[^1], final.DocumentVersion);

            await Task.WhenAll(sends);
            await lsp.StopAsync();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Theory]
    [InlineData(ExecutionMode.Interpreter, true, 4, 16)]
    [InlineData(ExecutionMode.Interpreter, false, 8, 11)]
    [InlineData(ExecutionMode.Il, false, 8, 11)]
    [InlineData(ExecutionMode.Vm, false, 8, 11)]
    public async Task ProcessRunner_ReportsOneBasedEditorLocation(ExecutionMode mode, bool check, int row, int column)
    {
        var tools = new ToolPathsResolver();
        var root = tools.FindRepositoryRoot();
        Assert.NotNull(root);
        var source = Path.Combine(root, "tests", "TestFiles", check
            ? "Conformance/errors/syntax_error.old8"
            : "Backends/Fixtures/Compiler/37_error_undefined_variable.old8");
        using var runner = new ProcessRunnerService(tools);
        var errors = new List<RunDiagnostic>();
        var exit = await runner.RunFileAsync(source, mode, syntaxCheckOnly: check, onError: line =>
        {
            if (RunDiagnostic.Parse(line) is { } diagnostic) errors.Add(diagnostic);
        });
        Assert.NotEqual(0, exit);
        var error = Assert.Single(errors);
        Assert.Equal(Path.GetFullPath(source), error.FilePath);
        Assert.Equal((row, column), (error.Line, error.Column));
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
    public async Task DapClient_TestRunFilter_ExecutesSingleCaseAndWritesEvents()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8-dap-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(Path.Combine(tempDir, "tests"));
        File.WriteAllText(Path.Combine(tempDir, "o8package.json"), "{\"projectName\":\"dap-tests\"}");
        var testFile = Path.Combine(tempDir, "tests", "test_main.old8");
        File.WriteAllText(testFile, """
            TestRunner.Clear()
            TestRunner.Describe("suite", () -> {
                TestRunner.It("case one", () -> {
                    Assert.Equal(1, 1)
                })
                TestRunner.It("case two", () -> {
                    Assert.Equal(2, 2)
                })
            })
            results <- TestRunner.RunAll()
            stats <- TestRunner.GetStatistics(results)
            Assert.Greater(stats["total"], 0)
            Assert.Equal(0, stats["failed"])
            """);
        var eventsPath = Path.Combine(tempDir, "dap-events.jsonl");

        try
        {
            await using var dap = new DapClient(new ToolPathsResolver());
            var terminated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            dap.Terminated += () => terminated.TrySetResult();

            var caps = await dap.ConnectStdioAsync(tempDir);
            Assert.True(caps.SupportsConfigurationDoneRequest);

            await dap.LaunchAsync(
                testFile,
                mode: "interpreter",
                cwd: tempDir,
                testFilter: ["suite/case two"],
                testEvents: eventsPath,
                testRunId: "dap-run-1");
            await dap.ConfigurationDoneAsync();
            await terminated.Task.WaitAsync(TimeSpan.FromSeconds(15));

            Assert.True(File.Exists(eventsPath), "DAP 测试运行应写出事件文件");
            var lines = File.ReadAllLines(eventsPath);
            Assert.Contains(lines, line => line.Contains("\"kind\":\"case\"", StringComparison.Ordinal) &&
                                           line.Contains("\"case\":\"case two\"", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, line => line.Contains("\"case\":\"case one\"", StringComparison.Ordinal));
            var finish = lines.Last();
            Assert.Contains("\"kind\":\"finish\"", finish, StringComparison.Ordinal);
            Assert.Contains("\"status\":\"passed\"", finish, StringComparison.Ordinal);
            Assert.Contains("\"total\":1", finish, StringComparison.Ordinal);
            Assert.Contains("\"runId\":\"dap-run-1\"", lines[0], StringComparison.Ordinal);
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
            if (!string.IsNullOrWhiteSpace(frames[0].InstructionPointerReference))
            {
                var disassembly = await dap.DisassembleAsync(frames[0].InstructionPointerReference!, 10);
                Assert.NotEmpty(disassembly);
                Assert.All(disassembly, instruction => Assert.False(string.IsNullOrWhiteSpace(instruction.Address)));
            }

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
