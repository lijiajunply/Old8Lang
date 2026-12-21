using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeCommandAndSearchTests
{
    [Fact]
    public void CommandRegistry_EvaluatesAvailabilityAndReasonsConsistently()
    {
        var registry = IdeCommandRegistry.CreateDefault();

        var emptyCtx = new IdeCommandContext { IsMacOs = true };
        Assert.Equal(false, registry.Evaluate(IdeCommandRegistry.FileSave, emptyCtx).CanExecute);
        Assert.Equal(false, string.IsNullOrWhiteSpace(registry.Evaluate(IdeCommandRegistry.FileSave, emptyCtx).DisabledReason));
        Assert.Equal(false, registry.Evaluate(IdeCommandRegistry.RunStop, emptyCtx).CanExecute);

        var ilCtx = new IdeCommandContext
        {
            HasActiveDocument = true,
            ActiveDocumentIsOld8 = true,
            IsLspRunning = true,
            IsIlMode = true,
            IsMacOs = false
        };
        var ilDebugStart = registry.Evaluate(IdeCommandRegistry.DebugStart, ilCtx);
        // IL 模式下源码调试命令可用，但只能弹出临时后端选择器；IL 本身仍不可直接源码调试。
        Assert.Equal(true, ilDebugStart.CanExecute);
        Assert.Null(ilDebugStart.DisabledReason);
        var bp = registry.Evaluate(IdeCommandRegistry.DebugToggleBreakpoint, ilCtx);
        Assert.Equal(true, bp.CanExecute);
        Assert.Equal(false, registry.Evaluate(IdeCommandRegistry.DebugToggleBreakpoint,
            ilCtx with { ActiveDocumentIsReadOnly = true }).CanExecute);

        var palette = registry.Find(IdeCommandRegistry.SearchCommands);
        Assert.NotNull(palette); Assert.NotSame(null, palette);
        Assert.Equal("Cmd+Shift+P", palette.GetShortcutHint(isMacOs: true));
        Assert.Equal("Ctrl+Shift+P", palette.GetShortcutHint(isMacOs: false));

        var settingsCmd = registry.Find(IdeCommandRegistry.AppOpenSettings);
        Assert.NotNull(settingsCmd); Assert.NotSame(null, settingsCmd);
        Assert.Equal("Cmd+,", settingsCmd.GetShortcutHint(isMacOs: true));
        Assert.Equal("Ctrl+,", settingsCmd.GetShortcutHint(isMacOs: false));
        Assert.Equal(true, registry.Evaluate(IdeCommandRegistry.AppOpenSettings, emptyCtx).CanExecute);

        var runningCtx = ilCtx with { IsIlMode = false, IsRunning = true };
        Assert.Equal(false, registry.Evaluate(IdeCommandRegistry.RunStart, runningCtx).CanExecute);
        Assert.Equal(true, registry.Evaluate(IdeCommandRegistry.RunStop, runningCtx).CanExecute);
    }

    [Fact]
    public void CommandRegistry_ContextActionsOnlyReturnCurrentlyAvailableRealActions()
    {
        var registry = IdeCommandRegistry.CreateDefault();

        var old8NoLsp = new IdeCommandContext
        {
            HasActiveDocument = true,
            ActiveDocumentIsOld8 = true,
            IsLspRunning = false
        };
        var actionsWithoutLsp = registry.GetContextActions(old8NoLsp).Select(a => a.Descriptor.Id).ToArray();
        Assert.Contains(IdeCommandRegistry.EditToggleComment, actionsWithoutLsp);
        Assert.Contains(IdeCommandRegistry.DebugToggleBreakpoint, actionsWithoutLsp);
        Assert.DoesNotContain(IdeCommandRegistry.EditFormat, actionsWithoutLsp);
        Assert.DoesNotContain(IdeCommandRegistry.EditGoToDefinition, actionsWithoutLsp);

        var envFormCtx = new IdeCommandContext
        {
            HasActiveDocument = true,
            ActiveDocumentIsOld8 = false,
            ActiveDocumentIsFormAvailable = true
        };
        var envActions = registry.GetContextActions(envFormCtx).Select(a => a.Descriptor.Id).ToArray();
        Assert.Contains(IdeCommandRegistry.EditToggleFormMode, envActions);
        Assert.DoesNotContain(IdeCommandRegistry.DebugToggleBreakpoint, envActions);
    }

    [Fact]
    public async Task UnifiedSearch_StaleSlowResultIsDiscardedWhenNewerQueryArrives()
    {
        var registry = IdeCommandRegistry.CreateDefault();
        using var engine = new UnifiedSearchEngine(registry, debounceDelay: TimeSpan.Zero);
        var ctx = new IdeCommandContext { HasWorkspace = true, HasActiveDocument = true, ActiveDocumentIsOld8 = true };
        var slowGate = new TaskCompletionSource<IReadOnlyList<SearchSymbolCandidate>>();

        var slowTask = engine.SearchAsync(
            "slow",
            UnifiedSearchScope.Symbols,
            ctx,
            () => [],
            () => [],
            _ => Task.FromResult<IReadOnlyList<SearchFileCandidate>>([]),
            (_, _) => slowGate.Task,
            skipDebounce: true);

        // 发起更新的查询，应递增序号并取消前一次查询
        var fastResult = await engine.SearchAsync(
            "fast",
            UnifiedSearchScope.Symbols,
            ctx,
            () => [],
            () => [],
            _ => Task.FromResult<IReadOnlyList<SearchFileCandidate>>([]),
            (_, _) => Task.FromResult<IReadOnlyList<SearchSymbolCandidate>>([
                new SearchSymbolCandidate("fastFunc", null, "/a/main.old8", "main.old8", 3, 1, 12)
            ]),
            skipDebounce: true);

        // 模拟旧的慢查询最终才返回结果
        slowGate.SetResult([
            new SearchSymbolCandidate("slowFunc", null, "/a/old.old8", "old.old8", 1, 1, 12)
        ]);
        var staleResult = await slowTask;

        Assert.Null(staleResult);
        Assert.NotNull(fastResult); Assert.NotSame(null, fastResult);
        Assert.Single(fastResult.Items);
        Assert.Equal("fastFunc", fastResult.Items[0].Title);
    }

    [Fact]
    public async Task UnifiedSearch_EmptyQueryShowsRecent_AndServiceErrorSurfacesWarningWithoutBreakingOtherSources()
    {
        var registry = IdeCommandRegistry.CreateDefault();
        using var engine = new UnifiedSearchEngine(registry, debounceDelay: TimeSpan.Zero);
        var ctx = new IdeCommandContext { HasWorkspace = true, HasActiveDocument = true, ActiveDocumentIsOld8 = true };

        var emptyResult = await engine.SearchAsync(
            "",
            UnifiedSearchScope.All,
            ctx,
            () => ["/proj/main.old8"],
            () => [IdeCommandRegistry.ViewToggleDensity],
            _ => Task.FromResult<IReadOnlyList<SearchFileCandidate>>([]),
            (_, _) => Task.FromResult<IReadOnlyList<SearchSymbolCandidate>>([]),
            skipDebounce: true);

        Assert.NotNull(emptyResult); Assert.NotSame(null, emptyResult);
        Assert.Contains(emptyResult.Items, i => i.Kind == UnifiedSearchItemKind.RecentFile && i.Title == "main.old8");
        Assert.Contains(emptyResult.Items, i => i.Kind == UnifiedSearchItemKind.RecentCommand && i.CommandId == IdeCommandRegistry.ViewToggleDensity);

        var partialResult = await engine.SearchAsync(
            "main",
            UnifiedSearchScope.All,
            ctx,
            () => [],
            () => [],
            _ => Task.FromResult<IReadOnlyList<SearchFileCandidate>>([
                new SearchFileCandidate("/proj/main.old8", "main.old8", "main.old8")
            ]),
            (_, _) => Task.FromException<IReadOnlyList<SearchSymbolCandidate>>(new InvalidOperationException("LSP 断开")),
            skipDebounce: true);

        Assert.NotNull(partialResult); Assert.NotSame(null, partialResult);
        Assert.Contains(partialResult.Items, i => i.Kind == UnifiedSearchItemKind.File && i.Title == "main.old8");
        Assert.Equal(false, string.IsNullOrWhiteSpace(partialResult.WarningMessage));
        Assert.Contains("LSP 断开", partialResult.WarningMessage);
    }

    [Fact]
    public void DoubleShiftDetector_RespectsThresholdDisableImeAndOtherKeys()
    {
        var detector = new DoubleShiftDetector(TimeSpan.FromMilliseconds(400));
        var t0 = DateTimeOffset.UtcNow;

        // 正常双击触发
        detector.OnKeyDown(isShiftKey: true, hasOtherModifiers: false, isImeComposing: false, t0);
        Assert.Equal(false, detector.OnKeyUp(isShiftKey: true, isImeComposing: false, t0.AddMilliseconds(40)));
        detector.OnKeyDown(isShiftKey: true, hasOtherModifiers: false, isImeComposing: false, t0.AddMilliseconds(180));
        Assert.Equal(true, detector.OnKeyUp(isShiftKey: true, isImeComposing: false, t0.AddMilliseconds(220)));

        // 第三次点击不应重复触发
        detector.OnKeyDown(isShiftKey: true, hasOtherModifiers: false, isImeComposing: false, t0.AddMilliseconds(300));
        Assert.Equal(false, detector.OnKeyUp(isShiftKey: true, isImeComposing: false, t0.AddMilliseconds(340)));

        // IME 组合输入期间绝不触发
        var t1 = t0.AddSeconds(2);
        detector.OnKeyDown(isShiftKey: true, hasOtherModifiers: false, isImeComposing: true, t1);
        Assert.Equal(false, detector.OnKeyUp(isShiftKey: true, isImeComposing: true, t1.AddMilliseconds(30)));
        detector.OnKeyDown(isShiftKey: true, hasOtherModifiers: false, isImeComposing: true, t1.AddMilliseconds(120));
        Assert.Equal(false, detector.OnKeyUp(isShiftKey: true, isImeComposing: true, t1.AddMilliseconds(150)));

        // 中间按下其他键不触发
        var t2 = t0.AddSeconds(4);
        detector.OnKeyDown(isShiftKey: true, hasOtherModifiers: false, isImeComposing: false, t2);
        detector.OnKeyDown(isShiftKey: false, hasOtherModifiers: false, isImeComposing: false, t2.AddMilliseconds(20));
        Assert.Equal(false, detector.OnKeyUp(isShiftKey: true, isImeComposing: false, t2.AddMilliseconds(40)));
        detector.OnKeyDown(isShiftKey: true, hasOtherModifiers: false, isImeComposing: false, t2.AddMilliseconds(120));
        Assert.Equal(false, detector.OnKeyUp(isShiftKey: true, isImeComposing: false, t2.AddMilliseconds(150)));

        // 关闭开关后不触发
        detector.IsEnabled = false;
        var t3 = t0.AddSeconds(6);
        detector.OnKeyDown(isShiftKey: true, hasOtherModifiers: false, isImeComposing: false, t3);
        Assert.Equal(false, detector.OnKeyUp(isShiftKey: true, isImeComposing: false, t3.AddMilliseconds(30)));
        detector.OnKeyDown(isShiftKey: true, hasOtherModifiers: false, isImeComposing: false, t3.AddMilliseconds(100));
        Assert.Equal(false, detector.OnKeyUp(isShiftKey: true, isImeComposing: false, t3.AddMilliseconds(130)));
    }

    [Fact]
    public void EscapeLayerResolver_ConsumesExactlyOneTopmostLayerPerPress()
    {
        // 所有层叠在一起：只关最顶层（补全/悬停）
        Assert.Equal(EscapeAction.CloseCompletionOrHover, EscapeLayerResolver.Resolve(new EscapeLayerState(
            HasCompletionOrHover: true, HasOpenPopupMenu: true, HasSearchOverlay: true, IsFocusInToolPanel: true, IsFocusInEditor: false)));

        // 补全关掉后：关菜单
        Assert.Equal(EscapeAction.ClosePopupMenu, EscapeLayerResolver.Resolve(new EscapeLayerState(
            HasCompletionOrHover: false, HasOpenPopupMenu: true, HasSearchOverlay: true, IsFocusInToolPanel: true, IsFocusInEditor: false)));

        // 菜单关掉后：优先关设置中心浮层，再关搜索浮层
        Assert.Equal(EscapeAction.CloseSettingsOverlay, EscapeLayerResolver.Resolve(new EscapeLayerState(
            HasCompletionOrHover: false, HasOpenPopupMenu: false, HasSearchOverlay: true, IsFocusInToolPanel: true, IsFocusInEditor: false, HasSettingsOverlay: true)));

        // 设置浮层关掉后：关搜索浮层
        Assert.Equal(EscapeAction.CloseSearchOverlay, EscapeLayerResolver.Resolve(new EscapeLayerState(
            HasCompletionOrHover: false, HasOpenPopupMenu: false, HasSearchOverlay: true, IsFocusInToolPanel: true, IsFocusInEditor: false, HasSettingsOverlay: false)));

        // 搜索关掉后：工具面板焦点回到编辑器
        Assert.Equal(EscapeAction.ReturnFocusToEditor, EscapeLayerResolver.Resolve(new EscapeLayerState(
            HasCompletionOrHover: false, HasOpenPopupMenu: false, HasSearchOverlay: false, IsFocusInToolPanel: true, IsFocusInEditor: false)));

        // 已在编辑器：不消费
        Assert.Equal(EscapeAction.None, EscapeLayerResolver.Resolve(new EscapeLayerState(
            HasCompletionOrHover: false, HasOpenPopupMenu: false, HasSearchOverlay: false, IsFocusInToolPanel: false, IsFocusInEditor: true)));
    }

    [Fact]
    public async Task MainViewModel_ExecutesUnifiedCommandsAndTracksRecentCommands()
    {
        var vm = new MainViewModel();
        Assert.Equal(UiDensity.Standard, vm.DensityPreference);

        var ok = await vm.ExecuteCommandAsync(IdeCommandRegistry.ViewToggleDensity);
        Assert.Equal(true, ok);
        Assert.Equal(UiDensity.Compact, vm.DensityPreference);
        Assert.Contains(IdeCommandRegistry.ViewToggleDensity, vm.RecentCommandIds);

        // IL 模式下调试命令仍可用，实际操作会弹出临时调试后端选择器；
        // 没有选择器时取消启动，不会把 IL 本身当成源码调试后端。
        var tab = new DocumentTabViewModel("/tmp/old8-command-test.old8", "PrintLine(1)\n");
        vm.OpenTabs.Add(tab);
        vm.ActiveTab = tab;
        vm.SelectedMode = ExecutionMode.Il;
        var debugOk = await vm.ExecuteCommandAsync(IdeCommandRegistry.DebugStart);
        Assert.Equal(true, debugOk);
        Assert.Equal(false, vm.Debug.IsDebugging);
        Assert.Contains("已取消", vm.Debug.StatusText);
        Assert.Contains("IL", vm.Debug.StatusText);
        Assert.Contains(IdeCommandRegistry.DebugStart, vm.RecentCommandIds);
        Assert.Equal(false, vm.Debug.DebugMode.Equals("il", StringComparison.OrdinalIgnoreCase));
    }
}
