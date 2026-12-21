using System.Text.Json;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Tests.Integration.Ide;

/// <summary>Rider 式开发体验纯数据与桌面适配回归：导航栈、请求生命周期、补全/标签、项目检查与九文件预览。</summary>
public class IdeRiderExperienceTests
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

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "old8lang-ide-rider-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void NavigationHistory_BackForwardClearsForwardAndTracksEdits()
    {
        var history = new NavigationHistory(recentLimit: 3);
        var a = new NavigationLocation("/tmp/a.old8", 1, 1);
        var b = new NavigationLocation("/tmp/b.old8", 2, 3, new NavigationSelection(2, 3, 2, 8));
        var c = new NavigationLocation("/tmp/c.old8", 4, 1);

        history.RecordVisit(a);
        history.RecordVisit(b);
        history.RecordVisit(c);
        Assert.Equal(true, history.GoBack(out var back));
        Assert.Equal(b.FilePath, back!.FilePath);
        Assert.Equal(b.Selection, back.Selection);
        Assert.Equal(true, history.GoBack(out back));
        Assert.Equal(a.FilePath, back!.FilePath);
        Assert.Equal(true, history.GoForward(out var forward));
        Assert.Equal(b.FilePath, forward!.FilePath);

        var d = new NavigationLocation("/tmp/d.old8", 9, 2);
        history.RecordVisit(d);
        Assert.Equal(false, history.GoForward(out _));

        history.RecordEdit(a);
        history.RecordEdit(b);
        Assert.Equal(b.FilePath, history.LastEdit!.FilePath);
        history.RecordEdit(a);
        Assert.Equal(a.FilePath, history.LastEdit!.FilePath);
        Assert.Equal(2, history.EditHistory.Count);
        Assert.Equal(true, history.RecentLocations.Count <= 3);
    }

    [Fact]
    public void LspRequestCoordinator_CancelsSupersededRequestsAndRejectsRestartTickets()
    {
        var coordinator = new LspRequestCoordinator();
        var (firstTicket, firstToken) = coordinator.Begin("inlay", "file:///a.old8", 1);
        var (secondTicket, _) = coordinator.Begin("inlay", "file:///a.old8", 2);
        Assert.Equal(true, firstToken.IsCancellationRequested);
        Assert.Equal(false, coordinator.IsCurrent(firstTicket));
        Assert.Equal(true, coordinator.IsCurrent(secondTicket));
        Assert.Equal(false, coordinator.IsValidForVersion(secondTicket, 1));
        Assert.Equal(true, coordinator.IsValidForVersion(secondTicket, 2));

        var (otherFeature, _) = coordinator.Begin("highlight", "file:///a.old8", 2);
        Assert.Equal(true, coordinator.IsCurrent(secondTicket));
        coordinator.Invalidate("inlay", "file:///a.old8");
        Assert.Equal(false, coordinator.IsCurrent(secondTicket));
        Assert.Equal(true, coordinator.IsCurrent(otherFeature));

        coordinator.OnServiceRestarted();
        Assert.Equal(false, coordinator.IsCurrent(otherFeature));
        Assert.Equal(true, coordinator.ServiceGeneration >= 1);
    }

    [Fact]
    public void CompletionOrderingAndInlayComposition_RespectSortTextAndDebugPriority()
    {
        using var detailsDoc = JsonDocument.Parse("{\"detail\":\"(x)\",\"description\":\"函数\"}");
        var item = new LspCompletionItem("foo", Detail: "旧详情",
            LabelDetails: detailsDoc.RootElement.Clone());
        var details = CompletionItemOrdering.ReadLabelDetails(item);
        Assert.Equal("(x)", details.Detail);
        Assert.Equal("函数", details.Description);
        Assert.Equal("(x) · 函数", details.DisplayText);

        var ordered = CompletionItemOrdering.Order([
            new LspCompletionItem("b", SortText: "2"),
            new LspCompletionItem("a", SortText: "1"),
            new LspCompletionItem("c", SortText: "2")
        ]);
        Assert.Equal(["a", "b", "c"], ordered.Select(x => x.Label).ToArray());

        var composed = InlayHintComposer.Compose([
            new InlayLabelEntry(3, "参数: value", false, 1),
            new InlayLabelEntry(3, "类型: text", false, 1),
            new InlayLabelEntry(5, "参数: x", false, 1),
            new InlayLabelEntry(5, "value = 42", true, 100)
        ], 10);
        Assert.Equal(2, composed.Count);
        Assert.Equal("参数: value · 类型: text", composed[0].Label);
        Assert.Equal(true, composed[1].IsDebugValue);
        Assert.Equal("value = 42", composed[1].Label);
    }

    [Fact]
    public void CompletionOrdering_MergesExactDuplicatesButKeepsDistinctSignaturesAndSources()
    {
        using var documentation = JsonDocument.Parse("\"returns text\"");
        var plain = new LspCompletionItem("foo", Kind: 3, Detail: "(x)", InsertText: "foo", SortText: "010_foo");
        var richer = new LspCompletionItem("foo", Kind: 3, Detail: "(x)", InsertText: "foo",
            Documentation: documentation.RootElement.Clone(), SortText: "010_foo");
        var otherSignature = new LspCompletionItem("foo", Kind: 3, Detail: "(y)", InsertText: "foo(y)",
            SortText: "010_foo");
        var otherSource = new LspCompletionItem("foo", Kind: 3, Detail: "(x)", InsertText: "foo",
            SortText: "110_foo");
        var importA = new LspCompletionItem("foo", Kind: 3, Detail: "(x)", InsertText: "foo",
            SortText: "010_foo",
            AdditionalTextEdits: [new LspTextEdit(new LspRange(new LspPosition(0, 0), new LspPosition(0, 0)), "import A\n")]);
        var importB = new LspCompletionItem("foo", Kind: 3, Detail: "(x)", InsertText: "foo",
            SortText: "010_foo",
            AdditionalTextEdits: [new LspTextEdit(new LspRange(new LspPosition(0, 0), new LspPosition(0, 0)), "import B\n")]);

        var ordered = CompletionItemOrdering.Order(
            [plain, otherSource, richer, otherSignature, importA, importB]);

        Assert.Equal(5, ordered.Count);
        Assert.Same(richer, ordered[0]);
        Assert.Same(otherSignature, ordered[1]);
        Assert.Contains(importA, ordered);
        Assert.Contains(importB, ordered);
        Assert.Contains(otherSource, ordered);
    }

    [Fact]
    public void SemanticTokensAndSettings_RespectTogglesAndSearchIndex()
    {
        var token = new LspSemanticToken(0, 0, 3, 12, 0) { TypeName = "function" };
        Assert.Null(SemanticTokenPalette.ResolveColor(token, enabled: false));
        Assert.Equal(SemanticTokenPalette.DefaultColors["function"],
            SemanticTokenPalette.ResolveColor(token, enabled: true));
        Assert.NotNull(SemanticTokenPalette.ResolveColor(token, enabled: true, highContrast: true)); Assert.NotSame(null, SemanticTokenPalette.ResolveColor(token, enabled: true, highContrast: true));

        var editor = new EditorSettings
        {
            ParameterHints = false,
            InferredTypeHints = true,
            CodeLensReferences = false,
            DocumentHighlights = false,
            Folding = false,
            DocumentLinks = false,
            SemanticTokens = false,
            DiagnosticsLevel = "warn"
        }.Normalize();
        Assert.Equal(false, editor.ParameterHints);
        Assert.Equal(true, editor.InferredTypeHints);
        Assert.Equal(false, editor.CodeLensReferences);
        Assert.Equal(false, editor.DocumentHighlights);
        Assert.Equal(false, editor.Folding);
        Assert.Equal(false, editor.DocumentLinks);
        Assert.Equal(false, editor.SemanticTokens);
        Assert.Equal("warning", editor.DiagnosticsLevel);

        Assert.Contains(SettingsSearchIndex.Search("参数"), entry => entry.Id == "editor.parameterHints");
        Assert.Contains(SettingsSearchIndex.Search("semantic"), entry => entry.Id == "editor.semanticTokens");
        Assert.Contains(SettingsSearchIndex.Search("format"), entry => entry.Id == "editor.formatOnSave");
        Assert.Contains(SettingsSearchIndex.Search("诊断"), entry => entry.Id == "editor.diagnosticsLevel");
    }

    [Fact]
    public void ProjectInspectionStore_SuppressesOpenBuffersAndAppliesFilters()
    {
        var root = "/tmp/old8-project";
        var store = new ProjectInspectionStore();
        var result = new LspProjectInspectionResult(
            LspClient.ToDocumentUri(root),
            "run-1",
            "snap-1",
            2,
            "il",
            2000,
            3,
            2,
            0,
            0,
            1,
            3,
            true,
            false,
            [
                new LspProjectInspectionFileIssues(
                    LspClient.ToDocumentUri(Path.Combine(root, "open.old8")),
                    true,
                    [new LspProjectInspectionDiagnostic(
                        new LspRange(new LspPosition(1, 2), new LspPosition(1, 5)), 1, "A1", "old8lang", "open issue")]),
                new LspProjectInspectionFileIssues(
                    LspClient.ToDocumentUri(Path.Combine(root, "disk.old8")),
                    false,
                    [new LspProjectInspectionDiagnostic(
                        new LspRange(new LspPosition(3, 0), new LspPosition(3, 3)), 2, "G2", "old8lang", "disk issue")])
            ],
            [],
            []);
        store.ReplaceRoot(root, result);

        var rootState = store.GetSummary(root);
        Assert.NotNull(rootState); Assert.NotSame(null, rootState);
        Assert.Equal(true, rootState!.IsPartial);
        Assert.Equal(3, rootState.Total);
        Assert.Equal(2, rootState.Analyzed);
        Assert.Equal(0, rootState.Skipped);
        Assert.Contains("部分完成", rootState.Describe("il"));

        var open = Path.Combine(root, "open.old8");
        var disk = Path.Combine(root, "disk.old8");
        var effective = store.GetEffectiveIssues([open]);
        Assert.Single(effective);
        Assert.Equal(disk, effective[0].FilePath);
        Assert.Equal(4, effective[0].Line);
        Assert.Equal(1, effective[0].Column);

        Assert.Equal(true, ProjectInspectionStore.MatchesProblemFilter("错误", "项目检查", disk, "全部", "项目检查", "全部", root));
        Assert.Equal(false, ProjectInspectionStore.MatchesProblemFilter("警告", "项目检查", disk, "错误", "项目检查", "全部", root));
        Assert.Equal(false, ProjectInspectionStore.MatchesProblemFilter("错误", "项目检查", disk, "全部", "语言服务", "全部", root));

        store.RemoveFile(disk);
        Assert.Empty(store.GetEffectiveIssues([open]));
        store.ClearRoot(root);
        Assert.Null(store.GetSummary(root));
    }

    [Fact]
    public void ProjectConfigurationPayload_NormalizesModeAndOmitsEnvironmentValues()
    {
        var payload = ProjectConfigurationPayloadBuilder.Build(
            "/tmp/project",
            "IL",
            parameterHints: false,
            inferredTypes: true,
            codeLensReferences: false,
            rules: new Dictionary<string, string> { ["G2"] = "warning" },
            diagnosticsLevel: "ERROR");
        var json = JsonSerializer.Serialize(payload, ToolingProtocolConstants.JsonOptions);
        using var doc = JsonDocument.Parse(json);
        var project = doc.RootElement.GetProperty("projects")[0];
        Assert.Equal("il", project.GetProperty("mode").GetString());
        Assert.Equal(false, project.GetProperty("parameterHints").GetBoolean());
        Assert.Equal(true, project.GetProperty("inferredTypes").GetBoolean());
        Assert.Equal(false, project.GetProperty("codeLensReferences").GetBoolean());
        Assert.Equal("error", project.GetProperty("diagnosticsLevel").GetString());
        Assert.Equal("warning", project.GetProperty("rules").GetProperty("G2").GetString());
        Assert.DoesNotContain("TOKEN", json, StringComparison.Ordinal);
    }

    [Fact]
    public void WorkspaceEditMultiFilePreview_ShowsNinthDiffAndRejectsExternalChange()
    {
        RunOnSingleThreadContext(async () =>
        {
            var dir = CreateTempDir();
            try
            {
                var files = Enumerable.Range(0, 9)
                    .Select(i => Path.Combine(dir, $"file{i + 1}.old8"))
                    .ToArray();
                for (var i = 0; i < files.Length; i++)
                {
                    File.WriteAllText(files[i], $"line0\nvalue{i}\n");
                }

                var settingsStore = new IdeSettingsStore(Path.Combine(dir, "settings.json"));
                await using var vm = new MainViewModel(settingsStore);
                var changes = files.Select((file, i) => new LspTextDocumentEdit(
                    LspClient.ToDocumentUri(file),
                    null,
                    [new LspTextEdit(new LspRange(new LspPosition(1, 0), new LspPosition(1, 6)), $"VALUE{i}")]))
                    .ToList();
                var edit = new LspWorkspaceEdit(
                    new Dictionary<string, IReadOnlyList<LspTextEdit>>(StringComparer.Ordinal),
                    changes);

                var previews = new List<WorkspaceEditPreviewItem>();
                vm.ConfirmWorkspaceEditAsync = items =>
                {
                    previews.AddRange(items);
                    File.WriteAllText(files[8], "external\nchange\n");
                    return Task.FromResult(true);
                };

                Assert.Equal(false, await vm.ApplyWorkspaceEditSafelyAsync(edit));
                Assert.Equal(true, vm.LastWorkspaceEditResult!.Conflict);
                Assert.Equal(9, previews.Count);
                Assert.Contains(previews, item => item.FilePath.EndsWith("file9.old8", StringComparison.Ordinal));
                Assert.Contains("- value8", previews[8].DiffText, StringComparison.Ordinal);
                Assert.Contains("+ VALUE8", previews[8].DiffText, StringComparison.Ordinal);
                for (var i = 0; i < 8; i++)
                {
                    Assert.Equal($"line0\nvalue{i}\n", File.ReadAllText(files[i]));
                }

                Assert.Equal("external\nchange\n", File.ReadAllText(files[8]));

                File.WriteAllText(files[8], "line0\nvalue8\n");
                previews.Clear();
                vm.ConfirmWorkspaceEditAsync = items =>
                {
                    previews.AddRange(items);
                    return Task.FromResult(true);
                };
                Assert.Equal(true, await vm.ApplyWorkspaceEditSafelyAsync(edit));
                Assert.Equal(9, previews.Count);
                for (var i = 0; i < 9; i++)
                {
                    Assert.Equal($"line0\nVALUE{i}\n", File.ReadAllText(files[i]));
                }
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }

    [Fact]
    public void TestGutterLookup_ReturnsAllCasesOnSameLineWithDistinctCaseIds()
    {
        RunOnSingleThreadContext(async () =>
        {
            var dir = CreateTempDir();
            try
            {
                var settingsStore = new IdeSettingsStore(Path.Combine(dir, "settings.json"));
                await using var vm = new MainViewModel(settingsStore);
                var file = Path.Combine(dir, "demo.old8");
                vm.TestCases.Add(new TestCaseRowViewModel
                {
                    CaseId = "suite-a::case-1",
                    Suite = "suite-a",
                    Name = "same name",
                    FilePath = file,
                    Line = 10,
                    Column = 4,
                    Status = "passed"
                });
                vm.TestCases.Add(new TestCaseRowViewModel
                {
                    CaseId = "suite-b::case-1",
                    Suite = "suite-b",
                    Name = "same name",
                    FilePath = file,
                    Line = 10,
                    Column = 4,
                    Status = "failed"
                });
                vm.TestCases.Add(new TestCaseRowViewModel
                {
                    CaseId = "suite-a::case-2",
                    Suite = "suite-a",
                    Name = "other line",
                    FilePath = file,
                    Line = 11,
                    Column = 4,
                    Status = "未运行"
                });

                var rows = vm.GetTestsForFileLine(file, 10);
                Assert.Equal(2, rows.Count);
                Assert.Equal(2, rows.Select(row => row.CaseId).Distinct().Count());
                Assert.Single(vm.GetTestsForFileLine(file, 11));
                Assert.Empty(vm.GetTestsForFileLine(file, 12));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }

    private static LspHierarchyItem HierarchyItem(string name, string file, int line, int column, string? detail = null)
    {
        var range = new LspRange(new LspPosition(line, column), new LspPosition(line, column + 3));
        return new LspHierarchyItem(name, 12, LspClient.ToDocumentUri(file), range, range, default, detail);
    }

    private static LspRange HierarchyRange(int line, int column, int endColumn) =>
        new(new LspPosition(line, column), new LspPosition(line, endColumn));

    [Fact]
    public void HierarchyTreeBuilder_BuildsBidirectionalEdgesCyclesMultipleSitesAndTypeDirections()
    {
        var a = "/tmp/a.old8";
        var b = "/tmp/b.old8";
        var c = "/tmp/c.old8";
        var rootItem = HierarchyItem("main", a, 2, 4, "func main()");
        var root = HierarchyTreeBuilder.CreateRoot(rootItem, HierarchyKind.Call);
        Assert.Equal("main", root.Label);
        Assert.Equal(a, root.FilePath);
        Assert.Equal(3, root.Line);
        Assert.Equal(5, root.Column);

        var caller = HierarchyItem("caller", b, 4, 1);
        var callee = HierarchyItem("callee", c, 7, 2);
        var incoming = HierarchyTreeBuilder.BuildCallChildren(root, [
            new LspCallHierarchyEdge(caller, [
                HierarchyRange(1, 2, 6),
                HierarchyRange(3, 0, 4),
                HierarchyRange(1, 2, 6)
            ]),
            new LspCallHierarchyEdge(rootItem, [HierarchyRange(9, 1, 5)])
        ], incoming: true);
        Assert.Equal(2, incoming.Count);
        Assert.Equal(HierarchyNodeRole.Caller, incoming[0].Role);
        Assert.Equal("调用者 · caller", incoming[0].Label);
        Assert.Equal("func main()", root.Detail);
        Assert.Equal(2, incoming[0].Line);
        Assert.Equal(3, incoming[0].Column);
        Assert.Equal(2, incoming[0].CallSites.Count);
        Assert.Equal("调用位置 2:3", incoming[0].CallSites[0].Label);
        Assert.Equal(true, incoming[0].Ancestors.Contains(root.Identity));
        Assert.Equal(true, incoming[0].CanExpandHint);
        Assert.Equal(true, incoming[1].IsCycle);
        Assert.Contains("递归", incoming[1].Label);
        Assert.Equal(false, incoming[1].CanExpandHint);

        var outgoing = HierarchyTreeBuilder.BuildCallChildren(root, [
            new LspCallHierarchyEdge(callee, [
                HierarchyRange(12, 3, 8),
                HierarchyRange(20, 0, 2)
            ])
        ], incoming: false);
        Assert.Single(outgoing);
        Assert.Equal(HierarchyNodeRole.Callee, outgoing[0].Role);
        Assert.Equal("被调用者 · callee", outgoing[0].Label);
        Assert.Equal(c, outgoing[0].FilePath);
        Assert.Equal(8, outgoing[0].Line);
        Assert.Equal(3, outgoing[0].Column);
        Assert.Equal(2, outgoing[0].CallSites.Count);
        Assert.Equal(a, outgoing[0].CallSites[0].FilePath);
        Assert.Contains("a.old8", outgoing[0].CallSites[0].Label);

        var baseType = HierarchyItem("Base", b, 0, 2);
        var subType = HierarchyItem("Derived", c, 1, 2);
        var supers = HierarchyTreeBuilder.BuildTypeChildren(root, [baseType, rootItem], supertypes: true);
        Assert.Equal(HierarchyNodeRole.Supertype, supers[0].Role);
        Assert.Equal("父类型 · Base", supers[0].Label);
        Assert.Equal(true, supers[1].IsCycle);
        Assert.Contains("递归", supers[1].Label);
        var subs = HierarchyTreeBuilder.BuildTypeChildren(root, [subType], supertypes: false);
        Assert.Equal(HierarchyNodeRole.Subtype, subs[0].Role);
        Assert.Equal("子类型 · Derived", subs[0].Label);
        Assert.Equal(c, subs[0].FilePath);
        Assert.Equal(2, subs[0].Line);
        Assert.Equal(3, subs[0].Column);
    }

    [Fact]
    public void MainViewModel_Hierarchy_ShowsCallersCalleesAndTypesWithLazyExpansionAndMultiSites()
    {
        RunOnSingleThreadContext(async () =>
        {
            var dir = CreateTempDir();
            try
            {
                var file = Path.Combine(dir, "main.old8");
                await File.WriteAllTextAsync(file, "func main() {\n    caller()\n    callee()\n}\n");
                await using var vm = new MainViewModel();
                var tab = new DocumentTabViewModel(file, await File.ReadAllTextAsync(file))
                {
                    CaretLine = 1,
                    CaretColumn = 6
                };
                vm.OpenTabs.Add(tab);
                vm.ActiveTab = tab;

                var rootItem = HierarchyItem("main", file, 0, 5);
                var callerItem = HierarchyItem("caller", Path.Combine(dir, "caller.old8"), 4, 1);
                var calleeItem = HierarchyItem("callee", Path.Combine(dir, "callee.old8"), 8, 2);
                var baseItem = HierarchyItem("Base", Path.Combine(dir, "base.old8"), 1, 2);
                var derivedItem = HierarchyItem("Derived", Path.Combine(dir, "derived.old8"), 2, 2);
                var incomingCalls = 0;
                var outgoingCalls = 0;
                vm.CallHierarchyPrepareOverride = (path, line, column, _) =>
                {
                    Assert.Equal(file, path);
                    Assert.Equal(0, line);
                    Assert.Equal(5, column);
                    return Task.FromResult<IReadOnlyList<LspHierarchyItem>>([rootItem]);
                };
                vm.IncomingHierarchyOverride = (item, _) =>
                {
                    incomingCalls++;
                    IReadOnlyList<LspCallHierarchyEdge> edges = item.Name == "main"
                        ? [new LspCallHierarchyEdge(callerItem, [
                            HierarchyRange(10, 4, 10),
                            HierarchyRange(15, 0, 10)
                        ])]
                        : [];
                    return Task.FromResult(edges);
                };
                vm.OutgoingHierarchyOverride = (item, _) =>
                {
                    outgoingCalls++;
                    IReadOnlyList<LspCallHierarchyEdge> edges = item.Name == "main"
                        ? [new LspCallHierarchyEdge(calleeItem, [HierarchyRange(2, 4, 10)])]
                        : [];
                    return Task.FromResult(edges);
                };

                await vm.ShowCallHierarchyAsync();
                Assert.Equal(7, vm.BottomTabIndex);
                Assert.Equal(true, vm.IsBottomHierarchySelected);
                Assert.Equal("调用层次", vm.HierarchyTitle);
                var root = Assert.Single(vm.HierarchyRoots);
                Assert.Equal("main", root.Label);
                Assert.Equal(true, root.CanExpand);
                Assert.Contains(root.Children, child => child.IsPlaceholder);

                await vm.ExpandHierarchyNodeAsync(root);
                Assert.Equal(true, root.IsLoaded);
                Assert.Equal(1, incomingCalls);
                Assert.Equal(1, outgoingCalls);
                Assert.Equal(2, root.Children.Count);
                Assert.Equal("调用者 · caller", root.Children[0].Label);
                Assert.Equal("被调用者 · callee", root.Children[1].Label);
                Assert.Equal(2, root.Children[0].Children.Count(child => child.IsOccurrence));
                Assert.Contains(root.Children[0].Children, child => child.Label == "调用位置 11:5");
                Assert.Contains(root.Children[0].Children, child => child.Label == "调用位置 16:1");
                Assert.DoesNotContain(root.Children[1].Children, child => child.IsOccurrence);

                await vm.ExpandHierarchyNodeAsync(root);
                Assert.Equal(1, incomingCalls);
                Assert.Equal(1, outgoingCalls);

                var callerCallsBefore = incomingCalls;
                var outgoingCallsBefore = outgoingCalls;
                await vm.ExpandHierarchyNodeAsync(root.Children[0]);
                Assert.Equal(callerCallsBefore + 1, incomingCalls);
                Assert.Equal(outgoingCallsBefore, outgoingCalls);

                var superCalls = 0;
                vm.TypeHierarchyPrepareOverride = (_, _, _, _) =>
                    Task.FromResult<IReadOnlyList<LspHierarchyItem>>([HierarchyItem("Derived", file, 0, 5)]);
                vm.SupertypesOverride = (item, _) =>
                {
                    superCalls++;
                    return Task.FromResult<IReadOnlyList<LspHierarchyItem>>(
                        item.Name == "Derived" ? [baseItem] : []);
                };
                vm.SubtypesOverride = (_, _) =>
                    Task.FromResult<IReadOnlyList<LspHierarchyItem>>([derivedItem]);

                await vm.ShowTypeHierarchyAsync();
                Assert.Equal("类型层次", vm.HierarchyTitle);
                var typeRoot = Assert.Single(vm.HierarchyRoots);
                await vm.ExpandHierarchyNodeAsync(typeRoot);
                Assert.Equal(1, superCalls);
                Assert.Equal(2, typeRoot.Children.Count);
                Assert.Equal("父类型 · Base", typeRoot.Children[0].Label);
                Assert.Equal("子类型 · Derived", typeRoot.Children[1].Label);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }


    [Fact]
    public void CodeActionMenuBuilder_GroupsActionsAndDistinguishesEmptyStates()
    {
        var groups = CodeActionMenuBuilder.Group([
            new LspCodeAction("修改变量名", "quickfix", new LspWorkspaceEdit(
                new Dictionary<string, IReadOnlyList<LspTextEdit>>(StringComparer.Ordinal), null)),
            new LspCodeAction("提取函数", "refactor.extract", new LspWorkspaceEdit(
                new Dictionary<string, IReadOnlyList<LspTextEdit>>(StringComparer.Ordinal), null)),
            new LspCodeAction("整理导入", "source.organizeImports", new LspWorkspaceEdit(
                new Dictionary<string, IReadOnlyList<LspTextEdit>>(StringComparer.Ordinal), null))
        ]);
        Assert.Equal(["修复当前问题", "重构选区", "文件操作"], groups.Select(group => group.Title).ToArray());
        Assert.Equal("修改变量名", Assert.Single(groups[0].Actions).Title);
        Assert.Equal("提取函数", Assert.Single(groups[1].Actions).Title);
        Assert.Equal("整理导入", Assert.Single(groups[2].Actions).Title);

        var notStarted = CodeActionMenuBuilder.DescribeEmptyState(lspAvailable: false, stillChecking: false);
        var checking = CodeActionMenuBuilder.DescribeEmptyState(lspAvailable: true, stillChecking: true);
        var none = CodeActionMenuBuilder.DescribeEmptyState(lspAvailable: true, stillChecking: false);
        Assert.Contains("未启动", notStarted);
        Assert.Contains("仍在检查", checking);
        Assert.Contains("没有适用", none);
        Assert.NotEqual(notStarted, checking);
        Assert.NotEqual(checking, none);
    }

    [Fact]
    public void CodeActionMenuRequestGate_DiscardsSupersededAndClosedRequests()
    {
        var gate = new CodeActionMenuRequestGate();
        var first = gate.Begin();
        Assert.Equal(true, gate.IsCurrent(first));

        var second = gate.Begin();
        Assert.Equal(false, gate.IsCurrent(first));
        Assert.Equal(true, gate.IsCurrent(second));

        gate.Invalidate();
        Assert.Equal(false, gate.IsCurrent(second));
    }

}
