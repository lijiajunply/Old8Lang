using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;

namespace Old8Lang.Tests.Integration;

/// <summary>
/// 桌面 IDE 快捷键核心验收测试：绑定表、分发器、连续按键、焦点矩阵、设置预设、命令注册表与统一搜索。
/// 对应 changes/2026-12-14-IDE快捷键方案/test.md 的 A / B / C 阶段验收矩阵。
/// </summary>
public class IdeShortcutBindingTests
{
    private static readonly ShortcutPreset[] AllPresets =
        [ShortcutPreset.Old8Lang, ShortcutPreset.VisualStudio];

    private static readonly IdePlatform[] AllPlatforms =
        [IdePlatform.Windows, IdePlatform.Linux, IdePlatform.MacOs];

    private static readonly IdePlatform[] NonMacPlatforms =
        [IdePlatform.Windows, IdePlatform.Linux];

    private const IdeKeyModifiers None = IdeKeyModifiers.None;
    private const IdeKeyModifiers Ctrl = IdeKeyModifiers.Control;
    private const IdeKeyModifiers Shift = IdeKeyModifiers.Shift;
    private const IdeKeyModifiers Alt = IdeKeyModifiers.Alt;
    private const IdeKeyModifiers Cmd = IdeKeyModifiers.Meta;

    private static ShortcutBindingTable Table => ShortcutBindingTable.Default;

    private static IdeCommandRegistry NewRegistry() => IdeCommandRegistry.CreateDefault();

    private static IdeKeyModifiers ModOn(IdePlatform platform) =>
        platform == IdePlatform.MacOs ? Cmd : Ctrl;

    /// <summary>构造具有真实可执行条件的命令上下文；平台显式指定，避免依赖宿主操作系统。</summary>
    private static IdeCommandContext CommandCtx(
        ShortcutPreset preset = ShortcutPreset.Old8Lang,
        IdePlatform platform = IdePlatform.Windows,
        bool hasActiveDocument = true,
        bool isDebugging = false,
        bool canDebugContinue = false,
        bool isIlMode = false,
        bool hasUnsavedDocuments = false,
        bool hasLocatableProblems = false)
    {
        return new IdeCommandContext
        {
            HasActiveDocument = hasActiveDocument,
            ActiveDocumentIsOld8 = hasActiveDocument,
            IsLspRunning = hasActiveDocument,
            HasWorkspace = true,
            IsProjectWorkspace = true,
            IsDebugging = isDebugging,
            IsDebugPaused = canDebugContinue,
            CanDebugContinue = canDebugContinue,
            IsIlMode = isIlMode,
            HasUnsavedDocuments = hasUnsavedDocuments,
            HasLocatableProblems = hasLocatableProblems,
            ShortcutPreset = preset,
            Platform = platform,
            IsMacOs = platform == IdePlatform.MacOs
        };
    }

    private static ShortcutDispatchResult Press(
        ShortcutDispatcher dispatcher,
        IdeKey key,
        IdeKeyModifiers modifiers = None,
        ShortcutPreset preset = ShortcutPreset.Old8Lang,
        IdePlatform platform = IdePlatform.Windows,
        ShortcutFocusKind focus = ShortcutFocusKind.Editor,
        IdeCommandContext? commandContext = null,
        DateTimeOffset? now = null,
        bool repeat = false,
        bool imeKey = false,
        bool isHandled = false,
        bool isImeComposing = false)
    {
        return dispatcher.Dispatch(
            new ShortcutKeyEvent(key, modifiers, repeat, imeKey),
            new ShortcutDispatchContext(
                preset,
                platform,
                focus,
                isHandled,
                isImeComposing,
                commandContext,
                now));
    }

    private static void AssertExecuted(ShortcutDispatchResult result, string expectedCommandId)
    {
        Assert.Equal(ShortcutDispatchKind.Execute, result.Kind);
        Assert.True(result.Handled);
        Assert.Equal(expectedCommandId, result.CommandId);
    }

    private static void AssertPassThrough(ShortcutDispatchResult result)
    {
        Assert.Equal(ShortcutDispatchKind.PassThrough, result.Kind);
        Assert.False(result.Handled);
        Assert.Null(result.CommandId);
    }

    // ---------------------------------------------------------------------
    // A1：两套预设 × 三平台：结构合法、命令存在、提示与分发一致
    // ---------------------------------------------------------------------

