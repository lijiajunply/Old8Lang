using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Tests.Integration.Ide;

/// <summary>J1/J2 签名影响与受限参数改名的桌面端展示、请求与应用回归。</summary>
public class IdeChangeSignatureImpactTests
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

    private static LspRange Range(int line, int startChar, int endChar)
        => new(new LspPosition(line, startChar), new LspPosition(line, endChar));

    private static LspChangeSignatureImpactItem Item(string uri, int line, int startChar, string? name, string? reason = null, string? snippet = null)
        => new(uri, Range(line, startChar, startChar + Math.Max(1, name?.Length ?? 1)), null, reason, snippet, name, null);

    private static LspChangeSignatureFileImpact FileImpact(
        string uri,
        int? version,
        bool isOpen,
        IReadOnlyList<LspChangeSignatureImpactItem>? declarations,
        IReadOnlyList<LspChangeSignatureImpactItem>? calls,
        IReadOnlyList<LspChangeSignatureImpactItem>? uncertain,
        IReadOnlyList<LspChangeSignaturePreviewEdit>? edits,
        string? diff)
        => new(uri, version, isOpen, declarations, calls, uncertain, null, edits, diff);

    private static LspChangeSignatureImpactResult AllowedResult(string mainUri, string utilUri, int mainVersion)
    {
        var target = new LspChangeSignatureTarget(mainUri, "run", "function", Range(0, 5, 8), ["times"], true, false, true, false);
        var declaration = Item(mainUri, 0, 8, "times", "声明参数 times");
        var call = Item(mainUri, 1, 6, "run", "直接调用", "run(times)");
        var utilCall = Item(utilUri, 0, 10, "times", "直接调用", "PrintLine(times)");
        var mainFiles = FileImpact(
            mainUri,
            mainVersion,
            true,
            [declaration],
            [call],
            [],
            [
                new LspChangeSignaturePreviewEdit(Range(0, 8, 13), "count"),
                new LspChangeSignaturePreviewEdit(Range(0, 29, 34), "count")
            ],
            "- fun run(times: int)\n+ fun run(count: int)");
        var utilFiles = FileImpact(
            utilUri,
            null,
            false,
            null,
            [utilCall],
            null,
            [new LspChangeSignaturePreviewEdit(Range(0, 10, 15), "count")],
            "- run(times)\n+ run(count)");
        return new LspChangeSignatureImpactResult(
            target,
            [declaration],
            [call, utilCall],
            [],
            [],
            new LspChangeSignatureImpactCounts(1, 2, 0, 0, 3),
            true,
            null,
            null,
            true,
            null,
            "times",
            new LspChangeSignaturePreview("times", "count", true, null, [mainFiles, utilFiles]),
            [mainFiles, utilFiles]);
    }

    private static LspChangeSignatureImpactResult BlockedScenarioSixResult(string mainUri)
    {
        var target = new LspChangeSignatureTarget(mainUri, "run", "function", Range(0, 5, 8), ["times"], true, false, true, false);
        var declaration = Item(mainUri, 0, 8, "times", "声明参数 times");
        var calls = new[]
        {
            Item(mainUri, 1, 6, "run", "直接调用", "run(times)"),
            Item(mainUri, 2, 6, "run", "直接调用", "run(times)"),
            Item(mainUri, 3, 6, "run", "直接调用", "run(times)")
        };
        var uncertain = Item(mainUri, 17, 4, "run", "参数来自动态调用，无法确认", "call(fn, times)");
        var file = FileImpact(
            mainUri,
            4,
            true,
            [declaration],
            calls,
            [uncertain],
            [new LspChangeSignaturePreviewEdit(Range(0, 8, 13), "count")],
            "- fun run(times: int)\n+ fun run(count: int)");
        return new LspChangeSignatureImpactResult(
            target,
            [declaration],
            calls,
            [uncertain],
            [],
            new LspChangeSignatureImpactCounts(1, 3, 1, 0, 5),
            false,
            "仍有 1 个调用无法确认",
            "仍有 1 个调用无法确认",
            true,
            null,
            "times",
            new LspChangeSignaturePreview("times", "count", true, null, [file]),
            [file]);
    }

    [Fact]
    public void SignatureImpactPresenter_ScenarioSixCountsFirstAndBlocksApplyWithReason()
    {
        const string mainUri = "file:///fake/main.old8";
        var result = BlockedScenarioSixResult(mainUri);

        var view = SignatureImpactPresenter.Present(result, "count");

        Assert.Equal("1 个声明 · 3 个确定调用 · 1 个无法确认 · 0 个不可写", view.Summary);
        Assert.Equal(1, view.Counts.Declarations);
        Assert.Equal(3, view.Counts.DirectCalls);
        Assert.Equal(1, view.Counts.UncertainCandidates);
        Assert.Equal(0, view.Counts.UnwritableTargets);
        Assert.Equal("run（function）", view.Title);
        Assert.Equal("参数：times → count", view.Subtitle);
        Assert.Equal(5, view.Entries.Count);
        Assert.Equal(
            [
                SignatureImpactCategory.Declaration,
                SignatureImpactCategory.DirectCall,
                SignatureImpactCategory.DirectCall,
                SignatureImpactCategory.DirectCall,
                SignatureImpactCategory.UncertainCandidate
            ],
            view.Entries.Select(entry => entry.Category).ToArray());
        Assert.Equal("声明", view.Entries[0].CategoryLabel);
        Assert.Equal("直接调用", view.Entries[1].CategoryLabel);
        Assert.Equal("无法确认", view.Entries[4].CategoryLabel);
        Assert.Contains("main.old8:1:9", view.Entries[0].LocationText);
        Assert.Contains("main.old8:18:5", view.Entries[4].LocationText);
        Assert.Contains("参数来自动态调用", view.Entries[4].Detail);
        Assert.False(view.CanApply);
        Assert.Equal("仍有 1 个调用无法确认", view.ApplyDisabledReason);

        var group = Assert.Single(view.Files);
        Assert.Contains("main.old8", group.Header);
        Assert.Contains("5 处", group.Header);
        Assert.Contains("1 处拟修改", group.Header);
        Assert.True(group.HasDiff);
        Assert.Contains("- fun run(times: int)", group.Diff);
        Assert.Contains("+ fun run(count: int)", group.Diff);

        Assert.Null(SignatureImpactPresenter.BuildWorkspaceEdit(result));
    }

    [Fact]
    public void SignatureImpactPresenter_AllowedPreviewBuildsVersionedMultiFileWorkspaceEdit()
    {
        const string mainUri = "file:///fake/main.old8";
        const string utilUri = "file:///fake/util.old8";
        var result = AllowedResult(mainUri, utilUri, mainVersion: 4);

        var view = SignatureImpactPresenter.Present(result, "count");

        Assert.True(view.CanApply);
        Assert.Null(view.ApplyDisabledReason);
        Assert.Equal(2, view.Files.Count);
        Assert.Contains(view.Files, file => file.FileName == "main.old8" && file.DocumentVersion == 4 && file.IsOpen);
        Assert.Contains(view.Files, file => file.FileName == "util.old8" && file.DocumentVersion is null && !file.IsOpen);

        var edit = SignatureImpactPresenter.BuildWorkspaceEdit(result);
        Assert.NotNull(edit);
        Assert.Equal(2, edit!.AffectedFileCount);
        var mainEdit = edit.EffectiveDocumentChanges.Single(change => change.Uri == mainUri);
        Assert.Equal(4, mainEdit.Version);
        Assert.Equal(2, mainEdit.Edits.Count);
        var utilEdit = edit.EffectiveDocumentChanges.Single(change => change.Uri == utilUri);
        Assert.Null(utilEdit.Version);
        Assert.Single(utilEdit.Edits);
        Assert.Equal("count", utilEdit.Edits[0].NewText);

        var blockedPreview = result with
        {
            Preview = result.Preview! with { IsAllowed = false, Reason = "参数是公开导出函数的一部分，不能在此受限改名。" }
        };
        var blockedView = SignatureImpactPresenter.Present(blockedPreview, "count");
        Assert.False(blockedView.CanApply);
        Assert.Contains("公开导出", blockedView.ApplyDisabledReason);
        Assert.Null(SignatureImpactPresenter.BuildWorkspaceEdit(blockedPreview));

        var unnamed = SignatureImpactPresenter.Present(result, null);
        Assert.Equal("count", unnamed.NewName);
    }

    [Fact]
    public void MainViewModel_ChangeSignatureImpact_RequestsPreviewAndAppliesAcrossOpenAndDiskFiles()
    {
        RunOnSingleThreadContext(async () =>
        {
            var dir = Directory.CreateTempSubdirectory("old8-ide-signature-impact-").FullName;
            try
            {
                var mainFile = Path.Combine(dir, "main.old8");
                var utilFile = Path.Combine(dir, "util.old8");
                await File.WriteAllTextAsync(mainFile, "fun run(times: int) { return times }\nPrintLine(run(1))\n");
                await File.WriteAllTextAsync(utilFile, "PrintLine(times)\n");
                var gateway = new TestLspFeatureGateway();
                await using var vm = new MainViewModel(null, gateway);
                var tab = new DocumentTabViewModel(
                    mainFile,
                    "fun run(times: int) { return times }\nPrintLine(run(1))\n");
                vm.OpenTabs.Add(tab);
                vm.ActiveTab = tab;
                var mainUri = LspClient.ToDocumentUri(mainFile);
                var utilUri = LspClient.ToDocumentUri(utilFile);
                var result = AllowedResult(mainUri, utilUri, tab.DocumentVersion);

                (string Path, int Line, int Character, string? Parameter, string? NewName)? captured = null;
                gateway.ChangeSignatureImpact = (path, line, character, parameter, newName, _) =>
                {
                    captured = (path, line, character, parameter, newName);
                    return Task.FromResult<LspChangeSignatureImpactResult?>(result);
                };

                var response = await vm.RequestChangeSignatureImpactAsync(0, 6, "times", "count");

                Assert.NotNull(response);
                Assert.Equal((mainFile, 0, 6, "times", "count"), captured);
                Assert.Equal("count", response!.Preview!.NewName);
                Assert.Equal(tab.DocumentVersion, response.Preview.Files!.Single(file => file.Uri == mainUri).DocumentVersion);

                var previews = new List<WorkspaceEditPreviewItem>();
                vm.ConfirmWorkspaceEditAsync = items =>
                {
                    previews.AddRange(items);
                    return Task.FromResult(true);
                };

                Assert.True(await vm.ApplyChangeSignatureImpactAsync(response));

                Assert.Equal("fun run(count: int) { return count }\nPrintLine(run(1))\n", tab.Document.Text);
                Assert.True(tab.IsDirty);
                Assert.Equal("PrintLine(count)\n", await File.ReadAllTextAsync(utilFile));
                Assert.Equal(2, previews.Count);
                Assert.Contains("已应用参数改名", vm.StatusBarMessage);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }

    [Fact]
    public void MainViewModel_ChangeSignatureImpact_WholeGroupInvalidatedWhenTargetChangesBeforeApply()
    {
        RunOnSingleThreadContext(async () =>
        {
            var dir = Directory.CreateTempSubdirectory("old8-ide-signature-conflict-").FullName;
            try
            {
                var mainFile = Path.Combine(dir, "main.old8");
                var utilFile = Path.Combine(dir, "util.old8");
                await File.WriteAllTextAsync(mainFile, "fun run(times: int) { return times }\nPrintLine(run(1))\n");
                await File.WriteAllTextAsync(utilFile, "PrintLine(times)\n");
                await using var vm = new MainViewModel();
                var tab = new DocumentTabViewModel(
                    mainFile,
                    "fun run(times: int) { return times }\nPrintLine(run(1))\n");
                vm.OpenTabs.Add(tab);
                vm.ActiveTab = tab;
                var mainUri = LspClient.ToDocumentUri(mainFile);
                var utilUri = LspClient.ToDocumentUri(utilFile);
                var result = AllowedResult(mainUri, utilUri, tab.DocumentVersion);
                vm.ConfirmWorkspaceEditAsync = _ => Task.FromResult(true);

                tab.Document.Insert(tab.Document.TextLength, "\n// 用户在预览后继续编辑\n");
                vm.OnActiveDocumentTextChanged(tab);

                Assert.False(await vm.ApplyChangeSignatureImpactAsync(result));

                Assert.True(vm.LastWorkspaceEditResult!.Conflict);
                Assert.Contains("版本冲突", vm.LastWorkspaceEditResult.Message);
                Assert.Contains("main.old8", vm.LastWorkspaceEditResult.Message);
                Assert.Equal("fun run(times: int) { return times }\nPrintLine(run(1))\n\n// 用户在预览后继续编辑\n", tab.Document.Text);
                Assert.Equal("PrintLine(times)\n", await File.ReadAllTextAsync(utilFile));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }

    [Fact]
    public void MainViewModel_ChangeSignatureImpact_BlockedResultRefusesApplyWithoutWriting()
    {
        RunOnSingleThreadContext(async () =>
        {
            var dir = Directory.CreateTempSubdirectory("old8-ide-signature-blocked-").FullName;
            try
            {
                var mainFile = Path.Combine(dir, "main.old8");
                await File.WriteAllTextAsync(mainFile, "fun run(times: int) { return times }\n");
                await using var vm = new MainViewModel();
                var result = BlockedScenarioSixResult(LspClient.ToDocumentUri(mainFile));

                Assert.False(await vm.ApplyChangeSignatureImpactAsync(result));
                Assert.Equal("仍有 1 个调用无法确认", vm.StatusBarMessage);
                Assert.Equal("fun run(times: int) { return times }\n", await File.ReadAllTextAsync(mainFile));
                Assert.Null(vm.LastWorkspaceEditResult);

                Assert.False(await vm.ApplyChangeSignatureImpactAsync(null));
                Assert.Contains("缺少签名影响预览", vm.StatusBarMessage);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }
}
