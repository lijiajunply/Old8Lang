using System.Text.Json;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Tests.Integration.Ide;

[Trait("Category", "PerformanceSmoke")]
public class IdeFormattingAndCodeActionTests
{
    private sealed class SingleThreadSynchronizationContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            if (!_queue.IsAddingCompleted) _queue.Add((d, state));
        }

        public void Complete() => _queue.CompleteAdding();

        public void Pump()
        {
            foreach (var (callback, state) in _queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }
    }

    private static void RunOnSingleThreadContext(Func<Task> body)
    {
        var context = new SingleThreadSynchronizationContext();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            var task = body();
            task.ContinueWith(_ => context.Complete(), TaskScheduler.Default);
            context.Pump();
            task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private static LspTextEdit FullReplace(string original, string replacement)
    {
        var end = TextEditApplier.GetPositionFromOffset(original, original.Length);
        return new LspTextEdit(
            new LspRange(new LspPosition(0, 0), new LspPosition(end.Line, end.Character)),
            replacement);
    }

    [Fact]
    public async Task RequestCodeActions_CanceledOverride_IsSilentAndEmpty()
    {
        var gateway = new TestLspFeatureGateway();
        await using var vm = new MainViewModel(null, gateway);
        var tab = new DocumentTabViewModel("/tmp/cancel-code-actions.old8", "value");
        vm.OpenTabs.Add(tab);
        vm.ActiveTab = tab;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gateway.CodeActions = async (_, _, _, _, cancellationToken) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return [];
        };
        vm.StatusBarMessage = "before";
        using var cts = new CancellationTokenSource();

        var request = vm.RequestCodeActionsAsync(
            new LspRange(new LspPosition(0, 0), new LspPosition(0, 5)),
            cts.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();

        Assert.Empty(await request);
        Assert.Equal("before", vm.StatusBarMessage);
    }

    private static async Task<LspPublishDiagnosticsParams> WaitForDiagnosticsAsync(
        LspClient client, string file, int version, Func<LspPublishDiagnosticsParams, bool>? predicate = null)
    {
        var tcs = new TaskCompletionSource<LspPublishDiagnosticsParams>(TaskCreationOptions.RunContinuationsAsynchronously);
        var uri = LspClient.ToDocumentUri(file);
        client.DiagnosticsReceived += update =>
        {
            if (update.Uri == uri && update.Version == version && (predicate == null || predicate(update)))
            {
                tcs.TrySetResult(update);
            }
        };
        return await tcs.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task CoreFormatting_RealProcess_AppliesAllBaselineSamplesAndIsIdempotent()
    {
        var dir = Directory.CreateTempSubdirectory("old8-ide-format-").FullName;
        try
        {
            await using var client = new LspClient(new ToolPathsResolver());
            await client.StartAsync(dir);
            Assert.True(client.IsRunning);

            var calls = string.Join("\n", Enumerable.Range(0, 205).Select(i => $"PrintLine(v{i})"));
            var headerSource = "func f() -> void { // note\n    PrintLine(1)\n}";
            var samples = new (string Name, string Source, bool ExpectChange)[]
            {
                ("empty", "", false),
                ("no-newline", "x <- 1", false),
                ("crlf", "x <- 1\r\n", false),
                ("header-comment", headerSource, false),
                ("many-calls", $"func add(a: int, b: int) -> int {{\n    return a + b\n}}\n{calls}\n", false),
                ("misindented", "func f() -> void {\nPrintLine(1)\n}\n", true)
            };

            foreach (var (name, source, expectChange) in samples)
            {
                var file = Path.Combine(dir, $"{name}.old8");
                var version = 1;
                await client.DidOpenAsync(file, source, version);
                var edits = await client.RequestFormattingAsync(file, 4, true);
                Assert.True(
                    TextEditApplier.TryApplyEdits(source, edits, out var formatted, out var error),
                    $"{name}: {error}");
                if (source.Length == 0)
                {
                    Assert.Empty(edits);
                }

                if (expectChange)
                {
                    Assert.NotEqual(source, formatted);
                    Assert.Contains("    PrintLine(1)", formatted);
                }
                else
                {
                    Assert.Equal(source, formatted);
                }

                if (source.Contains("\r\n", StringComparison.Ordinal))
                {
                    Assert.Contains("\r\n", formatted);
                    Assert.DoesNotContain("\n", formatted.Replace("\r\n", "", StringComparison.Ordinal));
                }

                // 再次请求必须零差异且无需编辑，确认幂等和 EOF 位置合法。
                await client.DidChangeAsync(file, formatted, ++version);
                var secondEdits = await client.RequestFormattingAsync(file, 4, true);
                Assert.True(
                    TextEditApplier.TryApplyEdits(formatted, secondEdits, out var twice, out var secondError),
                    $"{name} second: {secondError}");
                Assert.Equal(formatted, twice);
                await client.DidCloseAsync(file);
            }

            await client.StopAsync();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task CoreFormatting_RealProcess_ProtectsCommentsStringsAndSupportsRange()
    {
        var dir = Directory.CreateTempSubdirectory("old8-ide-format-protected-").FullName;
        try
        {
            await using var client = new LspClient(new ToolPathsResolver());
            await client.StartAsync(dir);

            const string source =
                "func f() -> void { // trailing { comment\n" +
                "x <- \"brace } and // not comment 🚀\"\n" +
                "/* block { comment }\n" +
                "still comment } */\n" +
                "PrintLine(x)\n" +
                "}\n";
            var file = Path.Combine(dir, "protected.old8");
            await client.DidOpenAsync(file, source, 1);
            var edits = await client.RequestFormattingAsync(file, 4, true);
            Assert.True(TextEditApplier.TryApplyEdits(source, edits, out var formatted, out var error), error);
            Assert.Contains("    x <- \"brace } and // not comment 🚀\"\n", formatted);
            Assert.Contains("    /* block { comment }\n", formatted);
            Assert.Contains("still comment } */\n", formatted);
            Assert.Contains("    PrintLine(x)\n", formatted);
            Assert.Contains("func f() -> void { // trailing { comment\n", formatted);

            // 无尾换行文档的范围格式化：结束列为零时排除末行。
            const string rangeSource = "func f() -> void {\nPrintLine(1)\nPrintLine(2)\n}";
            var rangeFile = Path.Combine(dir, "range.old8");
            await client.DidOpenAsync(rangeFile, rangeSource, 1);
            var range = new LspRange(new LspPosition(1, 0), new LspPosition(2, 0));
            var rangeEdits = await client.RequestRangeFormattingAsync(rangeFile, range, 4, true);
            Assert.True(TextEditApplier.TryApplyEdits(rangeSource, rangeEdits, out var ranged, out var rangeError), rangeError);
            Assert.Equal("func f() -> void {\n    PrintLine(1)\nPrintLine(2)\n}", ranged);
            await client.StopAsync();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task LspClient_RealProcess_CodeLensAndReferencesAgreeAtBoundaryCounts()
    {
        var dir = Directory.CreateTempSubdirectory("old8-ide-refs-").FullName;
        try
        {
            await using var client = new LspClient(new ToolPathsResolver());
            await client.StartAsync(dir);

            foreach (var callCount in new[] { 0, 1, 199, 200, 205 })
            {
                var file = Path.Combine(dir, $"calls-{callCount}.old8");
                var source = "func target() -> int {\n    return 1\n}\n" +
                             string.Concat(Enumerable.Repeat("target()\n", callCount));
                var diagnosticsTask = WaitForDiagnosticsAsync(client, file, 1);
                await client.DidOpenAsync(file, source, 1);
                var diagnostics = await diagnosticsTask;
                Assert.Empty(diagnostics.Diagnostics);

                var lenses = await client.RequestCodeLensAsync(file);
                var lens = Assert.Single(lenses);
                Assert.Equal($"{callCount} 处引用", lens.Title);
                Assert.Equal("old8lang.showReferences", lens.CommandName);
                Assert.NotNull(lens.Arguments);
                var arguments = lens.Arguments!.Value;
                Assert.Equal(JsonValueKind.Array, arguments.ValueKind);
                Assert.Equal(4, arguments.GetArrayLength());
                Assert.Equal(LspClient.ToDocumentUri(file), arguments[0].GetString());
                var positions = arguments[2];
                Assert.Equal(Math.Min(callCount, 200), positions.GetArrayLength());
                var positionKeys = new HashSet<string>();
                foreach (var position in positions.EnumerateArray())
                {
                    var key = $"{position.GetProperty("uri").GetString()}|" +
                              $"{position.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32()}:" +
                              $"{position.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32()}";
                    Assert.True(positionKeys.Add(key), $"duplicate position {key}");
                    Assert.NotEqual(0, position.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
                }
                var metadata = arguments[3];
                Assert.Equal(callCount, metadata.GetProperty("total").GetInt32());
                Assert.Equal(callCount > 200, metadata.GetProperty("truncated").GetBoolean());
                Assert.False(metadata.GetProperty("indexIncomplete").GetBoolean());

                var withDeclaration = await client.RequestReferencesAsync(file, 0, 6, includeDeclaration: true);
                var withoutDeclaration = await client.RequestReferencesAsync(file, 0, 6, includeDeclaration: false);
                Assert.Equal(callCount + 1, withDeclaration.Count);
                Assert.Equal(callCount, withoutDeclaration.Count);
                Assert.Contains(withDeclaration, location => location.Range.Start.Line == 0);
                Assert.DoesNotContain(withoutDeclaration, location => location.Range.Start.Line == 0);
                if (callCount > 0)
                {
                    Assert.Equal(callCount + 2, withoutDeclaration[^1].Range.Start.Line);
                }
                Assert.Equal(
                    [.. withoutDeclaration
                        .Take(200)
                        .Select(location => $"{location.Uri}|{location.Range.Start.Line}:{location.Range.Start.Character}")],
                    positionKeys);
                await client.DidCloseAsync(file);
            }

            await client.StopAsync();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task LspClient_RealProcess_DiagnosticsHaveCodesAndCodeActionOnlyCapabilitiesWork()
    {
        var dir = Directory.CreateTempSubdirectory("old8-ide-codeaction-").FullName;
        try
        {
            await using var client = new LspClient(new ToolPathsResolver());
            await client.StartAsync(dir);
            var file = Path.Combine(dir, "probe.old8");
            const string source = "result <- unknownVar\nPrintLine(result)\n";
            var diagnosticsTask = WaitForDiagnosticsAsync(client, file, 1);
            await client.DidOpenAsync(file, source, 1);
            var update = await diagnosticsTask;
            var diagnostic = Assert.Single(update.Diagnostics, d => d.Severity == 1);
            Assert.Equal("O8-SEM-001", diagnostic.Code?.GetString());
            Assert.Equal("Old8Lang Semantic", diagnostic.Source);

            var all = await client.RequestCodeActionsAsync(file, diagnostic.Range, [diagnostic]);
            Assert.Contains(all, a => a.Kind == "quickfix" && a.Title.Contains("定义变量"));
            Assert.Contains(all, a => a.Kind == "refactor.extract");

            var quickOnly = await client.RequestCodeActionsAsync(file, diagnostic.Range, [diagnostic], only: ["quickfix"]);
            Assert.NotEmpty(quickOnly);
            Assert.All(quickOnly, a => Assert.Equal("quickfix", a.Kind));
            var define = Assert.Single(quickOnly, a => a.Title.Contains("定义变量"));
            Assert.NotNull(define.Edit);
            Assert.True(define.IsExecutable);
            var documentChange = Assert.Single(define.Edit!.EffectiveDocumentChanges);
            Assert.Equal(1, documentChange.Version);

            var unsupported = await client.RequestCodeActionsAsync(file, diagnostic.Range, [diagnostic], only: ["source.organizeImports"]);
            Assert.Empty(unsupported);
            var emptyOnly = await client.RequestCodeActionsAsync(file, diagnostic.Range, [diagnostic], only: []);
            Assert.Empty(emptyOnly);

            // 新协议只有 disabledSupport 客户端看到禁用提取项及原因。
            var selection = new LspRange(new LspPosition(0, 0), new LspPosition(0, 0));
            var extractOnly = await client.RequestCodeActionsAsync(file, selection, [], only: ["refactor.extract"]);
            Assert.Empty(extractOnly);
            var partialSelection = new LspRange(new LspPosition(0, 0), new LspPosition(0, 12));
            var extractPartial = await client.RequestCodeActionsAsync(file, partialSelection, [diagnostic], only: ["refactor.extract"]);
            var disabled = Assert.Single(extractPartial, a => a.Title.Contains("提取"));
            Assert.True(disabled.IsDisabled);
            Assert.False(disabled.IsExecutable);
            Assert.False(string.IsNullOrWhiteSpace(disabled.DisabledReason));
            await client.StopAsync();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task LspClient_RealProcess_Stage3SemanticFix_ConfigSwitch_AndRename()
    {
        var dir = Directory.CreateTempSubdirectory("old8-ide-stage3-").FullName;
        try
        {
            await using var client = new LspClient(new ToolPathsResolver());
            await client.StartAsync(dir);

            var matchFile = Path.Combine(dir, "match.old8");
            const string matchSource = """
                                       #!typecheck strict
                                       func flag(b: bool) -> string {
                                           return match b {
                                               case true -> "yes"
                                           }
                                       }
                                       """;
            var matchDiagnosticsTask = WaitForDiagnosticsAsync(client, matchFile, 1);
            await client.DidOpenAsync(matchFile, matchSource, 1);
            var first = await matchDiagnosticsTask;
            var nonExhaustive = Assert.Single(first.Diagnostics,
                d => d.Code?.GetString() == "O8-EXH-001");
            Assert.Equal(1, nonExhaustive.Severity);

            var actions = await client.RequestCodeActionsAsync(
                matchFile, nonExhaustive.Range, [nonExhaustive], only: ["quickfix"]);
            var fix = Assert.Single(actions,
                a => a.Title.Contains("补充", StringComparison.Ordinal));
            Assert.True(fix.IsExecutable);
            var change = Assert.Single(fix.Edit!.EffectiveDocumentChanges);
            Assert.Equal(1, change.Version);
            Assert.True(TextEditApplier.TryApplyEdits(matchSource, change.Edits, out var fixedSource, out var applyError), applyError);
            Assert.Contains("false", fixedSource);

            var fixedDiagnosticsTask = WaitForDiagnosticsAsync(client, matchFile, 2);
            await client.DidChangeAsync(matchFile, fixedSource, 2);
            var fixedUpdate = await fixedDiagnosticsTask;
            Assert.DoesNotContain(fixedUpdate.Diagnostics, d => d.Code?.GetString() == "O8-EXH-001");

            var renameFile = Path.Combine(dir, "rename.old8");
            const string renameSource = """
                                        target <- 1
                                        PrintLine(target)
                                        // target comment
                                        PrintLine("target string")
                                        """;
            var renameDiagnosticsTask = WaitForDiagnosticsAsync(client, renameFile, 1);
            await client.DidOpenAsync(renameFile, renameSource, 1);
            await renameDiagnosticsTask;
            var edit = await client.RequestRenameAsync(renameFile, 0, 0, "renamed");
            Assert.NotNull(edit);
            var renameChange = Assert.Single(edit!.EffectiveDocumentChanges);
            Assert.Equal(1, renameChange.Version);
            Assert.Equal(2, renameChange.Edits.Count);
            Assert.Equal([0, 1], renameChange.Edits.Select(e => e.Range.Start.Line).OrderBy(x => x));

            var modeFile = Path.Combine(dir, "mode_probe.old8");
            const string modeSource = """
                                        #!typecheck checked
                                        import "Gui"
                                        func choose(x) {
                                            return x
                                        }
                                        r <- choose(1)
                                        """;
            var modeInitialTask = WaitForDiagnosticsAsync(client, modeFile, 1);
            await client.DidOpenAsync(modeFile, modeSource, 1);
            var modeInitial = await modeInitialTask;
            Assert.DoesNotContain(modeInitial.Diagnostics, d => d.Code?.GetString() == "O8-MODE-001");

            var ilDiagnosticsTask = WaitForDiagnosticsAsync(client, modeFile, 1,
                d => d.Diagnostics.Any(x => x.Code?.GetString() == "O8-MODE-001"));
            await client.DidChangeConfigurationAsync(new
            {
                old8lang = new
                {
                    projects = new[]
                    {
                        new { rootUri = dir, mode = "il" }
                    }
                }
            });
            var ilUpdate = await ilDiagnosticsTask;
            var modeDiagnostic = Assert.Single(ilUpdate.Diagnostics, d => d.Code?.GetString() == "O8-MODE-001");
            Assert.Contains("目标模式 Il", modeDiagnostic.Message);
            Assert.DoesNotContain("Gui", modeDiagnostic.Message);

            var clearedTask = WaitForDiagnosticsAsync(client, modeFile, 1,
                d => d.Diagnostics.All(x => x.Code?.GetString() != "O8-MODE-001"));
            await client.DidChangeConfigurationAsync(new
            {
                old8lang = new
                {
                    projects = new[]
                    {
                        new { rootUri = dir, mode = "interpreter" }
                    }
                }
            });
            var cleared = await clearedTask;
            Assert.DoesNotContain(cleared.Diagnostics, d => d.Code?.GetString() == "O8-MODE-001");
            await client.StopAsync();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_ManualFormat_DiscardsResultAfterTabSwitchAndAppliesInSingleUndo()
    {
        RunOnSingleThreadContext(async () =>
        {
        var dir = Directory.CreateTempSubdirectory("old8-ide-format-vm-").FullName;
        try
        {
            var fileA = Path.Combine(dir, "a.old8");
            var fileB = Path.Combine(dir, "b.old8");
            await File.WriteAllTextAsync(fileA, "a0");
            await File.WriteAllTextAsync(fileB, "b0");
            var gateway = new TestLspFeatureGateway();
            await using var vm = new MainViewModel(null, gateway);
            var tabA = new DocumentTabViewModel(fileA, "a0") { IsDirty = true };
            var tabB = new DocumentTabViewModel(fileB, "b0");
            vm.OpenTabs.Add(tabA);
            vm.OpenTabs.Add(tabB);
            vm.ActiveTab = tabA;

            var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<IReadOnlyList<LspTextEdit>>(TaskCreationOptions.RunContinuationsAsynchronously);
            gateway.Formatting = async (_, _, _, _) =>
            {
                requestStarted.TrySetResult();
                return await release.Task;
            };

            var formatTask = vm.FormatActiveDocumentAsync();
            await requestStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            vm.ActiveTab = tabB;
            release.SetResult([FullReplace("a0", "formatted")]);
            await formatTask;

            Assert.Equal("a0", tabA.Document.Text);
            Assert.Equal("b0", tabB.Document.Text);
            Assert.Contains("丢弃", vm.StatusBarMessage);

            // 正常应用：一次撤销恢复原文。
            vm.ActiveTab = tabA;
            gateway.Formatting = (_, _, _, _) => Task.FromResult<IReadOnlyList<LspTextEdit>>(
                [FullReplace("a0", "formatted")]);
            var started = 0;
            var applied = 0;
            vm.FormattingStarted += _ => started++;
            vm.FormattingApplied += _ => applied++;
            await vm.FormatActiveDocumentAsync();
            Assert.Equal("formatted", tabA.Document.Text);
            Assert.True(tabA.IsDirty);
            Assert.Equal(1, started);
            Assert.Equal(1, applied);
            tabA.Document.UndoStack.Undo();
            Assert.Equal("a0", tabA.Document.Text);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
        });
    }

    [Fact]
    public void MainViewModel_SaveWithFormat_CapturesTargetAndAbortsOnEditCloseOrConflict()
    {
        RunOnSingleThreadContext(async () =>
        {
        var dir = Directory.CreateTempSubdirectory("old8-ide-format-save-").FullName;
        try
        {
            var fileA = Path.Combine(dir, "a.old8");
            var fileB = Path.Combine(dir, "b.old8");
            await File.WriteAllTextAsync(fileA, "a0");
            await File.WriteAllTextAsync(fileB, "b0");
            var gateway = new TestLspFeatureGateway();
            await using var vm = new MainViewModel(null, gateway);
            var settings = IdeSettings.CreateDefault();
            settings.Editor.FormatOnSave = true;
            vm.ApplyGlobalSettings(settings, persist: false);

            // 保存时切页：仍只保存原标签，活动页保持 B 且不脏。
            var tabA = new DocumentTabViewModel(fileA, "a0") { IsDirty = true };
            var tabB = new DocumentTabViewModel(fileB, "b0");
            vm.OpenTabs.Add(tabA);
            vm.OpenTabs.Add(tabB);
            vm.ActiveTab = tabA;
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<IReadOnlyList<LspTextEdit>>(TaskCreationOptions.RunContinuationsAsynchronously);
            gateway.Formatting = async (_, _, _, _) =>
            {
                started.TrySetResult();
                return await release.Task;
            };
            var saveTask = vm.SaveActiveDocumentAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            vm.ActiveTab = tabB;
            release.SetResult([FullReplace("a0", "a-formatted")]);
            await saveTask;
            Assert.Equal("a-formatted", File.ReadAllText(fileA));
            Assert.Equal("a-formatted", tabA.Document.Text);
            Assert.False(tabA.IsDirty);
            Assert.Equal("b0", tabB.Document.Text);
            Assert.Equal(tabB, vm.ActiveTab);

            // 等待期间编辑：停止保存并保留新草稿。
            await File.WriteAllTextAsync(fileA, "a0");
            var tabEdit = new DocumentTabViewModel(fileA, "a0") { IsDirty = true };
            vm.OpenTabs.Clear();
            vm.OpenTabs.Add(tabEdit);
            vm.ActiveTab = tabEdit;
            var started2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release2 = new TaskCompletionSource<IReadOnlyList<LspTextEdit>>(TaskCreationOptions.RunContinuationsAsynchronously);
            gateway.Formatting = async (_, _, _, _) =>
            {
                started2.TrySetResult();
                return await release2.Task;
            };
            var saveTask2 = vm.SaveActiveDocumentAsync();
            await started2.Task.WaitAsync(TimeSpan.FromSeconds(5));
            tabEdit.Document.Text = "a-newer";
            tabEdit.DocumentVersion++;
            tabEdit.IsDirty = true;
            release2.SetResult([FullReplace("a0", "a-formatted")]);
            await saveTask2;
            Assert.Equal("a-newer", tabEdit.Document.Text);
            Assert.True(tabEdit.IsDirty);
            Assert.Equal("a0", await File.ReadAllTextAsync(fileA));
            Assert.Contains("停止", vm.StatusBarMessage);

            // 等待期间外部写入磁盘：不覆盖外部内容。
            await File.WriteAllTextAsync(fileA, "a0");
            var tabConflict = new DocumentTabViewModel(fileA, "a0") { IsDirty = true };
            vm.OpenTabs.Clear();
            vm.OpenTabs.Add(tabConflict);
            vm.ActiveTab = tabConflict;
            var started3 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release3 = new TaskCompletionSource<IReadOnlyList<LspTextEdit>>(TaskCreationOptions.RunContinuationsAsynchronously);
            gateway.Formatting = async (_, _, _, _) =>
            {
                started3.TrySetResult();
                return await release3.Task;
            };
            var saveTask3 = vm.SaveActiveDocumentAsync();
            await started3.Task.WaitAsync(TimeSpan.FromSeconds(5));
            File.WriteAllText(fileA, "external");
            release3.SetResult([FullReplace("a0", "a-formatted")]);
            await saveTask3;
            Assert.Equal("a0", tabConflict.Document.Text);
            Assert.Equal("external", await File.ReadAllTextAsync(fileA));
            Assert.True(tabConflict.HasExternalConflict);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
        });
    }

    [Fact]
    public void MainViewModel_SaveWithFormat_TimeoutAndSaveAllFormatEachTabOnce()
    {
        RunOnSingleThreadContext(async () =>
        {
        var dir = Directory.CreateTempSubdirectory("old8-ide-format-all-").FullName;
        try
        {
            var fileA = Path.Combine(dir, "a.old8");
            var fileB = Path.Combine(dir, "b.old8");
            await File.WriteAllTextAsync(fileA, "a0");
            await File.WriteAllTextAsync(fileB, "b0");
            var gateway = new TestLspFeatureGateway();
            await using var vm = new MainViewModel(null, gateway);
            var settings = IdeSettings.CreateDefault();
            settings.Editor.FormatOnSave = true;
            vm.ApplyGlobalSettings(settings, persist: false);

            // 超时按未格式化原文保存，并保留跳过原因。
            vm.FormattingRequestTimeout = TimeSpan.FromMilliseconds(40);
            gateway.Formatting = async (_, _, _, ct) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return [];
            };
            var tabTimeout = new DocumentTabViewModel(fileA, "a0") { IsDirty = true };
            tabTimeout.Document.Text = "a-local";
            vm.OpenTabs.Add(tabTimeout);
            vm.ActiveTab = tabTimeout;
            Assert.Equal("a-local", tabTimeout.Document.Text);
            await vm.SaveActiveDocumentAsync();
            Assert.Contains("跳过格式化", vm.StatusBarMessage);
            Assert.Equal("a-local", await File.ReadAllTextAsync(fileA));
            Assert.False(tabTimeout.IsDirty);
            Assert.Contains("超时", vm.StatusBarMessage);
            Assert.Contains("跳过格式化", vm.StatusBarMessage);

            // 全部保存：每个脏文档只请求一次格式化。
            await File.WriteAllTextAsync(fileA, "a0");
            await File.WriteAllTextAsync(fileB, "b0");
            vm.OpenTabs.Clear();
            var allA = new DocumentTabViewModel(fileA, "a0") { IsDirty = true };
            allA.Document.Text = "a-local";
            var allB = new DocumentTabViewModel(fileB, "b0") { IsDirty = true };
            allB.Document.Text = "b-local";
            vm.OpenTabs.Add(allA);
            vm.OpenTabs.Add(allB);
            vm.ActiveTab = allA;
            vm.FormattingRequestTimeout = TimeSpan.FromSeconds(2);
            var requested = new List<string>();
            gateway.Formatting = (path, _, _, _) =>
            {
                requested.Add(Path.GetFileName(path));
                var original = path == fileA ? "a-local" : "b-local";
                return Task.FromResult<IReadOnlyList<LspTextEdit>>([FullReplace(original, original + "-fmt")]);
            };
            await vm.SaveAllAsync();
            Assert.Equal(2, requested.Count);
            Assert.Equal(["a.old8", "b.old8"], [.. requested.OrderBy(x => x)]);
            Assert.Equal("a-local-fmt", await File.ReadAllTextAsync(fileA));
            Assert.Equal("b-local-fmt", await File.ReadAllTextAsync(fileB));
            Assert.Contains("全部保存完成", vm.StatusBarMessage);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
        });
    }

    [Fact]
    public void MainViewModel_SaveWithFormat_StopsWhenTargetClosedOrSavedAsDuringWait()
    {
        RunOnSingleThreadContext(async () =>
        {
            var dir = Directory.CreateTempSubdirectory("old8-ide-format-target-").FullName;
            try
            {
                var fileA = Path.Combine(dir, "a.old8");
                var fileB = Path.Combine(dir, "b.old8");
                await File.WriteAllTextAsync(fileA, "a0");
                await File.WriteAllTextAsync(fileB, "b0");
                var gateway = new TestLspFeatureGateway();
                await using var vm = new MainViewModel(null, gateway);
                var settings = IdeSettings.CreateDefault();
                settings.Editor.FormatOnSave = true;
                vm.ApplyGlobalSettings(settings, persist: false);

                // 等待格式化期间关闭标签：不再写回原文件，且标签保持已关闭。
                var tabClose = new DocumentTabViewModel(fileA, "a0") { IsDirty = true };
                vm.OpenTabs.Add(tabClose);
                vm.ActiveTab = tabClose;
                var startedClose = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseClose = new TaskCompletionSource<IReadOnlyList<LspTextEdit>>(TaskCreationOptions.RunContinuationsAsynchronously);
                gateway.Formatting = async (_, _, _, _) =>
                {
                    startedClose.TrySetResult();
                    return await releaseClose.Task;
                };
                var saveCloseTask = vm.SaveActiveDocumentAsync();
                await startedClose.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await vm.CloseTabAsync(tabClose);
                releaseClose.SetResult([FullReplace("a0", "a-formatted")]);
                await saveCloseTask;
                Assert.Empty(vm.OpenTabs);
                Assert.Equal("a0", await File.ReadAllTextAsync(fileA));
                Assert.Contains("停止", vm.StatusBarMessage);

                // 等待格式化期间另存为：新文件保留当前文本，旧文件不被格式化结果写回。
                var tabSaveAs = new DocumentTabViewModel(fileA, "a0") { IsDirty = true };
                vm.OpenTabs.Add(tabSaveAs);
                vm.ActiveTab = tabSaveAs;
                var saveAsTarget = Path.Combine(dir, "copy.txt");
                var startedSaveAs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseSaveAs = new TaskCompletionSource<IReadOnlyList<LspTextEdit>>(TaskCreationOptions.RunContinuationsAsynchronously);
                gateway.Formatting = async (_, _, _, _) =>
                {
                    startedSaveAs.TrySetResult();
                    return await releaseSaveAs.Task;
                };
                var saveAsTask = vm.SaveActiveDocumentAsync();
                await startedSaveAs.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await vm.SaveActiveDocumentAsAsync(saveAsTarget);
                releaseSaveAs.SetResult([FullReplace("a0", "a-formatted")]);
                await saveAsTask;
                Assert.Equal("a0", await File.ReadAllTextAsync(fileA));
                Assert.Equal("a0", await File.ReadAllTextAsync(saveAsTarget));
                Assert.Equal(saveAsTarget, vm.ActiveTab?.FilePath);
                Assert.Contains("停止", vm.StatusBarMessage);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }
}