    [Fact]
    public void BindingTable_ValidateIsEmpty_AndAllCommandsResolveToRegisteredIds()
    {
        var table = Table;
        Assert.Empty(table.Validate());
        Assert.Equal(
            new[] { ShortcutPreset.Old8Lang, ShortcutPreset.VisualStudio },
            ShortcutBindingTable.SupportedPresets.ToArray());

        var registry = NewRegistry();
        var registeredIds = registry.Commands.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var preset in AllPresets)
        {
            foreach (var platform in AllPlatforms)
            {
                var bindings = table.GetBindings(preset, platform);
                Assert.NotEmpty(bindings);

                foreach (var binding in bindings)
                {
                    Assert.NotEmpty(binding.Steps);
                    Assert.All(binding.Steps, step => Assert.True(step.IsValid));

                    if (binding.CommandId == ShortcutBindingTable.DebugStartOrContinueCommandId)
                    {
                        // 合成命令 F5：按调试状态解析为 debug.start / debug.continue，二者必须在注册表存在
                        var idle = ShortcutBindingTable.ResolveCommandId(
                            binding.CommandId, CommandCtx(preset, platform));
                        var paused = ShortcutBindingTable.ResolveCommandId(
                            binding.CommandId, CommandCtx(preset, platform, canDebugContinue: true));
                        Assert.Equal(IdeCommandRegistry.DebugStart, idle);
                        Assert.Equal(IdeCommandRegistry.DebugContinue, paused);
                        Assert.Contains(idle, registeredIds);
                        Assert.Contains(paused, registeredIds);
                        Assert.NotNull(registry.Find(idle));
                        Assert.NotNull(registry.Find(paused));
                        Assert.Equal(
                            ShortcutBindingTable.DebugStartOrContinueCommandId,
                            ShortcutBindingTable.NormalizeCommandId(IdeCommandRegistry.DebugStart));
                        Assert.Equal(
                            ShortcutBindingTable.DebugStartOrContinueCommandId,
                            ShortcutBindingTable.NormalizeCommandId(IdeCommandRegistry.DebugContinue));
                    }
                    else
                    {
                        Assert.True(
                            registeredIds.Contains(binding.CommandId),
                            $"{preset}/{platform} 的绑定引用了未注册命令：{binding.CommandId}");
                        Assert.NotNull(registry.Find(binding.CommandId));
                    }
                }
            }
        }
    }

    [Fact]
    public void BindingTable_HintsAndDispatcherAgreeForEverySingleStepBinding()
    {
        var table = Table;
        var dispatchCases = 0;

        foreach (var preset in AllPresets)
        {
            foreach (var platform in AllPlatforms)
            {
                var commandCtx = CommandCtx(preset, platform);

                // 每个命令的主提示必须等于绑定展示列表第一项（主键优先），避免提示与分发各说各话
                foreach (var commandId in table.GetBindings(preset, platform)
                             .Select(b => b.CommandId)
                             .Distinct(StringComparer.Ordinal))
                {
                    var displays = table.GetBindingDisplays(commandId, preset, platform);
                    var hint = table.GetHint(commandId, preset, platform);
                    Assert.NotEmpty(displays);
                    Assert.NotNull(hint);
                    Assert.Equal(displays[0].Gesture, hint);
                }

                // 每个单步绑定：在编辑器焦点（Global 与 Editor 作用域都允许）分发必须得到同一命令
                foreach (var binding in table.GetBindings(preset, platform).Where(b => !b.IsSequence))
                {
                    var dispatcher = new ShortcutDispatcher();
                    var gesture = binding.Steps[0];
                    var result = Press(
                        dispatcher,
                        gesture.Key,
                        gesture.Modifiers,
                        preset,
                        platform,
                        ShortcutFocusKind.Editor,
                        commandCtx);

                    var expectedCommandId = binding.CommandId == ShortcutBindingTable.DebugStartOrContinueCommandId
                        ? IdeCommandRegistry.DebugStart
                        : binding.CommandId;
                    AssertExecuted(result, expectedCommandId);
                    Assert.NotNull(result.Binding);
                    Assert.Equal(binding.CommandId, result.Binding!.CommandId);
                    Assert.Equal(binding.DisplayText, result.Binding.DisplayText);
                    dispatchCases++;
                }
            }
        }

        Assert.True(dispatchCases > 0);
    }

    // ---------------------------------------------------------------------
    // A2：F5 四态与精确修饰键匹配
    // ---------------------------------------------------------------------

    [Fact]
    public void F5_DispatchResolvesByDebugState_AndRequiresExactNoModifierMatch()
    {
        var registry = NewRegistry();

        foreach (var preset in AllPresets)
        {
            foreach (var platform in AllPlatforms)
            {
                // 空闲 → debug.start
                var idleCtx = CommandCtx(preset, platform);
                var idle = Press(
                    new ShortcutDispatcher(), IdeKey.F5,
                    preset: preset, platform: platform, commandContext: idleCtx);
                AssertExecuted(idle, IdeCommandRegistry.DebugStart);
                Assert.NotNull(idle.Binding);
                Assert.Equal(ShortcutBindingTable.DebugStartOrContinueCommandId, idle.Binding!.CommandId);
                Assert.True(registry.Evaluate(IdeCommandRegistry.DebugStart, idleCtx).CanExecute);

                // 暂停（CanDebugContinue=true）→ debug.continue
                var pausedCtx = CommandCtx(preset, platform, isDebugging: true, canDebugContinue: true);
                var paused = Press(
                    new ShortcutDispatcher(), IdeKey.F5,
                    preset: preset, platform: platform, commandContext: pausedCtx);
                AssertExecuted(paused, IdeCommandRegistry.DebugContinue);
                Assert.True(registry.Evaluate(IdeCommandRegistry.DebugContinue, pausedCtx).CanExecute);

                // 调试运行中且不可继续 → 仍解析为 debug.start，由注册表禁用并说明“已有调试会话进行中”
                var runningCtx = CommandCtx(preset, platform, isDebugging: true, canDebugContinue: false);
                var running = Press(
                    new ShortcutDispatcher(), IdeKey.F5,
                    preset: preset, platform: platform, commandContext: runningCtx);
                AssertExecuted(running, IdeCommandRegistry.DebugStart);
                var runningAvailability = registry.Evaluate(IdeCommandRegistry.DebugStart, runningCtx);
                Assert.False(runningAvailability.CanExecute);
                Assert.Contains("已有调试会话进行中", runningAvailability.DisabledReason);

                // IL 模式 → 解析为 debug.start，由注册表禁用并提示 IL
                var ilCtx = CommandCtx(preset, platform, isIlMode: true);
                var il = Press(
                    new ShortcutDispatcher(), IdeKey.F5,
                    preset: preset, platform: platform, commandContext: ilCtx);
                AssertExecuted(il, IdeCommandRegistry.DebugStart);
                var ilAvailability = registry.Evaluate(IdeCommandRegistry.DebugStart, ilCtx);
                Assert.False(ilAvailability.CanExecute);
                Assert.Contains("IL", ilAvailability.DisabledReason);
            }
        }

        foreach (var platform in AllPlatforms)
        {
            var oldCtx = CommandCtx(ShortcutPreset.Old8Lang, platform);
            var vsCtx = CommandCtx(ShortcutPreset.VisualStudio, platform);

            // Ctrl+F5：Old8Lang 预设未绑定（不触发调试），Visual Studio 预设执行普通运行
            AssertPassThrough(Press(
                new ShortcutDispatcher(), IdeKey.F5, Ctrl,
                preset: ShortcutPreset.Old8Lang, platform: platform, commandContext: oldCtx));
            var vsRun = Press(
                new ShortcutDispatcher(), IdeKey.F5, Ctrl,
                preset: ShortcutPreset.VisualStudio, platform: platform, commandContext: vsCtx);
            AssertExecuted(vsRun, IdeCommandRegistry.RunStart);

            // Shift+F5：停止调试；无调试会话时注册表禁用并给出合理原因，有会话时可用
            var stop = Press(
                new ShortcutDispatcher(), IdeKey.F5, Shift,
                preset: ShortcutPreset.Old8Lang, platform: platform, commandContext: oldCtx);
            AssertExecuted(stop, IdeCommandRegistry.DebugStop);
            var stopWithoutSession = registry.Evaluate(IdeCommandRegistry.DebugStop, oldCtx);
            Assert.False(stopWithoutSession.CanExecute);
            Assert.False(string.IsNullOrWhiteSpace(stopWithoutSession.DisabledReason));
            Assert.Contains("调试会话", stopWithoutSession.DisabledReason);
            Assert.True(registry.Evaluate(
                IdeCommandRegistry.DebugStop,
                CommandCtx(ShortcutPreset.Old8Lang, platform, isDebugging: true)).CanExecute);

            // Alt+F5 / Ctrl+Alt+F5：不能误触发 F12 或任何其它命令
            AssertPassThrough(Press(
                new ShortcutDispatcher(), IdeKey.F5, Alt,
                preset: ShortcutPreset.Old8Lang, platform: platform, commandContext: oldCtx));
            AssertPassThrough(Press(
                new ShortcutDispatcher(), IdeKey.F5, Ctrl | Alt,
                preset: ShortcutPreset.VisualStudio, platform: platform, commandContext: vsCtx));
        }
    }

    // ---------------------------------------------------------------------
    // A3：Ctrl+Shift+S 矩阵，绝不误保存当前文档
    // ---------------------------------------------------------------------

    [Fact]
    public void CtrlShiftS_NeverSavesCurrentDocument_AndFollowsPresetPlatformMatrix()
    {
        var ctrlShiftS = Ctrl | Shift;

        // Old8Lang：Windows/Linux 与 macOS Ctrl 均保持“另存为”
        foreach (var platform in AllPlatforms)
        {
            var result = Press(
                new ShortcutDispatcher(), IdeKey.S, ctrlShiftS,
                preset: ShortcutPreset.Old8Lang, platform: platform,
                commandContext: CommandCtx(ShortcutPreset.Old8Lang, platform));
            AssertExecuted(result, IdeCommandRegistry.FileSaveAs);
            Assert.NotEqual(IdeCommandRegistry.FileSave, result.CommandId);
        }

        // Visual Studio Windows/Linux：Ctrl+Shift+S 为“全部保存”
        foreach (var platform in NonMacPlatforms)
        {
            var result = Press(
                new ShortcutDispatcher(), IdeKey.S, ctrlShiftS,
                preset: ShortcutPreset.VisualStudio, platform: platform,
                commandContext: CommandCtx(ShortcutPreset.VisualStudio, platform));
            AssertExecuted(result, IdeCommandRegistry.FileSaveAll);
            Assert.NotEqual(IdeCommandRegistry.FileSave, result.CommandId);
        }

        // Visual Studio macOS：Ctrl+Shift+S 全部保存 与 Cmd+Shift+S 另存为 并存
        const IdePlatform mac = IdePlatform.MacOs;
        var macCtrlShiftS = Press(
            new ShortcutDispatcher(), IdeKey.S, ctrlShiftS,
            preset: ShortcutPreset.VisualStudio, platform: mac,
            commandContext: CommandCtx(ShortcutPreset.VisualStudio, mac));
        AssertExecuted(macCtrlShiftS, IdeCommandRegistry.FileSaveAll);
        var macCmdShiftS = Press(
            new ShortcutDispatcher(), IdeKey.S, Cmd | Shift,
            preset: ShortcutPreset.VisualStudio, platform: mac,
            commandContext: CommandCtx(ShortcutPreset.VisualStudio, mac));
        AssertExecuted(macCmdShiftS, IdeCommandRegistry.FileSaveAs);
        Assert.Equal("Ctrl+Shift+S", Table.GetHint(IdeCommandRegistry.FileSaveAll, ShortcutPreset.VisualStudio, mac));
        Assert.Equal("Cmd+Shift+S", Table.GetHint(IdeCommandRegistry.FileSaveAs, ShortcutPreset.VisualStudio, mac));

        // 全矩阵：Ctrl+Shift+S 绝不能降级成保存当前文档；没有脏文档时“全部保存”也不回退
        var registry = NewRegistry();
        foreach (var preset in AllPresets)
        {
            foreach (var platform in AllPlatforms)
            {
                var context = CommandCtx(preset, platform, hasUnsavedDocuments: false);
                var dispatched = Press(
                    new ShortcutDispatcher(), IdeKey.S, ctrlShiftS,
                    preset: preset, platform: platform, commandContext: context);
                Assert.NotEqual(IdeCommandRegistry.FileSave, dispatched.CommandId);

                if (dispatched.CommandId == IdeCommandRegistry.FileSaveAll)
                {
                    var availability = registry.Evaluate(IdeCommandRegistry.FileSaveAll, context);
                    Assert.False(availability.CanExecute);
                    Assert.False(string.IsNullOrWhiteSpace(availability.DisabledReason));
                }
                else
                {
                    Assert.Equal(IdeCommandRegistry.FileSaveAs, dispatched.CommandId);
                }
            }
        }
    }

    // ---------------------------------------------------------------------
    // A4：Alt+F12 不误触发 F12；按住 F5 重复被吞掉
    // ---------------------------------------------------------------------

    [Fact]
    public void AltF12_NeverTriggersF12_AndHeldF5RepeatIsSwallowed()
    {
        foreach (var preset in AllPresets)
        {
            foreach (var platform in AllPlatforms)
            {
                var ctx = CommandCtx(preset, platform);

                // Alt+F12 在两套预设都未绑定，不能触发 F12 或任何命令
                AssertPassThrough(Press(
                    new ShortcutDispatcher(), IdeKey.F12, Alt,
                    preset: preset, platform: platform, commandContext: ctx));

                AssertExecuted(
                    Press(new ShortcutDispatcher(), IdeKey.F12,
                        preset: preset, platform: platform, commandContext: ctx),
                    IdeCommandRegistry.EditGoToDefinition);

                var shiftF12 = Press(
                    new ShortcutDispatcher(), IdeKey.F12, Shift,
                    preset: preset, platform: platform, commandContext: ctx);
                AssertExecuted(shiftF12, IdeCommandRegistry.EditFindReferences);
                Assert.NotEqual(IdeCommandRegistry.EditGoToDefinition, shiftF12.CommandId);
            }
        }

        // 按住 F5：首次 Execute，重复事件 Swallow 且不产生命令；松开后再按仍可执行
        var dispatcher = new ShortcutDispatcher();
        var idleCtx = CommandCtx(ShortcutPreset.Old8Lang, IdePlatform.Windows);
        var firstPress = Press(dispatcher, IdeKey.F5, commandContext: idleCtx);
        AssertExecuted(firstPress, IdeCommandRegistry.DebugStart);

        var repeatPress = Press(dispatcher, IdeKey.F5, commandContext: idleCtx, repeat: true);
        Assert.Equal(ShortcutDispatchKind.Swallow, repeatPress.Kind);
        Assert.True(repeatPress.Handled);
        Assert.Null(repeatPress.CommandId);
        Assert.Null(repeatPress.Binding);

        var pressAfterRepeat = Press(dispatcher, IdeKey.F5, commandContext: idleCtx);
        AssertExecuted(pressAfterRepeat, IdeCommandRegistry.DebugStart);
    }

    // ---------------------------------------------------------------------
    // A5：旧预设（Old8Lang）既有键位与主提示回归
    // ---------------------------------------------------------------------

    [Fact]
    public void LegacyPreset_KeepsExistingKeyBindings_ForWindowsLinuxAndMac()
    {
        const ShortcutPreset legacy = ShortcutPreset.Old8Lang;

        // (命令, 键, 额外修饰键, 是否使用 Mod, macOS 是否保留 Ctrl 别名, Windows/Linux 主提示, macOS 主提示)
        var cases = new (string CommandId, IdeKey Key, IdeKeyModifiers Extra, bool UsesMod, bool MacCtrlAlias, string WinHint, string MacHint)[]
        {
            (IdeCommandRegistry.FileNewProject, IdeKey.N, Shift, true, true, "Ctrl+Shift+N", "Cmd+Shift+N"),
            (IdeCommandRegistry.FileOpen, IdeKey.O, None, true, false, "Ctrl+O", "Cmd+O"),
            (IdeCommandRegistry.FileOpenFolder, IdeKey.O, Shift, true, false, "Ctrl+Shift+O", "Cmd+Shift+O"),
            (IdeCommandRegistry.FileSave, IdeKey.S, None, true, true, "Ctrl+S", "Cmd+S"),
            (IdeCommandRegistry.FileSaveAs, IdeKey.S, Shift, true, true, "Ctrl+Shift+S", "Cmd+Shift+S"),
            (IdeCommandRegistry.FileCloseTab, IdeKey.W, None, true, false, "Ctrl+W", "Cmd+W"),
            (IdeCommandRegistry.AppOpenSettings, IdeKey.Comma, None, true, true, "Ctrl+,", "Cmd+,"),
            (IdeCommandRegistry.SearchCommands, IdeKey.P, Shift, true, true, "Ctrl+Shift+P", "Cmd+Shift+P"),
            (IdeCommandRegistry.EditContextActions, IdeKey.Enter, Alt, false, false, "Alt+Enter", "Alt+Enter"),
            (IdeCommandRegistry.EditToggleComment, IdeKey.Slash, None, true, true, "Ctrl+/", "Cmd+/"),
            (IdeCommandRegistry.EditComplete, IdeKey.Space, Ctrl, false, false, "Ctrl+Space", "Ctrl+Space"),
            (IdeCommandRegistry.EditGoToDefinition, IdeKey.F12, None, false, false, "F12", "F12"),
            (IdeCommandRegistry.EditFindReferences, IdeKey.F12, Shift, false, false, "Shift+F12", "Shift+F12"),
            (IdeCommandRegistry.EditRename, IdeKey.F2, None, false, false, "F2", "F2"),
            (IdeCommandRegistry.ViewToggleBottomArea, IdeKey.Y, Shift, true, false, "Ctrl+Shift+Y", "Cmd+Shift+Y"),
            (IdeCommandRegistry.RunStart, IdeKey.R, None, true, false, "Ctrl+R", "Cmd+R"),
            (IdeCommandRegistry.RunStop, IdeKey.Period, None, true, false, "Ctrl+.", "Cmd+."),
            (IdeCommandRegistry.BuildStart, IdeKey.B, None, true, false, "Ctrl+B", "Cmd+B"),
            (IdeCommandRegistry.DebugToggleBreakpoint, IdeKey.F9, None, false, false, "F9", "F9"),
            (IdeCommandRegistry.DebugStepOver, IdeKey.F10, None, false, false, "F10", "F10"),
            (IdeCommandRegistry.DebugStepIn, IdeKey.F11, None, false, false, "F11", "F11"),
            (IdeCommandRegistry.DebugStepOut, IdeKey.F11, Shift, false, false, "Shift+F11", "Shift+F11")
        };

        foreach (var platform in AllPlatforms)
        {
            var isMac = platform == IdePlatform.MacOs;
            var ctx = CommandCtx(legacy, platform);

            foreach (var (commandId, key, extra, usesMod, macCtrlAlias, winHint, macHint) in cases)
            {
                var expectedHint = isMac ? macHint : winHint;
                Assert.Equal(expectedHint, Table.GetHint(commandId, legacy, platform));

                var modifiers = (usesMod ? ModOn(platform) : None) | extra;
                var dispatched = Press(
                    new ShortcutDispatcher(), key, modifiers,
                    preset: legacy, platform: platform, commandContext: ctx);
                AssertExecuted(dispatched, commandId);

                if (!isMac || !usesMod)
                {
                    continue;
                }

                // 旧实现仅对 Control || Meta 混用的键保留 Ctrl 别名；纯 Cmd 语义的键不应被 Ctrl 误触发
                var ctrlAlias = Press(
                    new ShortcutDispatcher(), key, Ctrl | extra,
                    preset: legacy, platform: platform, commandContext: ctx);
                if (macCtrlAlias)
                {
                    AssertExecuted(ctrlAlias, commandId);
                }
                else
                {
                    AssertPassThrough(ctrlAlias);
                }
            }
        }

        // 重点回归：macOS 原生 Cmd 键位仍可用，主提示保持 Cmd
        Assert.Equal("Cmd+W", Table.GetHint(IdeCommandRegistry.FileCloseTab, legacy, IdePlatform.MacOs));
        Assert.Equal("Cmd+Shift+S", Table.GetHint(IdeCommandRegistry.FileSaveAs, legacy, IdePlatform.MacOs));
        Assert.Equal("Cmd+R", Table.GetHint(IdeCommandRegistry.RunStart, legacy, IdePlatform.MacOs));
        Assert.Equal("Cmd+B", Table.GetHint(IdeCommandRegistry.BuildStart, legacy, IdePlatform.MacOs));
        Assert.Equal("Cmd+Shift+N", Table.GetHint(IdeCommandRegistry.FileNewProject, legacy, IdePlatform.MacOs));
        Assert.Equal("Cmd+O", Table.GetHint(IdeCommandRegistry.FileOpen, legacy, IdePlatform.MacOs));
        Assert.Equal("Alt+Enter", Table.GetHint(IdeCommandRegistry.EditContextActions, legacy, IdePlatform.MacOs));
        Assert.Equal("Ctrl+Space", Table.GetHint(IdeCommandRegistry.EditComplete, legacy, IdePlatform.MacOs));
    }

    [Fact]
    public void LegacyPreset_DigitKeyShortcuts_DispatchNavAndHintsUseDigitKeys()
    {
        const ShortcutPreset legacy = ShortcutPreset.Old8Lang;

        // 分发：Mod+1..4 以及 Mod+0 / Mod+Alt+0 仍映射到既有导航、侧栏与检查器命令
        var dispatchCases = new (IdeKey Key, IdeKeyModifiers Extra, bool MacCtrlAlias, string CommandId)[]
        {
            (IdeKey.D1, None, true, IdeCommandRegistry.ViewToggleNavFiles),
            (IdeKey.D2, None, true, IdeCommandRegistry.ViewToggleNavOutline),
            (IdeKey.D3, None, true, IdeCommandRegistry.ViewToggleNavSearch),
            (IdeKey.D4, None, true, IdeCommandRegistry.ViewToggleNavDebug),
            (IdeKey.D0, None, false, IdeCommandRegistry.ViewToggleLeftSidebar),
            (IdeKey.D0, Alt, false, IdeCommandRegistry.ViewToggleRightInspector)
        };

        foreach (var platform in AllPlatforms)
        {
            var isMac = platform == IdePlatform.MacOs;
            var ctx = CommandCtx(legacy, platform);

            foreach (var (key, extra, macCtrlAlias, commandId) in dispatchCases)
            {
                var modifiers = ModOn(platform) | extra;
                AssertExecuted(
                    Press(
                        new ShortcutDispatcher(), key, modifiers,
                        preset: legacy, platform: platform, commandContext: ctx),
                    commandId);

                if (!isMac)
                {
                    continue;
                }

                // 仅 Mod+1..4 保留 macOS 的 Ctrl 别名；Mod+0、Mod+Alt+0 在 macOS 只有 Cmd 语义
                var ctrlAlias = Press(
                    new ShortcutDispatcher(), key, Ctrl | extra,
                    preset: legacy, platform: platform, commandContext: ctx);
                if (macCtrlAlias)
                {
                    AssertExecuted(ctrlAlias, commandId);
                }
                else
                {
                    AssertPassThrough(ctrlAlias);
                }
            }
        }

        // 主提示：数字键必须显示为 1..4 / 0（旧文档 Cmd+1 ~ Cmd+4 / Ctrl+1 ~ Ctrl+4），不能显示成 D1 / D0
        Assert.Equal("Ctrl+1", Table.GetHint(IdeCommandRegistry.ViewToggleNavFiles, legacy, IdePlatform.Windows));
        Assert.Equal("Ctrl+2", Table.GetHint(IdeCommandRegistry.ViewToggleNavOutline, legacy, IdePlatform.Linux));
        Assert.Equal("Ctrl+3", Table.GetHint(IdeCommandRegistry.ViewToggleNavSearch, legacy, IdePlatform.Windows));
        Assert.Equal("Ctrl+4", Table.GetHint(IdeCommandRegistry.ViewToggleNavDebug, legacy, IdePlatform.Linux));
        Assert.Equal("Ctrl+0", Table.GetHint(IdeCommandRegistry.ViewToggleLeftSidebar, legacy, IdePlatform.Windows));
        Assert.Equal("Ctrl+Alt+0", Table.GetHint(IdeCommandRegistry.ViewToggleRightInspector, legacy, IdePlatform.Windows));

        Assert.Equal("Cmd+1", Table.GetHint(IdeCommandRegistry.ViewToggleNavFiles, legacy, IdePlatform.MacOs));
        Assert.Equal("Cmd+2", Table.GetHint(IdeCommandRegistry.ViewToggleNavOutline, legacy, IdePlatform.MacOs));
        Assert.Equal("Cmd+3", Table.GetHint(IdeCommandRegistry.ViewToggleNavSearch, legacy, IdePlatform.MacOs));
        Assert.Equal("Cmd+4", Table.GetHint(IdeCommandRegistry.ViewToggleNavDebug, legacy, IdePlatform.MacOs));
        Assert.Equal("Cmd+0", Table.GetHint(IdeCommandRegistry.ViewToggleLeftSidebar, legacy, IdePlatform.MacOs));
        Assert.Equal("Cmd+Alt+0", Table.GetHint(IdeCommandRegistry.ViewToggleRightInspector, legacy, IdePlatform.MacOs));
    }

    // ---------------------------------------------------------------------
    // A6：焦点矩阵
    // ---------------------------------------------------------------------

    [Fact]
    public void FocusMatrix_PopupOverlayTextInputUiControlEditor_AllowOnlyExpectedScopes()
    {
        const ShortcutPreset vs = ShortcutPreset.VisualStudio;
        const IdePlatform win = IdePlatform.Windows;
        var vsCtx = CommandCtx(vs, win);

        var gestures = new (IdeKey Key, IdeKeyModifiers Mods)[]
        {
            (IdeKey.S, Ctrl),       // 全局：file.save
            (IdeKey.Comma, Ctrl),   // 全局：app.openSettings
            (IdeKey.F5, None),      // 全局：F5 调试启动
            (IdeKey.Enter, Alt),    // 全局：edit.contextActions
            (IdeKey.F12, None),     // 源码：edit.goToDefinition
            (IdeKey.Slash, Ctrl),   // 源码：edit.toggleComment
            (IdeKey.Space, Ctrl),   // 源码：edit.complete
            (IdeKey.K, Ctrl),       // 源码序列前缀：Ctrl+K
            (IdeKey.C, None)        // 普通字符
        };

        // Popup（弹窗 / 补全等优先处理）：一律 PassThrough，不执行、不进入序列等待
        foreach (var (key, mods) in gestures)
        {
            var dispatcher = new ShortcutDispatcher();
            var result = Press(
                dispatcher, key, mods,
                preset: vs, platform: win, focus: ShortcutFocusKind.Popup, commandContext: vsCtx);
            AssertPassThrough(result);
            Assert.False(dispatcher.HasPendingSequence);
        }

        // Overlay（设置 / 搜索浮层）：仅 Ctrl+, 打开设置；其余全局与源码命令均 PassThrough
        foreach (var (key, mods) in gestures)
        {
            var dispatcher = new ShortcutDispatcher();
            var result = Press(
                dispatcher, key, mods,
                preset: vs, platform: win, focus: ShortcutFocusKind.Overlay, commandContext: vsCtx);
            if (key == IdeKey.Comma && mods == Ctrl)
            {
                AssertExecuted(result, IdeCommandRegistry.AppOpenSettings);
            }
            else
            {
                AssertPassThrough(result);
                Assert.False(dispatcher.HasPendingSequence);
            }
        }

        // macOS 浮层下既有 Ctrl+, 别名同样只打开设置
        var macOverlay = Press(
            new ShortcutDispatcher(), IdeKey.Comma, Ctrl,
            preset: vs, platform: IdePlatform.MacOs, focus: ShortcutFocusKind.Overlay,
            commandContext: CommandCtx(vs, IdePlatform.MacOs));
        AssertExecuted(macOverlay, IdeCommandRegistry.AppOpenSettings);

        // TextInput / UiControl（搜索框、终端输入、表单等）：只执行全局命令；
        // 源码命令与 Ctrl+K 序列均 PassThrough，且不进入序列等待
        foreach (var focus in new[] { ShortcutFocusKind.TextInput, ShortcutFocusKind.UiControl })
        {
            foreach (var (key, mods) in gestures)
            {
                var dispatcher = new ShortcutDispatcher();
                var result = Press(
                    dispatcher, key, mods,
                    preset: vs, platform: win, focus: focus, commandContext: vsCtx);

                var expectedGlobalCommand = key switch
                {
                    IdeKey.S when mods == Ctrl => IdeCommandRegistry.FileSave,
                    IdeKey.Comma when mods == Ctrl => IdeCommandRegistry.AppOpenSettings,
                    IdeKey.F5 when mods == None => IdeCommandRegistry.DebugStart,
                    IdeKey.Enter when mods == Alt => IdeCommandRegistry.EditContextActions,
                    _ => null
                };

                if (expectedGlobalCommand is not null)
                {
                    AssertExecuted(result, expectedGlobalCommand);
                }
                else
                {
                    AssertPassThrough(result);
                    Assert.False(dispatcher.HasPendingSequence);
                    Assert.Null(dispatcher.PendingHint);
                }
            }
        }

        // Editor：全局与源码命令均可执行，Ctrl+K 进入连续按键等待
        var editorCases = new (IdeKey Key, IdeKeyModifiers Mods, string? ExpectedCommandId)[]
        {
            (IdeKey.S, Ctrl, IdeCommandRegistry.FileSave),
            (IdeKey.Comma, Ctrl, IdeCommandRegistry.AppOpenSettings),
            (IdeKey.F5, None, IdeCommandRegistry.DebugStart),
            (IdeKey.Enter, Alt, IdeCommandRegistry.EditContextActions),
            (IdeKey.F12, None, IdeCommandRegistry.EditGoToDefinition),
            (IdeKey.Slash, Ctrl, IdeCommandRegistry.EditToggleComment),
            (IdeKey.Space, Ctrl, IdeCommandRegistry.EditComplete),
            (IdeKey.K, Ctrl, null)
        };

        foreach (var (key, mods, expectedCommandId) in editorCases)
        {
            var dispatcher = new ShortcutDispatcher();
            var result = Press(
                dispatcher, key, mods,
                preset: vs, platform: win, commandContext: vsCtx);
            if (expectedCommandId is null)
            {
                Assert.Equal(ShortcutDispatchKind.SequenceWaiting, result.Kind);
                Assert.True(result.Handled);
                Assert.True(dispatcher.HasPendingSequence);
            }
            else
            {
                AssertExecuted(result, expectedCommandId);
            }
        }
    }

    // ---------------------------------------------------------------------
    // A7 / B：连续按键（Ctrl+K、Ctrl+\）
    // ---------------------------------------------------------------------

    [Fact]
    public void CtrlKSequence_EntersWaitingWithExactHint_AndExecutesEachCandidate()
    {
        const string expectedHint = "已按 Ctrl+K，C 注释 / U 取消注释 / D 格式化（需按住 Ctrl）";
        const ShortcutPreset vs = ShortcutPreset.VisualStudio;

        var secondKeyCases = new (IdeKey SecondKey, string CommandId)[]
        {
            (IdeKey.C, IdeCommandRegistry.EditCommentLines),
            (IdeKey.U, IdeCommandRegistry.EditUncommentLines),
            (IdeKey.D, IdeCommandRegistry.EditFormat)
        };

        foreach (var platform in AllPlatforms)
        {
            foreach (var (secondKey, expectedCommandId) in secondKeyCases)
            {
                var ctx = CommandCtx(vs, platform);
                var dispatcher = new ShortcutDispatcher();

                var first = Press(
                    dispatcher, IdeKey.K, Ctrl,
                    preset: vs, platform: platform, commandContext: ctx);
                Assert.Equal(ShortcutDispatchKind.SequenceWaiting, first.Kind);
                Assert.True(first.Handled);
                Assert.Null(first.CommandId);
                Assert.Equal(expectedHint, first.StatusMessage);
                Assert.Equal(expectedHint, dispatcher.PendingHint);
                Assert.True(dispatcher.HasPendingSequence);
                Assert.Equal(new ShortcutGesture(IdeKey.K, Ctrl), dispatcher.PendingPrefix);
                Assert.NotNull(first.PrefixGesture);
                Assert.Equal(new ShortcutGesture(IdeKey.K, Ctrl), first.PrefixGesture);

                var candidates = first.SequenceCandidates;
                Assert.NotNull(candidates);
                Assert.Equal(
                    new[]
                    {
                        IdeCommandRegistry.EditCommentLines,
                        IdeCommandRegistry.EditUncommentLines,
                        IdeCommandRegistry.EditFormat
                    },
                    candidates!.Select(c => c.CommandId).ToArray());
                Assert.Equal("注释", candidates[0].Label);
                Assert.Equal("取消注释", candidates[1].Label);
                Assert.Equal("格式化", candidates[2].Label);
                Assert.Equal("Ctrl+C", candidates[0].Display);

                var second = Press(
                    dispatcher, secondKey, Ctrl,
                    preset: vs, platform: platform, commandContext: ctx);
                AssertExecuted(second, expectedCommandId);
                Assert.False(dispatcher.HasPendingSequence);
                Assert.Null(dispatcher.PendingHint);
            }
        }
    }

    [Fact]
    public void CtrlKSequence_EscCancels_MismatchDoesNotReplayPrefix_AndRedispatchWorks()
    {
        const ShortcutPreset vs = ShortcutPreset.VisualStudio;
        const IdePlatform win = IdePlatform.Windows;
        var ctx = CommandCtx(vs, win);

        // Esc 取消：返回 Swallow + 提示，清空等待
        var escDispatcher = new ShortcutDispatcher();
        Assert.Equal(
            ShortcutDispatchKind.SequenceWaiting,
            Press(escDispatcher, IdeKey.K, Ctrl, preset: vs, platform: win, commandContext: ctx).Kind);
        var esc = Press(escDispatcher, IdeKey.Escape, None, preset: vs, platform: win, commandContext: ctx);
        Assert.Equal(ShortcutDispatchKind.Swallow, esc.Kind);
        Assert.True(esc.Handled);
        Assert.Null(esc.CommandId);
        Assert.False(string.IsNullOrWhiteSpace(esc.StatusMessage));
        Assert.Contains("取消", esc.StatusMessage);
        Assert.False(escDispatcher.HasPendingSequence);
        Assert.Null(escDispatcher.PendingHint);
        var afterEsc = Press(escDispatcher, IdeKey.C, Ctrl, preset: vs, platform: win, commandContext: ctx);
        Assert.NotEqual(IdeCommandRegistry.EditCommentLines, afterEsc.CommandId);

        // 错误第二键 Ctrl+Q：给出提示、不执行注释、PassThrough；之后单独的 Ctrl+C 也不执行（不回放前缀）
        var wrongDispatcher = new ShortcutDispatcher();
        Assert.Equal(
            ShortcutDispatchKind.SequenceWaiting,
            Press(wrongDispatcher, IdeKey.K, Ctrl, preset: vs, platform: win, commandContext: ctx).Kind);
        var wrong = Press(wrongDispatcher, IdeKey.Q, Ctrl, preset: vs, platform: win, commandContext: ctx);
        Assert.Equal(ShortcutDispatchKind.PassThrough, wrong.Kind);
        Assert.Null(wrong.CommandId);
        Assert.False(string.IsNullOrWhiteSpace(wrong.StatusMessage));
        Assert.Contains("Ctrl+K", wrong.StatusMessage);
        Assert.False(wrongDispatcher.HasPendingSequence);

        var afterWrong = Press(wrongDispatcher, IdeKey.C, Ctrl, preset: vs, platform: win, commandContext: ctx);
        Assert.Equal(ShortcutDispatchKind.PassThrough, afterWrong.Kind);
        Assert.Null(afterWrong.CommandId);
        Assert.NotEqual(IdeCommandRegistry.EditCommentLines, afterWrong.CommandId);

        // 普通字符 c：PassThrough、有提示、不执行注释
        var plainDispatcher = new ShortcutDispatcher();
        Assert.Equal(
            ShortcutDispatchKind.SequenceWaiting,
            Press(plainDispatcher, IdeKey.K, Ctrl, preset: vs, platform: win, commandContext: ctx).Kind);
        var plain = Press(plainDispatcher, IdeKey.C, None, preset: vs, platform: win, commandContext: ctx);
        Assert.Equal(ShortcutDispatchKind.PassThrough, plain.Kind);
        Assert.Null(plain.CommandId);
        Assert.False(string.IsNullOrWhiteSpace(plain.StatusMessage));
        Assert.False(plainDispatcher.HasPendingSequence);

        // Ctrl+K 后 Ctrl+F5：按普通单键重分发一次，执行 run.start 并带提示
        var redispatchDispatcher = new ShortcutDispatcher();
        Assert.Equal(
            ShortcutDispatchKind.SequenceWaiting,
            Press(redispatchDispatcher, IdeKey.K, Ctrl, preset: vs, platform: win, commandContext: ctx).Kind);
        var ctrlF5 = Press(redispatchDispatcher, IdeKey.F5, Ctrl, preset: vs, platform: win, commandContext: ctx);
        AssertExecuted(ctrlF5, IdeCommandRegistry.RunStart);
        Assert.False(string.IsNullOrWhiteSpace(ctrlF5.StatusMessage));
        Assert.Contains("Ctrl+K", ctrlF5.StatusMessage);
        Assert.False(redispatchDispatcher.HasPendingSequence);
    }

    [Fact]
    public void CtrlKSequence_ClearedByImeDeadKeyFocusPreset_AndTimesOutAfterTwoSeconds()
    {
        const ShortcutPreset vs = ShortcutPreset.VisualStudio;
        const IdePlatform win = IdePlatform.Windows;
        var ctx = CommandCtx(vs, win);

        // 默认超时为 2 秒
        Assert.Equal(2000, ShortcutBindingTable.DefaultSequenceTimeoutMs);
        Assert.Equal(2000, new ShortcutDispatcher().SequenceTimeoutMs);

        // IME 组合 / 死键 / 空键均清空等待，后续 Ctrl+C 不再执行注释
        var imeCases = new (bool ImeKey, bool ImeComposing, IdeKey Key)[]
        {
            (true, false, IdeKey.C),
            (false, true, IdeKey.C),
            (false, false, IdeKey.None)
        };
        foreach (var (imeKey, imeComposing, key) in imeCases)
        {
            var dispatcher = new ShortcutDispatcher();
            Assert.Equal(
                ShortcutDispatchKind.SequenceWaiting,
                Press(dispatcher, IdeKey.K, Ctrl, preset: vs, platform: win, commandContext: ctx).Kind);
            var ime = Press(
                dispatcher, key, Ctrl,
                preset: vs, platform: win, commandContext: ctx,
                imeKey: imeKey, isImeComposing: imeComposing);
            Assert.Equal(ShortcutDispatchKind.PassThrough, ime.Kind);
            Assert.Null(ime.CommandId);
            Assert.False(dispatcher.HasPendingSequence);
            Assert.Null(dispatcher.PendingHint);

            var afterIme = Press(dispatcher, IdeKey.C, Ctrl, preset: vs, platform: win, commandContext: ctx);
            Assert.NotEqual(IdeCommandRegistry.EditCommentLines, afterIme.CommandId);
        }

        // 焦点变化清空：切换焦点后即便再回编辑器按 Ctrl+C 也不执行注释
        var focusDispatcher = new ShortcutDispatcher();
        Assert.Equal(
            ShortcutDispatchKind.SequenceWaiting,
            Press(focusDispatcher, IdeKey.K, Ctrl, preset: vs, platform: win, commandContext: ctx).Kind);
        var afterFocusChange = Press(
            focusDispatcher, IdeKey.C, Ctrl,
            preset: vs, platform: win, focus: ShortcutFocusKind.TextInput, commandContext: ctx);
        Assert.Equal(ShortcutDispatchKind.PassThrough, afterFocusChange.Kind);
        Assert.False(focusDispatcher.HasPendingSequence);
        var staleAfterFocus = Press(focusDispatcher, IdeKey.C, Ctrl, preset: vs, platform: win, commandContext: ctx);
        Assert.NotEqual(IdeCommandRegistry.EditCommentLines, staleAfterFocus.CommandId);

        // 预设变化清空：等待中切换预设后，Ctrl+C 不再完成旧预设的序列
        var presetDispatcher = new ShortcutDispatcher();
        Assert.Equal(
            ShortcutDispatchKind.SequenceWaiting,
            Press(presetDispatcher, IdeKey.K, Ctrl, preset: vs, platform: win, commandContext: ctx).Kind);
        var legacyCtx = CommandCtx(ShortcutPreset.Old8Lang, win);
        var afterPresetChange = Press(
            presetDispatcher, IdeKey.C, Ctrl,
            preset: ShortcutPreset.Old8Lang, platform: win, commandContext: legacyCtx);
        Assert.Equal(ShortcutDispatchKind.PassThrough, afterPresetChange.Kind);
        Assert.False(presetDispatcher.HasPendingSequence);
        var staleAfterPreset = Press(presetDispatcher, IdeKey.C, Ctrl, preset: vs, platform: win, commandContext: ctx);
        Assert.NotEqual(IdeCommandRegistry.EditCommentLines, staleAfterPreset.CommandId);

        // 2 秒超时（模拟时钟）：未到点不超时，到点 ExpireIfNeeded 返回超时提示并清空
        var t0 = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
        Assert.Null(new ShortcutDispatcher().ExpireIfNeeded(t0));

        var timeoutDispatcher = new ShortcutDispatcher();
        var started = Press(
            timeoutDispatcher, IdeKey.K, Ctrl,
            preset: vs, platform: win, commandContext: ctx, now: t0);
        Assert.Equal(ShortcutDispatchKind.SequenceWaiting, started.Kind);
        Assert.Null(timeoutDispatcher.ExpireIfNeeded(t0.AddMilliseconds(1999)));
        Assert.True(timeoutDispatcher.HasPendingSequence);

        var expired = timeoutDispatcher.ExpireIfNeeded(t0.AddMilliseconds(2000));
        Assert.False(string.IsNullOrWhiteSpace(expired));
        Assert.Contains("超时", expired);
        Assert.False(timeoutDispatcher.HasPendingSequence);
        Assert.Null(timeoutDispatcher.PendingHint);

        // 超时后 Ctrl+C 不执行注释
        var afterTimeout = Press(
            timeoutDispatcher, IdeKey.C, Ctrl,
            preset: vs, platform: win, commandContext: ctx, now: t0.AddMilliseconds(2100));
        Assert.NotEqual(ShortcutDispatchKind.Execute, afterTimeout.Kind);
        Assert.NotEqual(IdeCommandRegistry.EditCommentLines, afterTimeout.CommandId);

        // 未显式调用 ExpireIfNeeded 时，超时后到达的按键也会清空等待并带超时提示
        var autoTimeoutDispatcher = new ShortcutDispatcher();
        Assert.Equal(
            ShortcutDispatchKind.SequenceWaiting,
            Press(autoTimeoutDispatcher, IdeKey.K, Ctrl, preset: vs, platform: win, commandContext: ctx, now: t0).Kind);
        var autoTimeout = Press(
            autoTimeoutDispatcher, IdeKey.C, Ctrl,
            preset: vs, platform: win, commandContext: ctx, now: t0.AddMilliseconds(2000));
        Assert.True(autoTimeout.WasTimeoutCleared);
        Assert.NotEqual(ShortcutDispatchKind.Execute, autoTimeout.Kind);
        Assert.NotEqual(IdeCommandRegistry.EditCommentLines, autoTimeout.CommandId);
        Assert.False(autoTimeoutDispatcher.HasPendingSequence);
    }

    [Fact]
    public void CtrlBackslashE_Sequence_ShowsProblemsInVisualStudio_AndIsUnboundInLegacyPreset()
    {
        const ShortcutPreset vs = ShortcutPreset.VisualStudio;
        const ShortcutPreset legacy = ShortcutPreset.Old8Lang;

        foreach (var platform in AllPlatforms)
        {
            var ctx = CommandCtx(vs, platform);
            var dispatcher = new ShortcutDispatcher();

            var first = Press(
                dispatcher, IdeKey.Backslash, Ctrl,
                preset: vs, platform: platform, commandContext: ctx);
            Assert.Equal(ShortcutDispatchKind.SequenceWaiting, first.Kind);
            Assert.True(dispatcher.HasPendingSequence);
            Assert.Equal(new ShortcutGesture(IdeKey.Backslash, Ctrl), dispatcher.PendingPrefix);
            Assert.False(string.IsNullOrWhiteSpace(first.StatusMessage));
            Assert.Contains("Ctrl+\\", first.StatusMessage);
            Assert.Contains("E 显示问题", first.StatusMessage);
            Assert.Contains("需按住 Ctrl", first.StatusMessage);

            var candidates = first.SequenceCandidates;
            Assert.NotNull(candidates);
            Assert.Single(candidates!);
            Assert.Equal(IdeCommandRegistry.ViewShowProblems, candidates![0].CommandId);
            Assert.Equal(new ShortcutGesture(IdeKey.E, Ctrl), candidates[0].Gesture);
            Assert.Equal("显示问题", candidates[0].Label);

            var second = Press(
                dispatcher, IdeKey.E, Ctrl,
                preset: vs, platform: platform, commandContext: ctx);
            AssertExecuted(second, IdeCommandRegistry.ViewShowProblems);
            Assert.False(dispatcher.HasPendingSequence);

            // Old8Lang 预设未绑定 Ctrl+\，不得进入序列等待
            var legacyDispatcher = new ShortcutDispatcher();
            var legacyFirst = Press(
                legacyDispatcher, IdeKey.Backslash, Ctrl,
                preset: legacy, platform: platform, commandContext: CommandCtx(legacy, platform));
            AssertPassThrough(legacyFirst);
            Assert.False(legacyDispatcher.HasPendingSequence);
        }

        Assert.Equal(
            "Ctrl+\\",
            ShortcutFormatting.FormatGesture(new ShortcutGesture(IdeKey.Backslash, Ctrl), IdePlatform.Windows));
    }

    // ---------------------------------------------------------------------
    // A8：C 阶段新增工作流只在 Visual Studio 预设绑定
    // ---------------------------------------------------------------------

    [Fact]
    public void StageC_WorkflowKeys_OnlyBoundInVisualStudioPreset()
    {
        const ShortcutPreset vs = ShortcutPreset.VisualStudio;
        const ShortcutPreset legacy = ShortcutPreset.Old8Lang;

        var workflowCases = new (IdeKey Key, IdeKeyModifiers Mods, string CommandId, string Hint)[]
        {
            (IdeKey.F, Ctrl, IdeCommandRegistry.EditFind, "Ctrl+F"),
            (IdeKey.H, Ctrl, IdeCommandRegistry.EditReplace, "Ctrl+H"),
            (IdeKey.G, Ctrl, IdeCommandRegistry.EditGoToLine, "Ctrl+G"),
            (IdeKey.F8, None, IdeCommandRegistry.ViewNextProblem, "F8"),
            (IdeKey.F8, Shift, IdeCommandRegistry.ViewPreviousProblem, "Shift+F8")
        };

        foreach (var platform in AllPlatforms)
        {
            var vsCtx = CommandCtx(vs, platform);
            var legacyCtx = CommandCtx(legacy, platform);

            foreach (var (key, mods, commandId, hint) in workflowCases)
            {
                Assert.Equal(hint, Table.GetHint(commandId, vs, platform));
                Assert.Null(Table.GetHint(commandId, legacy, platform));

                var vsDispatch = Press(
                    new ShortcutDispatcher(), key, mods,
                    preset: vs, platform: platform, commandContext: vsCtx);
                AssertExecuted(vsDispatch, commandId);

                var legacyDispatch = Press(
                    new ShortcutDispatcher(), key, mods,
                    preset: legacy, platform: platform, commandContext: legacyCtx);
                AssertPassThrough(legacyDispatch);
            }
        }
    }

    // ---------------------------------------------------------------------
    // A9：预设差异 DiffPresets
    // ---------------------------------------------------------------------

    [Fact]
    public void DiffPresets_VisualStudioSwitch_ReportsChangedAddedRemoved_AndMacCmdShiftSIsNotChanged()
    {
        var table = Table;
        var registry = NewRegistry();
        string ResolveTitle(string id) => registry.Find(id)?.Title ?? id;

        // Windows：Old8Lang → Visual Studio
        var forward = table.DiffPresets(ShortcutPreset.Old8Lang, ShortcutPreset.VisualStudio, IdePlatform.Windows, ResolveTitle);
        var changed = Assert.Single(forward, c => c.Kind == ShortcutPresetChangeKind.Changed);
        Assert.Equal("Ctrl+Shift+S", changed.Gesture);
        Assert.Equal(IdeCommandRegistry.FileSaveAs, changed.OldCommandId);
        Assert.Equal(IdeCommandRegistry.FileSaveAll, changed.NewCommandId);
        Assert.Equal(registry.Find(IdeCommandRegistry.FileSaveAs)!.Title, changed.OldCommandTitle);
        Assert.Equal(registry.Find(IdeCommandRegistry.FileSaveAll)!.Title, changed.NewCommandTitle);
        Assert.Equal("改变用途", changed.KindLabel);
        Assert.Equal($"{changed.Gesture}：{changed.OldCommandTitle} → {changed.NewCommandTitle}", changed.Summary);
        Assert.DoesNotContain(forward, c => c.Kind == ShortcutPresetChangeKind.Removed);

        var added = forward.Where(c => c.Kind == ShortcutPresetChangeKind.Added).ToArray();
        Assert.NotEmpty(added);
        Assert.All(added, c => Assert.Null(c.OldCommandId));
        Assert.All(added, c => Assert.NotNull(c.NewCommandId));

        var addedByGesture = added.ToDictionary(c => c.Gesture, StringComparer.Ordinal);
        Assert.Equal(IdeCommandRegistry.SearchEverywhere, addedByGesture["Ctrl+T"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.SearchInProject, addedByGesture["Ctrl+Shift+F"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.FileCloseTab, addedByGesture["Ctrl+F4"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.BuildStart, addedByGesture["Ctrl+Shift+B"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.RunStart, addedByGesture["Ctrl+F5"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.ViewShowOutput, addedByGesture["Ctrl+Alt+O"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.EditFind, addedByGesture["Ctrl+F"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.EditReplace, addedByGesture["Ctrl+H"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.EditGoToLine, addedByGesture["Ctrl+G"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.ViewNextProblem, addedByGesture["F8"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.ViewPreviousProblem, addedByGesture["Shift+F8"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.EditCommentLines, addedByGesture["Ctrl+K, Ctrl+C"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.EditUncommentLines, addedByGesture["Ctrl+K, Ctrl+U"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.EditFormat, addedByGesture["Ctrl+K, Ctrl+D"].NewCommandId);
        Assert.Equal(IdeCommandRegistry.ViewShowProblems, addedByGesture["Ctrl+\\, Ctrl+E"].NewCommandId);

        // 反向：Visual Studio → Old8Lang
        var backward = table.DiffPresets(ShortcutPreset.VisualStudio, ShortcutPreset.Old8Lang, IdePlatform.Windows, ResolveTitle);
        var backChanged = Assert.Single(backward, c => c.Kind == ShortcutPresetChangeKind.Changed);
        Assert.Equal("Ctrl+Shift+S", backChanged.Gesture);
        Assert.Equal(IdeCommandRegistry.FileSaveAll, backChanged.OldCommandId);
        Assert.Equal(IdeCommandRegistry.FileSaveAs, backChanged.NewCommandId);
        Assert.DoesNotContain(backward, c => c.Kind == ShortcutPresetChangeKind.Added);

        var removed = backward.Where(c => c.Kind == ShortcutPresetChangeKind.Removed).ToArray();
        Assert.Contains(removed, c => c.Gesture == "Ctrl+T" && c.OldCommandId == IdeCommandRegistry.SearchEverywhere);
        Assert.Contains(removed, c => c.Gesture == "Ctrl+F" && c.OldCommandId == IdeCommandRegistry.EditFind);
        Assert.Contains(removed, c => c.Gesture == "Ctrl+K, Ctrl+C" && c.OldCommandId == IdeCommandRegistry.EditCommentLines);
        Assert.Contains(removed, c => c.Gesture == "Ctrl+\\, Ctrl+E" && c.OldCommandId == IdeCommandRegistry.ViewShowProblems);
        Assert.Equal(
            added.Select(c => c.Gesture).OrderBy(g => g, StringComparer.Ordinal),
            removed.Select(c => c.Gesture).OrderBy(g => g, StringComparer.Ordinal));

        // macOS：Cmd+Shift+S 用途不变，不算 Changed；Ctrl+Shift+S 仍由另存为变为全部保存
        var macForward = table.DiffPresets(ShortcutPreset.Old8Lang, ShortcutPreset.VisualStudio, IdePlatform.MacOs, ResolveTitle);
        Assert.DoesNotContain(macForward, c => c.Gesture == "Cmd+Shift+S");
        var macChanged = Assert.Single(macForward, c => c.Kind == ShortcutPresetChangeKind.Changed);
        Assert.Equal("Ctrl+Shift+S", macChanged.Gesture);
        Assert.Equal(IdeCommandRegistry.FileSaveAs, macChanged.OldCommandId);
        Assert.Equal(IdeCommandRegistry.FileSaveAll, macChanged.NewCommandId);

        var macBackward = table.DiffPresets(ShortcutPreset.VisualStudio, ShortcutPreset.Old8Lang, IdePlatform.MacOs, ResolveTitle);
        Assert.DoesNotContain(macBackward, c => c.Gesture == "Cmd+Shift+S");
        var macBackChanged = Assert.Single(macBackward, c => c.Kind == ShortcutPresetChangeKind.Changed);
        Assert.Equal("Ctrl+Shift+S", macBackChanged.Gesture);
        Assert.Equal(IdeCommandRegistry.FileSaveAll, macBackChanged.OldCommandId);
        Assert.Equal(IdeCommandRegistry.FileSaveAs, macBackChanged.NewCommandId);
    }

    // ---------------------------------------------------------------------
    // A10：设置项与持久化容错
    // ---------------------------------------------------------------------

    [Fact]
    public void NavigationSettings_ShortcutPreset_DefaultsToOld8Lang_AndNormalizeFallsBackOnUnknownEnum()
    {
        Assert.Equal(ShortcutPreset.Old8Lang, new NavigationSettings().ShortcutPreset);
        Assert.Equal(ShortcutPreset.Old8Lang, IdeSettings.CreateDefault().Navigation.ShortcutPreset);
        Assert.Equal(
            ShortcutPreset.VisualStudio,
            new NavigationSettings { ShortcutPreset = ShortcutPreset.VisualStudio }.Normalize().ShortcutPreset);

        foreach (var invalid in new[] { (ShortcutPreset)(-1), (ShortcutPreset)2, (ShortcutPreset)99, (ShortcutPreset)int.MaxValue })
        {
            Assert.Equal(
                ShortcutPreset.Old8Lang,
                new NavigationSettings { ShortcutPreset = invalid }.Normalize().ShortcutPreset);
            var normalized = new IdeSettings
            {
                Navigation = new NavigationSettings { ShortcutPreset = invalid }
            }.Normalize();
            Assert.Equal(ShortcutPreset.Old8Lang, normalized.Navigation.ShortcutPreset);
        }

        // 旧工作区会话迁移不改动快捷键预设，仍保持默认 Old8Lang
        var migrated = IdeSettings.MigrateFromLegacySession(new IdeSessionState { DoubleShiftSearchEnabled = false });
        Assert.Equal(ShortcutPreset.Old8Lang, migrated.Navigation.ShortcutPreset);
        Assert.False(migrated.Navigation.DoubleShiftSearchEnabled);
    }

    [Fact]
    public void SettingsStore_RoundTripsShortcutPreset_AndFallsBackSafelyForMissingOrUnknownValues()
    {
        var dir = Path.Combine(Path.GetTempPath(), "old8lang-ide-shortcuts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        try
        {
            var store = new IdeSettingsStore(path);

            // 往返保存 VisualStudio：JSON 中写 visualStudio，并能读回
            var settings = IdeSettings.CreateDefault();
            settings.Navigation.ShortcutPreset = ShortcutPreset.VisualStudio;
            store.Save(settings);

            var json = File.ReadAllText(path);
            Assert.Contains("\"shortcutPreset\"", json);
            Assert.Contains("\"visualStudio\"", json);

            var roundTripped = store.Load();
            Assert.False(roundTripped.FellBackDueToCorruption);
            Assert.Equal(ShortcutPreset.VisualStudio, roundTripped.Settings.Navigation.ShortcutPreset);

            // settings.json 缺少 shortcutPreset 字段 → 回退 Old8Lang，不算损坏
            File.WriteAllText(path, """
                {
                  "schemaVersion": 1,
                  "navigation": {
                    "doubleShiftSearchEnabled": false,
                    "doubleShiftWindowMs": 400
                  }
                }
                """);
            var missing = store.Load();
            Assert.False(missing.FellBackDueToCorruption);
            Assert.Equal(ShortcutPreset.Old8Lang, missing.Settings.Navigation.ShortcutPreset);
            Assert.False(missing.Settings.Navigation.DoubleShiftSearchEnabled);
            Assert.Equal(400, missing.Settings.Navigation.DoubleShiftWindowMs);

            // 未知字符串 "vscode" → 回退 Old8Lang，且不把整份设置判为损坏
            File.WriteAllText(path, """
                { "navigation": { "shortcutPreset": "vscode" } }
                """);
            var unknownString = store.Load();
            Assert.False(unknownString.FellBackDueToCorruption);
            Assert.Equal(ShortcutPreset.Old8Lang, unknownString.Settings.Navigation.ShortcutPreset);

            // 未知整数 → 回退 Old8Lang，且不判为损坏
            File.WriteAllText(path, """
                { "navigation": { "shortcutPreset": 99 } }
                """);
            var unknownNumber = store.Load();
            Assert.False(unknownNumber.FellBackDueToCorruption);
            Assert.Equal(ShortcutPreset.Old8Lang, unknownNumber.Settings.Navigation.ShortcutPreset);

            // 合法整数 1 → VisualStudio（兼容数值写法）
            File.WriteAllText(path, """
                { "navigation": { "shortcutPreset": 1 } }
                """);
            var numericVisualStudio = store.Load();
            Assert.False(numericVisualStudio.FellBackDueToCorruption);
            Assert.Equal(ShortcutPreset.VisualStudio, numericVisualStudio.Settings.Navigation.ShortcutPreset);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---------------------------------------------------------------------
    // A11：命令注册表、命令面板与统一搜索的提示/按键查找/执行路由
    // ---------------------------------------------------------------------

    [Fact]
    public void CommandRegistry_HintsMatchBindingTable_AndShowF5ForBothDebugStartAndContinue()
    {
        var registry = NewRegistry();
        var table = Table;

        // 注册表提示与绑定表主提示全量一致
        foreach (var preset in AllPresets)
        {
            foreach (var platform in AllPlatforms)
            {
                foreach (var command in registry.Commands)
                {
                    Assert.Equal(
                        table.GetHint(command.Id, preset, platform),
                        registry.GetShortcutHint(command.Id, preset, platform));
                }
            }
        }

        // 需求点名的提示
        Assert.Equal("Cmd+Shift+P", registry.GetShortcutHint(IdeCommandRegistry.SearchCommands, ShortcutPreset.Old8Lang, IdePlatform.MacOs));
        Assert.Equal("Ctrl+Shift+P", registry.GetShortcutHint(IdeCommandRegistry.SearchCommands, ShortcutPreset.Old8Lang, IdePlatform.Windows));
        Assert.Equal("Ctrl+T", registry.GetShortcutHint(IdeCommandRegistry.SearchEverywhere, ShortcutPreset.VisualStudio, IdePlatform.Windows));
        Assert.Equal("Ctrl+T", registry.GetShortcutHint(IdeCommandRegistry.SearchEverywhere, ShortcutPreset.VisualStudio, IdePlatform.MacOs));
        Assert.Equal("Ctrl+K, Ctrl+C", registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, ShortcutPreset.VisualStudio, IdePlatform.Windows));
        Assert.Equal("Ctrl+K, Ctrl+C", registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, ShortcutPreset.VisualStudio, IdePlatform.MacOs));
        Assert.Null(registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, ShortcutPreset.Old8Lang, IdePlatform.Windows));
        Assert.Null(registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, ShortcutPreset.Old8Lang, IdePlatform.MacOs));

        // F5 对 debug.start / debug.continue 都显示 F5，并与 F5 合成绑定一致
        foreach (var preset in AllPresets)
        {
            foreach (var platform in AllPlatforms)
            {
                Assert.Equal("F5", registry.GetShortcutHint(IdeCommandRegistry.DebugStart, preset, platform));
                Assert.Equal("F5", registry.GetShortcutHint(IdeCommandRegistry.DebugContinue, preset, platform));
                Assert.Equal("F5", table.GetHint(ShortcutBindingTable.DebugStartOrContinueCommandId, preset, platform));
            }
        }
    }

    [Fact]
    public async Task UnifiedSearch_FindsCommandsByShortcutKey_AndUnboundCommandsStayRoutableByCommandId()
    {
        var registry = NewRegistry();
        using var engine = new UnifiedSearchEngine(registry, debounceDelay: TimeSpan.Zero);
        var vsCtx = CommandCtx(
            ShortcutPreset.VisualStudio, IdePlatform.Windows,
            hasUnsavedDocuments: true, hasLocatableProblems: true);
        var legacyCtx = CommandCtx(ShortcutPreset.Old8Lang, IdePlatform.Windows);

        async Task<UnifiedSearchResult> SearchCommandsAsync(string query, IdeCommandContext context)
        {
            var result = await engine.SearchAsync(
                query,
                UnifiedSearchScope.Commands,
                context,
                () => [],
                () => [],
                _ => Task.FromResult<IReadOnlyList<SearchFileCandidate>>([]),
                (_, _) => Task.FromResult<IReadOnlyList<SearchSymbolCandidate>>([]),
                skipDebounce: true);
            Assert.NotNull(result);
            return result!;
        }

        // 按 F5 查找：调试启动与继续都命中
        var f5Results = await SearchCommandsAsync("F5", vsCtx);
        Assert.Contains(f5Results.Items, i => i.CommandId == IdeCommandRegistry.DebugStart && i.ShortcutHint == "F5");
        Assert.Contains(f5Results.Items, i => i.CommandId == IdeCommandRegistry.DebugContinue && i.ShortcutHint == "F5");

        // 按 Ctrl+K 查找：连续按键候选命令都命中
        var ctrlKResults = await SearchCommandsAsync("Ctrl+K", vsCtx);
        Assert.Contains(ctrlKResults.Items, i => i.CommandId == IdeCommandRegistry.EditCommentLines && i.ShortcutHint == "Ctrl+K, Ctrl+C");
        Assert.Contains(ctrlKResults.Items, i => i.CommandId == IdeCommandRegistry.EditUncommentLines && i.ShortcutHint == "Ctrl+K, Ctrl+U");
        Assert.Contains(ctrlKResults.Items, i => i.CommandId == IdeCommandRegistry.EditFormat && i.ShortcutHint == "Ctrl+K, Ctrl+D");

        // 按 Ctrl+T 查找：统一搜索
        var ctrlTResults = await SearchCommandsAsync("Ctrl+T", vsCtx);
        Assert.Contains(ctrlTResults.Items, i => i.CommandId == IdeCommandRegistry.SearchEverywhere && i.ShortcutHint == "Ctrl+T");

        // Old8Lang 预设下 edit.find 未绑定快捷键，但仍出现在 EvaluateAll 与命令面板结果中
        var legacyEvaluated = registry.EvaluateAll(legacyCtx);
        var legacyFind = Assert.Single(legacyEvaluated, e => e.Descriptor.Id == IdeCommandRegistry.EditFind);
        Assert.Null(legacyFind.ShortcutHint);
        Assert.True(legacyFind.Availability.CanExecute);

        var legacySearch = await SearchCommandsAsync("查找", legacyCtx);
        var findItem = Assert.Single(legacySearch.Items, i => i.CommandId == IdeCommandRegistry.EditFind);
        Assert.Null(findItem.ShortcutHint);
        Assert.True(findItem.IsEnabled);
        Assert.Equal(IdeCommandRegistry.EditFind, findItem.CommandId);

        // 通过 Item 的 CommandId 路由执行
        var executed = 0;
        registry.BindHandler(IdeCommandRegistry.EditFind, () => { executed++; });
        var route = await registry.ExecuteAsync(findItem.CommandId!, legacyCtx);
        Assert.True(route.Executed);
        Assert.Null(route.Reason);
        Assert.Equal(1, executed);
    }

    [Fact]
    public void ShortcutHints_FollowCommandContextPresetAndPlatform()
    {
        var registry = NewRegistry();
        var legacyWin = new IdeCommandContext
        {
            ShortcutPreset = ShortcutPreset.Old8Lang,
            Platform = IdePlatform.Windows,
            IsMacOs = false
        };
        var vsWin = legacyWin with { ShortcutPreset = ShortcutPreset.VisualStudio };
        var legacyMac = new IdeCommandContext
        {
            ShortcutPreset = ShortcutPreset.Old8Lang,
            Platform = IdePlatform.MacOs,
            IsMacOs = true
        };
        var vsMac = legacyMac with { ShortcutPreset = ShortcutPreset.VisualStudio };

        // 同一命令随预设切换
        Assert.Equal("Ctrl+Shift+S", registry.GetShortcutHint(IdeCommandRegistry.FileSaveAs, legacyWin));
        Assert.Null(registry.GetShortcutHint(IdeCommandRegistry.FileSaveAs, vsWin));
        Assert.Null(registry.GetShortcutHint(IdeCommandRegistry.FileSaveAll, legacyWin));
        Assert.Equal("Ctrl+Shift+S", registry.GetShortcutHint(IdeCommandRegistry.FileSaveAll, vsWin));
        Assert.Equal("双 Shift", registry.GetShortcutHint(IdeCommandRegistry.SearchEverywhere, legacyWin));
        Assert.Equal("Ctrl+T", registry.GetShortcutHint(IdeCommandRegistry.SearchEverywhere, vsWin));
        Assert.Null(registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, legacyWin));
        Assert.Equal("Ctrl+K, Ctrl+C", registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, vsWin));

        // 同一命令随平台切换：macOS 主提示为 Cmd；Visual Studio 的 Ctrl 组合保持物理 Ctrl
        Assert.Equal("Cmd+Shift+P", registry.GetShortcutHint(IdeCommandRegistry.SearchCommands, legacyMac));
        Assert.Equal("Ctrl+Shift+P", registry.GetShortcutHint(IdeCommandRegistry.SearchCommands, legacyWin));
        Assert.Equal("Ctrl+Shift+P", registry.GetShortcutHint(IdeCommandRegistry.SearchCommands, vsMac));
        Assert.Equal("Cmd+Shift+S", registry.GetShortcutHint(IdeCommandRegistry.FileSaveAs, legacyMac));
        Assert.Equal("Cmd+Shift+S", registry.GetShortcutHint(IdeCommandRegistry.FileSaveAs, vsMac));
        Assert.Equal("Ctrl+Shift+S", registry.GetShortcutHint(IdeCommandRegistry.FileSaveAll, vsMac));
        Assert.Null(registry.GetShortcutHint(IdeCommandRegistry.FileSaveAll, legacyMac));
        Assert.Equal("Ctrl+K, Ctrl+C", registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, vsMac));

        // EvaluateAll 输出的 ShortcutHint 与上下文一致
        var legacyEval = registry.EvaluateAll(legacyWin).ToDictionary(e => e.Descriptor.Id, StringComparer.Ordinal);
        var vsEval = registry.EvaluateAll(vsWin).ToDictionary(e => e.Descriptor.Id, StringComparer.Ordinal);
        Assert.Equal("双 Shift", legacyEval[IdeCommandRegistry.SearchEverywhere].ShortcutHint);
        Assert.Equal("Ctrl+T", vsEval[IdeCommandRegistry.SearchEverywhere].ShortcutHint);
        Assert.Null(legacyEval[IdeCommandRegistry.EditFind].ShortcutHint);
        Assert.Equal("Ctrl+F", vsEval[IdeCommandRegistry.EditFind].ShortcutHint);
        Assert.Null(legacyEval[IdeCommandRegistry.EditGoToLine].ShortcutHint);
        Assert.Equal("Ctrl+G", vsEval[IdeCommandRegistry.EditGoToLine].ShortcutHint);
    }
}
