using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Tests.Integration.Ide;

/// <summary>
/// 桌面 IDE 快捷键预设的视图模型层验收：预设切换持久化、切换前差异清单、
/// 设置页按键/动作查找与禁用原因、全部保存的冲突中断语义、F5 状态解析、新命令入口与诊断导航。
/// </summary>
public class IdeShortcutViewModelTests
{
    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "old8lang-ide-shortcuts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string CreateTempSettingsPath()
    {
        var dir = CreateTempDir();
        return Path.Combine(dir, "settings.json");
    }

    [Fact]
    public void MainViewModel_DefaultPresetIsVSCode_AndSwitchingUpdatesHintsAndPersists()
    {
        var path = CreateTempSettingsPath();
        var dir = Path.GetDirectoryName(path)!;
        try
        {
            var store = new IdeSettingsStore(path);
            var vm = new MainViewModel(store);
            var platform = ShortcutFormatting.DetectCurrentPlatform();
            var table = ShortcutBindingTable.Default;

            Assert.Equal(ShortcutPreset.VSCode, vm.ShortcutPreset);
            Assert.Equal(
                table.GetHint(IdeCommandRegistry.SearchCommands, ShortcutPreset.VSCode, platform),
                vm.GetShortcutHint(IdeCommandRegistry.SearchCommands));
            var vscodeSearchHint = table.GetHint(IdeCommandRegistry.SearchEverywhere, ShortcutPreset.VSCode, platform);
            Assert.Equal(vscodeSearchHint, vm.GetShortcutHint(IdeCommandRegistry.SearchEverywhere));
            Assert.NotEqual("双 Shift", vscodeSearchHint);
            Assert.NotEqual("双 Shift", vm.GetShortcutHint(IdeCommandRegistry.EditFind));
            Assert.Contains(table.GetHint(IdeCommandRegistry.RunStart, ShortcutPreset.VSCode, platform)!, vm.RunTooltip);
            Assert.Contains(table.GetHint(IdeCommandRegistry.BuildStart, ShortcutPreset.VSCode, platform)!, vm.BuildMenuHeader);
            Assert.Contains(table.GetHint(IdeCommandRegistry.AppOpenSettings, ShortcutPreset.VSCode, platform)!, vm.SettingsTooltip);
            Assert.Equal(
                table.GetHint(IdeCommandRegistry.FileSaveAll, ShortcutPreset.VSCode, platform),
                vm.GetShortcutHint(IdeCommandRegistry.FileSaveAll));
            Assert.Equal(
                table.GetHint(IdeCommandRegistry.EditFind, ShortcutPreset.VSCode, platform),
                vm.GetShortcutHint(IdeCommandRegistry.EditFind));

            vm.ShortcutPreset = ShortcutPreset.VS;

            Assert.Equal(
                ShortcutPreset.VS,
                store.Load().Settings.Navigation.ShortcutPreset);
            Assert.Equal("Ctrl+Shift+S", vm.GetShortcutHint(IdeCommandRegistry.FileSaveAll));
            Assert.Equal("Ctrl+T", vm.GetShortcutHint(IdeCommandRegistry.SearchEverywhere));
            Assert.Equal("Ctrl+K, Ctrl+C", vm.GetShortcutHint(IdeCommandRegistry.EditCommentLines));
            Assert.Equal("Ctrl+F", vm.GetShortcutHint(IdeCommandRegistry.EditFind));
            Assert.Equal("F5", vm.GetShortcutHint(IdeCommandRegistry.DebugStart));
            Assert.Equal("F5", vm.GetShortcutHint(IdeCommandRegistry.DebugContinue));
            Assert.Contains("Ctrl+T", vm.UnifiedSearchTooltip);
            Assert.Contains("Ctrl+F5", vm.RunTooltip);
            Assert.Contains("Ctrl+Shift+B", vm.BuildMenuHeader);
            Assert.Contains("F5", vm.DebugMenuHeader);

            vm.ShortcutPreset = ShortcutPreset.VSCode;

            Assert.Equal(
                ShortcutPreset.VSCode,
                store.Load().Settings.Navigation.ShortcutPreset);
            Assert.Equal(vscodeSearchHint, vm.GetShortcutHint(IdeCommandRegistry.SearchEverywhere));
            Assert.Equal(
                table.GetHint(IdeCommandRegistry.FileSaveAll, ShortcutPreset.VSCode, platform),
                vm.GetShortcutHint(IdeCommandRegistry.FileSaveAll));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ShortcutBindingTable_PlatformAliasesExposeCrossPlatformKeysAndDoubleShift()
    {
        var table = ShortcutBindingTable.Default;
        foreach (var platform in new[] { IdePlatform.MacOs, IdePlatform.Windows, IdePlatform.Linux })
        {
            var saveAlias = table.GetPlatformAliasText(IdeCommandRegistry.FileSave, ShortcutPreset.VSCode, platform);
            Assert.NotNull(saveAlias);
            Assert.True(saveAlias.Contains("Cmd+S") || saveAlias.Contains("Ctrl+S"));

            var closeAlias = table.GetPlatformAliasText(IdeCommandRegistry.FileCloseTab, ShortcutPreset.VSCode, platform);
            Assert.NotNull(closeAlias);
            Assert.True(closeAlias.Contains("Cmd+W") || closeAlias.Contains("Ctrl+F4") || closeAlias.Contains("Ctrl+W"));

            var paletteAlias = table.GetPlatformAliasText(IdeCommandRegistry.SearchCommands, ShortcutPreset.VSCode, platform);
            Assert.NotNull(paletteAlias);
            Assert.True(paletteAlias.Contains("Cmd+Shift+P") || paletteAlias.Contains("Ctrl+Shift+P"));

            // 两种预设下双 Shift 仍作为统一搜索的 IDE 扩展别名展示
            Assert.Contains("双 Shift",
                table.GetPlatformAliasText(IdeCommandRegistry.SearchEverywhere, ShortcutPreset.VSCode, platform));
            Assert.Contains("双 Shift",
                table.GetPlatformAliasText(IdeCommandRegistry.SearchEverywhere, ShortcutPreset.VS, platform));
        }

        // VS Code macOS 主提示 Cmd，其它平台为 Ctrl；VS 预设所有平台均为物理 Ctrl，互不混入旧 Cmd 别名
        var vscodeMacAlias = table.GetPlatformAliasText(IdeCommandRegistry.SearchCommands, ShortcutPreset.VSCode, IdePlatform.MacOs);
        Assert.NotNull(vscodeMacAlias);
        Assert.Contains("Ctrl+Shift+P", vscodeMacAlias);
        var vscodeWindowsAlias = table.GetPlatformAliasText(IdeCommandRegistry.SearchCommands, ShortcutPreset.VSCode, IdePlatform.Windows);
        Assert.NotNull(vscodeWindowsAlias);
        Assert.Contains("Cmd+Shift+P", vscodeWindowsAlias);
        Assert.Null(table.GetPlatformAliasText(IdeCommandRegistry.SearchCommands, ShortcutPreset.VS, IdePlatform.MacOs));
        Assert.Null(table.GetPlatformAliasText(IdeCommandRegistry.RunStart, ShortcutPreset.VS, IdePlatform.MacOs));

        // VS 预设下另存为按官方默认未绑定，不再保留旧 macOS Cmd+Shift+S 别名
        Assert.Null(table.GetPlatformAliasText(IdeCommandRegistry.FileSaveAs, ShortcutPreset.VS, IdePlatform.Windows));
        Assert.Null(table.GetPlatformAliasText(IdeCommandRegistry.FileSaveAs, ShortcutPreset.VS, IdePlatform.MacOs));
    }

    [Fact]
    public void SettingsViewModel_ListsChangedKeysBeforePresetSwitch_AndAppliesOrCancels()
    {
        var path = CreateTempSettingsPath();
        var dir = Path.GetDirectoryName(path)!;
        try
        {
            var store = new IdeSettingsStore(path);
            var vm = new MainViewModel(store);
            var platform = ShortcutFormatting.DetectCurrentPlatform();
            var table = ShortcutBindingTable.Default;

            vm.OpenSettings(SettingsSearchIndex.CategoryNavigation);
            var settings = vm.Settings;
            Assert.True(settings.IsOpen);

            settings.SelectedShortcutPresetChoice =
                settings.ShortcutPresetChoices.Single(c => c.Value == ShortcutPreset.VS);

            // 切换前列出差异；尚未应用，仍保持旧预设
            Assert.True(settings.HasPendingShortcutPresetChange);
            Assert.True(settings.ShowShortcutPresetDiff);
            Assert.True(settings.HasShortcutPresetChanges);
            Assert.False(string.IsNullOrWhiteSpace(settings.ShortcutPresetDiffSummary));
            Assert.Equal(ShortcutPreset.VSCode, vm.ShortcutPreset);
            Assert.Equal(
                table.DiffPresets(
                    ShortcutPreset.VSCode,
                    ShortcutPreset.VS,
                    platform,
                    id => vm.CommandRegistry.Find(id)?.Title ?? id).Count,
                settings.ShortcutPresetChanges.Count);
            var saveAllChange = Assert.Single(settings.ShortcutPresetChanges, c =>
                c.Gesture == "Ctrl+Shift+S" && c.NewCommandId == IdeCommandRegistry.FileSaveAll);
            if (platform == IdePlatform.MacOs)
            {
                Assert.Equal(ShortcutPresetChangeKind.Added, saveAllChange.Kind);
                Assert.Null(saveAllChange.OldCommandId);
            }
            else
            {
                Assert.Equal(ShortcutPresetChangeKind.Changed, saveAllChange.Kind);
                Assert.Equal(IdeCommandRegistry.FileSaveAs, saveAllChange.OldCommandId);
            }

            Assert.Contains(settings.ShortcutPresetChanges, c =>
                c.Kind == ShortcutPresetChangeKind.Added &&
                c.Gesture == "Ctrl+T" &&
                c.NewCommandId == IdeCommandRegistry.SearchEverywhere);
            Assert.Contains(settings.ShortcutPresetChanges, c =>
                c.Kind == ShortcutPresetChangeKind.Added &&
                c.Gesture == "Ctrl+K, Ctrl+D" &&
                c.NewCommandId == IdeCommandRegistry.EditFormat);
            if (platform == IdePlatform.MacOs)
            {
                Assert.Contains(settings.ShortcutPresetChanges, c =>
                    c.Kind == ShortcutPresetChangeKind.Added &&
                    c.Gesture == "Ctrl+K, Ctrl+C" &&
                    c.NewCommandId == IdeCommandRegistry.EditCommentLines);
            }

            settings.ApplyShortcutPreset();

            Assert.Equal(ShortcutPreset.VS, vm.ShortcutPreset);
            Assert.False(settings.HasPendingShortcutPresetChange);
            Assert.False(settings.ShowShortcutPresetDiff);
            Assert.Empty(settings.ShortcutPresetChanges);
            Assert.Equal(
                ShortcutPreset.VS,
                store.Load().Settings.Navigation.ShortcutPreset);
            Assert.Contains(settings.FilteredShortcuts, i =>
                i.CommandId == IdeCommandRegistry.FileSaveAll && i.IsBound && i.Shortcut == "Ctrl+Shift+S");
            Assert.Contains(settings.FilteredShortcuts, i =>
                i.CommandId == ShortcutBindingTable.DebugStartOrContinueCommandId &&
                i.IsBound &&
                i.Shortcut == "F5");
            Assert.Contains(settings.FilteredShortcuts, i =>
                i.CommandId == IdeCommandRegistry.EditCommentLines &&
                i.IsBound &&
                i.Shortcut == "Ctrl+K, Ctrl+C" &&
                i.ScopeDisplay == "编辑器");

            // 取消切换：保持当前预设且清除待确认差异
            settings.SelectedShortcutPresetChoice =
                settings.ShortcutPresetChoices.Single(c => c.Value == ShortcutPreset.VSCode);
            Assert.True(settings.HasPendingShortcutPresetChange);
            Assert.Contains(settings.ShortcutPresetChanges, c =>
                c.Kind == ShortcutPresetChangeKind.Removed &&
                c.Gesture == "Ctrl+T" &&
                c.OldCommandId == IdeCommandRegistry.SearchEverywhere);
            settings.CancelShortcutPreset();
            Assert.False(settings.HasPendingShortcutPresetChange);
            Assert.Equal(ShortcutPreset.VS, vm.ShortcutPreset);
            Assert.Empty(settings.ShortcutPresetChanges);

            // 恢复本页默认会把快捷键预设一并恢复为 VS Code 并持久化
            settings.ResetCurrentCategory();
            Assert.Equal(ShortcutPreset.VSCode, vm.ShortcutPreset);
            Assert.Equal(
                ShortcutPreset.VSCode,
                store.Load().Settings.Navigation.ShortcutPreset);
            Assert.Contains("已恢复", settings.StatusMessage);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void SettingsViewModel_ShortcutReferenceSupportsActionKeySearchPlatformAliasesAndUnboundCommands()
    {
        var path = CreateTempSettingsPath();
        var dir = Path.GetDirectoryName(path)!;
        try
        {
            var store = new IdeSettingsStore(path);
            var vm = new MainViewModel(store);
            vm.OpenSettings(SettingsSearchIndex.CategoryNavigation);
            var settings = vm.Settings;

            // VS Code 默认预设：未绑定命令仍列出、可按动作名查找并显示禁用原因；快捷键条目显示作用域与平台别名
            settings.RefreshShortcutReference();
            var unbound = settings.FilteredShortcuts.Single(i => i.CommandId == IdeCommandRegistry.FileReload);
            Assert.False(unbound.IsBound);
            Assert.Contains("未绑定", unbound.Shortcut);
            Assert.True(unbound.HasDisabledReason);
            Assert.Contains("文档", unbound.DisabledReason);
            Assert.Equal("全局", unbound.ScopeDisplay);

            var saveItem = settings.FilteredShortcuts.Single(i => i.CommandId == IdeCommandRegistry.FileSave);
            Assert.True(saveItem.IsBound);
            Assert.Equal("全局", saveItem.ScopeDisplay);
            Assert.True(saveItem.HasPlatformAliases);
            Assert.Contains("：", saveItem.PlatformAliases);

            // 按动作名查找
            settings.SearchQuery = "查找";
            Assert.True(settings.HasAnySearchMatch);
            Assert.True(settings.IsNavigationSelected);
            Assert.Contains(settings.FilteredShortcuts, i => i.CommandId == IdeCommandRegistry.EditFind);
            Assert.Contains(settings.FilteredShortcuts, i => i.CommandId == IdeCommandRegistry.EditFindReferences);

            // 按按键查找：切到 VS 后 Ctrl+K 能反查到批量注释/取消注释/格式化
            settings.SearchQuery = "";
            settings.SelectedShortcutPresetChoice =
                settings.ShortcutPresetChoices.Single(c => c.Value == ShortcutPreset.VS);
            settings.ApplyShortcutPreset();
            settings.SearchQuery = "Ctrl+K";
            Assert.Contains(settings.FilteredShortcuts, i => i.CommandId == IdeCommandRegistry.EditCommentLines);
            Assert.Contains(settings.FilteredShortcuts, i => i.CommandId == IdeCommandRegistry.EditUncommentLines);
            Assert.Contains(settings.FilteredShortcuts, i => i.CommandId == IdeCommandRegistry.EditFormat);

            settings.SearchQuery = "F5";
            Assert.Contains(settings.FilteredShortcuts, i =>
                i.CommandId == ShortcutBindingTable.DebugStartOrContinueCommandId && i.Shortcut == "F5");

            settings.SearchQuery = "未绑定";
            Assert.Contains(settings.FilteredShortcuts, i => !i.IsBound);

            // 搜索预设名称会展示预设卡片
            settings.SearchQuery = "VS Code";
            Assert.True(settings.HasAnySearchMatch);
            Assert.True(settings.ShowNavShortcutPreset);

            // 设置搜索索引包含快捷键预设条目
            settings.SearchQuery = "预设";
            Assert.True(settings.ShowNavShortcutPreset);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MainViewModel_SaveAllSavesInOrder_AndStopsOnExternalConflictWithoutOverwriting()
    {
        var dir = CreateTempDir();
        try
        {
            var fileA = Path.Combine(dir, "a.old8");
            var fileB = Path.Combine(dir, "b.old8");
            var fileC = Path.Combine(dir, "c.old8");
            await File.WriteAllTextAsync(fileA, "a0");
            await File.WriteAllTextAsync(fileB, "b0");
            await File.WriteAllTextAsync(fileC, "c0");

            var vm = new MainViewModel();
            var tabA = new DocumentTabViewModel(fileA, "a0") { Document = { Text = "a-local" }, IsDirty = true };
            var tabB = new DocumentTabViewModel(fileB, "b0") { Document = { Text = "b-local" }, IsDirty = true };
            var tabC = new DocumentTabViewModel(fileC, "c0") { Document = { Text = "c-local" }, IsDirty = true };
            vm.OpenTabs.Add(tabA);
            vm.OpenTabs.Add(tabB);
            vm.OpenTabs.Add(tabC);
            vm.ActiveTab = tabA;

            // b 在磁盘被外部修改：全部保存必须停在 b，不得覆盖磁盘内容，c 仍为未处理且保持脏
            // 注：这里用同步写盘，避免 await 续体切换线程后触碰 AvaloniaEdit TextDocument 的线程亲和性。
            File.WriteAllText(fileB, "b-external");

            var executed = await vm.ExecuteCommandAsync(IdeCommandRegistry.FileSaveAll);

            Assert.True(executed);
            Assert.Equal("a-local", await File.ReadAllTextAsync(fileA));
            Assert.False(tabA.IsDirty);
            Assert.Equal("b-external", await File.ReadAllTextAsync(fileB));
            Assert.True(tabB.IsDirty);
            Assert.True(tabB.HasExternalConflict);
            Assert.Contains("外部修改", tabB.LocalStatusMessage);
            Assert.Equal("c0", await File.ReadAllTextAsync(fileC));
            Assert.True(tabC.IsDirty);
            Assert.Contains("全部保存已停止", vm.StatusBarMessage);
            Assert.Contains("已保存 1 个文档", vm.StatusBarMessage);
            Assert.Contains("a.old8", vm.StatusBarMessage);
            Assert.Contains("b.old8", vm.StatusBarMessage);
            Assert.Contains("外部修改冲突", vm.StatusBarMessage);
            Assert.Contains("未处理", vm.StatusBarMessage);
            Assert.Contains("c.old8", vm.StatusBarMessage);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MainViewModel_SaveAllCompletesWhenNoConflicts_AndIsDisabledWhenClean()
    {
        var dir = CreateTempDir();
        try
        {
            var cleanVm = new MainViewModel();
            Assert.False(cleanVm.BuildCommandContext().HasUnsavedDocuments);
            Assert.False(await cleanVm.ExecuteCommandAsync(IdeCommandRegistry.FileSaveAll));
            Assert.Contains("没有未保存的文档", cleanVm.StatusBarMessage);

            var fileA = Path.Combine(dir, "a.old8");
            var fileB = Path.Combine(dir, "b.old8");
            await File.WriteAllTextAsync(fileA, "a0");
            await File.WriteAllTextAsync(fileB, "b0");
            var vm = new MainViewModel();
            var tabA = new DocumentTabViewModel(fileA, "a0") { Document = { Text = "a-new" }, IsDirty = true };
            var tabB = new DocumentTabViewModel(fileB, "b0") { Document = { Text = "b-new" }, IsDirty = true };
            vm.OpenTabs.Add(tabA);
            vm.OpenTabs.Add(tabB);
            vm.ActiveTab = tabB;
            Assert.True(vm.BuildCommandContext().HasUnsavedDocuments);

            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.FileSaveAll));

            Assert.Equal("a-new", await File.ReadAllTextAsync(fileA));
            Assert.Equal("b-new", await File.ReadAllTextAsync(fileB));
            Assert.False(tabA.IsDirty);
            Assert.False(tabB.IsDirty);
            Assert.Contains("全部保存完成", vm.StatusBarMessage);
            Assert.Contains("2 个文档", vm.StatusBarMessage);
            Assert.False(vm.BuildCommandContext().HasUnsavedDocuments);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MainViewModel_ExecuteShortcutCommand_ResolvesF5AndReportsDisabledReasons()
    {
        var vm = new MainViewModel();
        var idleContext = vm.BuildCommandContext();
        Assert.Equal(
            IdeCommandRegistry.DebugStart,
            ShortcutBindingTable.ResolveCommandId(ShortcutBindingTable.DebugStartOrContinueCommandId, idleContext));
        Assert.Equal(
            IdeCommandRegistry.DebugStart,
            ShortcutBindingTable.ResolveCommandId(ShortcutBindingTable.DebugStartOrContinueCommandId, idleContext with { IsDebugging = true }));
        Assert.Equal(
            IdeCommandRegistry.DebugContinue,
            ShortcutBindingTable.ResolveCommandId(
                ShortcutBindingTable.DebugStartOrContinueCommandId,
                idleContext with { IsDebugging = true, IsDebugPaused = true, CanDebugContinue = true }));

        var tab = new DocumentTabViewModel("/tmp/old8-f5-test.old8", "PrintLine(1)\n");
        vm.OpenTabs.Add(tab);
        vm.ActiveTab = tab;
        vm.SelectedMode = ExecutionMode.Il;
        var ilContext = vm.BuildCommandContext();
        Assert.True(vm.CommandRegistry.Evaluate(IdeCommandRegistry.DebugStart, ilContext).CanExecute);
        Assert.True(await vm.ExecuteShortcutCommandAsync(ShortcutBindingTable.DebugStartOrContinueCommandId));
        Assert.False(vm.Debug.IsDebugging);
        Assert.Contains("已取消", vm.Debug.StatusText);
        Assert.Contains("IL", vm.Debug.StatusText);
        vm.OpenTabs.Remove(tab);
        vm.ActiveTab = null;

        // 无调试会话时 Shift+F5 不执行且给出原因
        Assert.False(await vm.ExecuteShortcutCommandAsync(IdeCommandRegistry.DebugStop));
        Assert.Contains("没有活动调试会话", vm.StatusBarMessage);

        // F5 在 IL 下绝不落到运行命令，Ctrl+F5 独立映射为 run.start
        Assert.False(await vm.ExecuteShortcutCommandAsync(IdeCommandRegistry.RunStart));
        Assert.Contains("请先打开", vm.StatusBarMessage);

        // VS 预设下 F5 同样进入临时后端选择流程，不因预设而变成 IL 调试或普通运行
        vm.OpenTabs.Add(tab);
        vm.ActiveTab = tab;
        var vsSettings = IdeSettings.CreateDefault();
        vsSettings.Navigation.ShortcutPreset = ShortcutPreset.VS;
        vm.ApplyGlobalSettings(vsSettings, persist: false);
        Assert.True(await vm.ExecuteShortcutCommandAsync(ShortcutBindingTable.DebugStartOrContinueCommandId));
        Assert.False(vm.Debug.IsDebugging);
        Assert.Contains("IL", vm.Debug.StatusText);
        vm.OpenTabs.Remove(tab);
        vm.ActiveTab = null;

        // 未打开文档时查找/注释等源码命令给出原因且不触发事件
        var findRaised = false;
        vm.FindRequested += () => findRaised = true;
        Assert.False(await vm.ExecuteCommandAsync(IdeCommandRegistry.EditFind));
        Assert.Contains("未打开文档", vm.StatusBarMessage);
        Assert.False(findRaised);
    }

    [Fact]
    public async Task MainViewModel_NewCommandHandlersRaiseEventsAndUpdatePanels()
    {
        var dir = CreateTempDir();
        try
        {
            var file = Path.Combine(dir, "main.old8");
            await File.WriteAllTextAsync(file, "func main() { }\n");
            var vm = new MainViewModel();
            var tab = new DocumentTabViewModel(file, "func main() { }\n");
            vm.OpenTabs.Add(tab);
            vm.ActiveTab = tab;

            var find = 0;
            var replace = 0;
            var goToLine = 0;
            var complete = 0;
            var comment = 0;
            var uncomment = 0;
            vm.FindRequested += () => find++;
            vm.ReplaceRequested += () => replace++;
            vm.GoToLineRequested += () => goToLine++;
            vm.CompleteRequested += () => complete++;
            vm.CommentLinesRequested += () => comment++;
            vm.UncommentLinesRequested += () => uncomment++;

            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.EditFind));
            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.EditReplace));
            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.EditGoToLine));
            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.EditComplete));
            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.EditCommentLines));
            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.EditUncommentLines));
            Assert.Equal((1, 1, 1, 1, 1, 1), (find, replace, goToLine, complete, comment, uncomment));

            // 只读文档：查找可用，替换/注释/补全禁用
            tab.IsReadOnly = true;
            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.EditFind));
            Assert.Equal(2, find);
            Assert.False(await vm.ExecuteCommandAsync(IdeCommandRegistry.EditReplace));
            Assert.Contains("只读", vm.StatusBarMessage);
            Assert.False(await vm.ExecuteCommandAsync(IdeCommandRegistry.EditCommentLines));
            Assert.Contains("当前文档不可编辑", vm.StatusBarMessage);
            tab.IsReadOnly = false;

            // 表单视图：不执行源码操作
            tab.IsFormMode = true;
            Assert.False(await vm.ExecuteCommandAsync(IdeCommandRegistry.EditFind));
            Assert.Contains("表单视图", vm.StatusBarMessage);
            Assert.Equal(2, find);
            tab.IsFormMode = false;

            // 视图命令：左栏、底部面板、输出面板、问题面板与设置切换
            Assert.Equal(0, vm.LeftTabIndex);
            Assert.True(vm.IsLeftSidebarVisible);
            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.ViewToggleNavSearch));
            Assert.True(vm.IsLeftSidebarVisible);
            Assert.Equal(2, vm.LeftTabIndex);

            vm.IsBottomDebugAreaVisible = false;
            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.ViewShowOutput));
            Assert.True(vm.IsBottomDebugAreaVisible);
            Assert.Equal(1, vm.BottomTabIndex);
            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.ViewShowProblems));
            Assert.Equal(0, vm.BottomTabIndex);

            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.AppOpenSettings));
            Assert.True(vm.Settings.IsOpen);
            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.AppOpenSettings));
            Assert.False(vm.Settings.IsOpen);

            // 关闭标签页
            Assert.True(await vm.ExecuteCommandAsync(IdeCommandRegistry.FileCloseTab));
            Assert.Empty(vm.OpenTabs);
            Assert.Null(vm.ActiveTab);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MainViewModel_NavigateProblemWrapsAtBoundaries_AndHandlesEmpty()
    {
        var dir = CreateTempDir();
        try
        {
            // 使用不存在的目标文件：JumpToSourceAsync 走“沿用当前标签并发出定位请求”分支，
            // 避免测试线程在 await 续体间切换触碰 AvaloniaEdit TextDocument 的线程亲和性。
            var file1 = Path.Combine(dir, "first.old8");
            var file2 = Path.Combine(dir, "second.old8");
            var current = Path.Combine(dir, "current.txt");
            File.WriteAllText(current, "current\n");

            var vm = new MainViewModel();
            var currentTab = new DocumentTabViewModel(current, "current\n");
            vm.OpenTabs.Add(currentTab);
            vm.ActiveTab = currentTab;
            var locations = new List<(string FilePath, int Line, int Column)>();
            vm.NavigateToLocationRequested += (path, line, column) => locations.Add((path, line, column));

            await vm.NavigateProblemAsync(next: true);
            Assert.Equal("没有问题可定位", vm.StatusBarMessage);
            Assert.Empty(locations);
            Assert.False(vm.BuildCommandContext().HasLocatableProblems);

            vm.Problems.Add(new ProblemItemViewModel("错误", file1, "first.old8", 2, 1, "m1", "test"));
            vm.Problems.Add(new ProblemItemViewModel("警告", file2, "second.old8", 5, 3, "m2", "test"));
            vm.Problems.Add(new ProblemItemViewModel("警告", "", "bad", 0, 0, "bad", "test"));
            Assert.True(vm.BuildCommandContext().HasLocatableProblems);

            await vm.NavigateProblemAsync(next: true);
            Assert.Equal("已定位第 1/2 条：first.old8", vm.StatusBarMessage);
            Assert.Equal((current, 2, 1), locations[^1]);

            await vm.NavigateProblemAsync(next: true);
            Assert.Contains("已定位第 2/2 条", vm.StatusBarMessage);
            Assert.Equal((current, 5, 3), locations[^1]);

            await vm.NavigateProblemAsync(next: true);
            Assert.Contains("末尾", vm.StatusBarMessage);
            Assert.Contains("回绕", vm.StatusBarMessage);
            Assert.Equal((current, 2, 1), locations[^1]);

            await vm.NavigateProblemAsync(next: false);
            Assert.Contains("开头", vm.StatusBarMessage);
            Assert.Contains("回绕", vm.StatusBarMessage);
            Assert.Equal((current, 5, 3), locations[^1]);

            vm.Problems.Clear();
            Assert.False(vm.BuildCommandContext().HasLocatableProblems);
            await vm.NavigateProblemAsync(next: true);
            Assert.Equal("没有问题可定位", vm.StatusBarMessage);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
