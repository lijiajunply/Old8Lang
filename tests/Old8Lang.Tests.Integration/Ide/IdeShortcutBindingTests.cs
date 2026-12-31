using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;

namespace Old8Lang.Tests.Integration.Ide;

/// <summary>
/// 桌面 IDE 快捷键核心验收测试：绑定表、分发器、连续按键、焦点矩阵、设置预设、命令注册表与统一搜索。
/// 对应 changes/2026-12-14-IDE快捷键方案/test.md 的 A / B / C 阶段验收矩阵。
/// </summary>
public class IdeShortcutBindingTests
{
    private static readonly ShortcutPreset[] AllPresets =
        [ShortcutPreset.VSCode, ShortcutPreset.VS];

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

    private static readonly string[] allowedKindLabels = [ "改变用途", "新增", "移除" ];

    private static IdeCommandRegistry NewRegistry() => IdeCommandRegistry.CreateDefault();

    private static IdeKeyModifiers ModOn(IdePlatform platform) =>
        platform == IdePlatform.MacOs ? Cmd : Ctrl;

    /// <summary>构造具有真实可执行条件的命令上下文；平台显式指定，避免依赖宿主操作系统。</summary>
    private static IdeCommandContext CommandCtx(
        ShortcutPreset preset = ShortcutPreset.VSCode,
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
        ShortcutPreset preset = ShortcutPreset.VSCode,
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

    private static void AssertBinding(
        ShortcutPreset preset,
        IdePlatform platform,
        string commandId,
        params (IdeKey Key, IdeKeyModifiers Modifiers)[] steps)
    {
        var gestures = steps.Select(s => new ShortcutGesture(s.Key, s.Modifiers)).ToArray();
        var expectedHint = ShortcutFormatting.FormatSteps(gestures, platform);
        var actualHint = Table.GetHint(commandId, preset, platform);
        Assert.NotNull(actualHint);
        Assert.Equal(expectedHint, actualHint);

        var dispatcher = new ShortcutDispatcher();
        var context = CommandCtx(preset, platform);
        ShortcutDispatchResult? result = null;
        for (var index = 0; index < gestures.Length; index++)
        {
            result = Press(
                dispatcher,
                gestures[index].Key,
                gestures[index].Modifiers,
                preset: preset,
                platform: platform,
                commandContext: context);
            if (index < gestures.Length - 1)
            {
                Assert.Equal(ShortcutDispatchKind.SequenceWaiting, result.Kind);
            }
        }

        AssertExecuted(
            result!,
            commandId == ShortcutBindingTable.DebugStartOrContinueCommandId
                ? IdeCommandRegistry.DebugStart
                : commandId);
    }

    private static void AssertUnbound(
        ShortcutPreset preset,
        IdePlatform platform,
        string commandId,
        IdeKey key,
        IdeKeyModifiers modifiers)
    {
        _ = key;
        _ = modifiers;
        Assert.Null(Table.GetHint(commandId, preset, platform));
        Assert.DoesNotContain(
            Table.GetBindings(preset, platform),
            binding => binding.CommandId == commandId);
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
            new[] { ShortcutPreset.VSCode, ShortcutPreset.VS },
            [.. ShortcutBindingTable.SupportedPresets]);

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

                // IL 模式 → 解析为 debug.start，由启动入口弹出临时后端选择器（不直接使用 IL 调试）
                var ilCtx = CommandCtx(preset, platform, isIlMode: true);
                var il = Press(
                    new ShortcutDispatcher(), IdeKey.F5,
                    preset: preset, platform: platform, commandContext: ilCtx);
                AssertExecuted(il, IdeCommandRegistry.DebugStart);
                var ilAvailability = registry.Evaluate(IdeCommandRegistry.DebugStart, ilCtx);
                Assert.True(ilAvailability.CanExecute);
            }
        }

        foreach (var platform in AllPlatforms)
        {
            foreach (var preset in AllPresets)
            {
                var ctx = CommandCtx(preset, platform);

                // Ctrl+F5：两种预设均按官方默认绑定为 Run Without Debugging（run.start）
                var run = Press(
                    new ShortcutDispatcher(), IdeKey.F5, Ctrl,
                    preset: preset, platform: platform, commandContext: ctx);
                AssertExecuted(run, IdeCommandRegistry.RunStart);

                // Shift+F5：停止调试；无调试会话时注册表禁用并给出合理原因，有会话时可用
                var stop = Press(
                    new ShortcutDispatcher(), IdeKey.F5, Shift,
                    preset: preset, platform: platform, commandContext: ctx);
                AssertExecuted(stop, IdeCommandRegistry.DebugStop);
                var stopWithoutSession = registry.Evaluate(IdeCommandRegistry.DebugStop, ctx);
                Assert.False(stopWithoutSession.CanExecute);
                Assert.False(string.IsNullOrWhiteSpace(stopWithoutSession.DisabledReason));
                Assert.Contains("调试会话", stopWithoutSession.DisabledReason);
                Assert.True(registry.Evaluate(
                    IdeCommandRegistry.DebugStop,
                    CommandCtx(preset, platform, isDebugging: true)).CanExecute);

                // Alt+F5 / Ctrl+Alt+F5 / Shift+Alt+F5：不能误触发任何命令
                AssertPassThrough(Press(
                    new ShortcutDispatcher(), IdeKey.F5, Alt,
                    preset: preset, platform: platform, commandContext: ctx));
                AssertPassThrough(Press(
                    new ShortcutDispatcher(), IdeKey.F5, Ctrl | Alt,
                    preset: preset, platform: platform, commandContext: ctx));
            }
        }
    }

    // ---------------------------------------------------------------------
    // A3：Ctrl+Shift+S 矩阵，绝不误保存当前文档
    // ---------------------------------------------------------------------

    [Fact]
    public void SaveAllSaveAs_NeverFallBackToSaveCurrent_AndFollowVSCodeVSDefaultMappings()
    {
        var ctrlShiftS = Ctrl | Shift;
        var registry = NewRegistry();

        // VS Code：macOS Cmd+Shift+S 另存为；Windows/Linux Ctrl+Shift+S 另存为；macOS Ctrl+Shift+S 不是旧别名
        foreach (var platform in AllPlatforms)
        {
            var ctx = CommandCtx(ShortcutPreset.VSCode, platform);
            var expectedMod = platform == IdePlatform.MacOs ? Cmd : Ctrl;
            var saveAs = Press(
                new ShortcutDispatcher(), IdeKey.S, expectedMod | Shift,
                preset: ShortcutPreset.VSCode, platform: platform, commandContext: ctx);
            AssertExecuted(saveAs, IdeCommandRegistry.FileSaveAs);
            Assert.NotEqual(IdeCommandRegistry.FileSave, saveAs.CommandId);

            var ctrlShift = Press(
                new ShortcutDispatcher(), IdeKey.S, ctrlShiftS,
                preset: ShortcutPreset.VSCode, platform: platform, commandContext: ctx);
            if (platform == IdePlatform.MacOs)
            {
                AssertPassThrough(ctrlShift);
            }
            else
            {
                AssertExecuted(ctrlShift, IdeCommandRegistry.FileSaveAs);
                Assert.NotEqual(IdeCommandRegistry.FileSave, ctrlShift.CommandId);
            }

            // Save All：macOS Option+Cmd+S；Windows/Linux Ctrl+K S
            if (platform == IdePlatform.MacOs)
            {
                var saveAll = Press(
                    new ShortcutDispatcher(), IdeKey.S, Cmd | Alt,
                    preset: ShortcutPreset.VSCode, platform: platform, commandContext: ctx);
                AssertExecuted(saveAll, IdeCommandRegistry.FileSaveAll);
                Assert.Equal("Cmd+Alt+S", Table.GetHint(IdeCommandRegistry.FileSaveAll, ShortcutPreset.VSCode, platform));
            }
            else
            {
                var dispatcher = new ShortcutDispatcher();
                var first = Press(
                    dispatcher, IdeKey.K, Ctrl,
                    preset: ShortcutPreset.VSCode, platform: platform, commandContext: ctx);
                Assert.Equal(ShortcutDispatchKind.SequenceWaiting, first.Kind);
                var saveAll = Press(
                    dispatcher, IdeKey.S, 
                    preset: ShortcutPreset.VSCode, platform: platform, commandContext: ctx);
                AssertExecuted(saveAll, IdeCommandRegistry.FileSaveAll);
                Assert.Equal("Ctrl+K, S", Table.GetHint(IdeCommandRegistry.FileSaveAll, ShortcutPreset.VSCode, platform));
            }
        }

        // VS：Ctrl+Shift+S 全部保存；macOS 不再保留 Cmd+Shift+S/Cmd+W 等旧别名
        foreach (var platform in AllPlatforms)
        {
            var ctx = CommandCtx(ShortcutPreset.VS, platform);
            var saveAll = Press(
                new ShortcutDispatcher(), IdeKey.S, ctrlShiftS,
                preset: ShortcutPreset.VS, platform: platform, commandContext: ctx);
            AssertExecuted(saveAll, IdeCommandRegistry.FileSaveAll);
            Assert.NotEqual(IdeCommandRegistry.FileSave, saveAll.CommandId);
            Assert.Null(Table.GetHint(IdeCommandRegistry.FileSaveAs, ShortcutPreset.VS, platform));
        }

        const IdePlatform mac = IdePlatform.MacOs;
        AssertPassThrough(Press(
            new ShortcutDispatcher(), IdeKey.S, Cmd | Shift,
            preset: ShortcutPreset.VS, platform: mac,
            commandContext: CommandCtx(ShortcutPreset.VS, mac)));
        Assert.Equal("Ctrl+Shift+S", Table.GetHint(IdeCommandRegistry.FileSaveAll, ShortcutPreset.VS, mac));

        // 全矩阵：Ctrl+Shift+S 绝不降级成保存当前文档；没有脏文档时“全部保存”也不回退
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
                    Assert.True(dispatched.Kind is ShortcutDispatchKind.PassThrough or ShortcutDispatchKind.Execute);
                    Assert.NotEqual(IdeCommandRegistry.FileSave, dispatched.CommandId);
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
        var idleCtx = CommandCtx();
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
    // A5：VS Code 与 VS 官方默认键位
    // ---------------------------------------------------------------------

    [Fact]
    public void VSCodePreset_UsesOfficialDefaultKeymapOnAllPlatforms()
    {
        const ShortcutPreset p = ShortcutPreset.VSCode;
        var mac = IdePlatform.MacOs;
        var win = IdePlatform.Windows;
        var linux = IdePlatform.Linux;

        foreach (var platform in AllPlatforms)
        {
            var mod = ModOn(platform);
            // 文件与搜索
            AssertBinding(p, platform, IdeCommandRegistry.FileNewProject, (IdeKey.N, mod | Shift));
            AssertBinding(p, platform, IdeCommandRegistry.FileOpen, (IdeKey.O, mod));
            AssertBinding(p, platform, IdeCommandRegistry.FileSave, (IdeKey.S, mod));
            AssertBinding(p, platform, IdeCommandRegistry.FileSaveAs, (IdeKey.S, mod | Shift));
            AssertBinding(p, platform, IdeCommandRegistry.AppOpenSettings, (IdeKey.Comma, mod));
            AssertBinding(p, platform, IdeCommandRegistry.SearchEverywhere, (IdeKey.P, mod));
            AssertBinding(p, platform, IdeCommandRegistry.SearchCommands, (IdeKey.P, mod | Shift));
            AssertBinding(p, platform, IdeCommandRegistry.SearchInProject, (IdeKey.F, mod | Shift));
            AssertBinding(p, platform, IdeCommandRegistry.ViewShowProblems, (IdeKey.M, mod | Shift));

            // 编辑、导航与重构
            AssertBinding(p, platform, IdeCommandRegistry.EditComplete, (IdeKey.Space, Ctrl));
            AssertBinding(p, platform, IdeCommandRegistry.EditContextActions, (IdeKey.Period, mod));
            AssertBinding(p, platform, IdeCommandRegistry.EditToggleComment, (IdeKey.Slash, mod));
            AssertBinding(p, platform, IdeCommandRegistry.EditFind, (IdeKey.F, mod));
            AssertBinding(p, platform, IdeCommandRegistry.EditGoToLine, (IdeKey.G, Ctrl));
            AssertBinding(p, platform, IdeCommandRegistry.EditGoToDefinition, (IdeKey.F12, None));
            AssertBinding(p, platform, IdeCommandRegistry.EditFindReferences, (IdeKey.F12, Shift));
            AssertBinding(p, platform, IdeCommandRegistry.EditRename, (IdeKey.F2, None));

            // 视图与面板
            AssertBinding(p, platform, IdeCommandRegistry.ViewToggleLeftSidebar, (IdeKey.B, mod));
            AssertBinding(p, platform, IdeCommandRegistry.ViewToggleNavFiles, (IdeKey.E, mod | Shift));
            AssertBinding(p, platform, IdeCommandRegistry.ViewToggleNavOutline, (IdeKey.O, mod | Shift));
            AssertBinding(p, platform, IdeCommandRegistry.ViewToggleNavDebug, (IdeKey.D, mod | Shift));
            AssertBinding(p, platform, IdeCommandRegistry.ViewToggleBottomArea, (IdeKey.J, mod));
            AssertBinding(p, platform, IdeCommandRegistry.ViewToggleRightInspector, (IdeKey.D0, mod | Alt));
            AssertBinding(p, platform, IdeCommandRegistry.ViewNextProblem, (IdeKey.F8, None));
            AssertBinding(p, platform, IdeCommandRegistry.ViewPreviousProblem, (IdeKey.F8, Shift));

            // 运行与调试
            AssertBinding(p, platform, IdeCommandRegistry.RunStart, (IdeKey.F5, Ctrl));
            AssertBinding(p, platform, IdeCommandRegistry.BuildStart, (IdeKey.B, mod | Shift));
            AssertBinding(p, platform, ShortcutBindingTable.DebugStartOrContinueCommandId, (IdeKey.F5, None));
            AssertBinding(p, platform, IdeCommandRegistry.DebugStop, (IdeKey.F5, Shift));
            AssertBinding(p, platform, IdeCommandRegistry.DebugPause, (IdeKey.F6, None));
            AssertBinding(p, platform, IdeCommandRegistry.DebugToggleBreakpoint, (IdeKey.F9, None));
            AssertBinding(p, platform, IdeCommandRegistry.DebugStepOver, (IdeKey.F10, None));
            AssertBinding(p, platform, IdeCommandRegistry.DebugStepIn, (IdeKey.F11, None));
            AssertBinding(p, platform, IdeCommandRegistry.DebugStepOut, (IdeKey.F11, Shift));
        }

        // 文件目录、保存全部与关闭标签的平台差异
        AssertBinding(p, mac, IdeCommandRegistry.FileOpenFolder,
            (IdeKey.K, Cmd), (IdeKey.O, Cmd));
        AssertBinding(p, win, IdeCommandRegistry.FileOpenFolder,
            (IdeKey.K, Ctrl), (IdeKey.O, Ctrl));
        AssertBinding(p, linux, IdeCommandRegistry.FileOpenFolder,
            (IdeKey.K, Ctrl), (IdeKey.O, Ctrl));
        AssertBinding(p, mac, IdeCommandRegistry.FileSaveAll, (IdeKey.S, Cmd | Alt));
        AssertBinding(p, win, IdeCommandRegistry.FileSaveAll, (IdeKey.K, Ctrl), (IdeKey.S, None));
        AssertBinding(p, linux, IdeCommandRegistry.FileSaveAll, (IdeKey.K, Ctrl), (IdeKey.S, None));
        AssertBinding(p, mac, IdeCommandRegistry.FileCloseTab, (IdeKey.W, Cmd));
        AssertBinding(p, win, IdeCommandRegistry.FileCloseTab, (IdeKey.F4, Ctrl));
        AssertBinding(p, linux, IdeCommandRegistry.FileCloseTab, (IdeKey.W, Ctrl));

        // 逐平台官方差异：Replace、Format、Show Output、展开/收缩选区、导航历史
        AssertBinding(p, mac, IdeCommandRegistry.EditReplace, (IdeKey.F, Cmd | Alt));
        AssertBinding(p, win, IdeCommandRegistry.EditReplace, (IdeKey.H, Ctrl));
        AssertBinding(p, linux, IdeCommandRegistry.EditReplace, (IdeKey.H, Ctrl));
        AssertBinding(p, mac, IdeCommandRegistry.EditFormat, (IdeKey.F, Shift | Alt));
        AssertBinding(p, win, IdeCommandRegistry.EditFormat, (IdeKey.F, Shift | Alt));
        AssertBinding(p, linux, IdeCommandRegistry.EditFormat, (IdeKey.I, Ctrl | Shift));
        AssertBinding(p, mac, IdeCommandRegistry.ViewShowOutput, (IdeKey.U, Cmd | Shift));
        AssertBinding(p, win, IdeCommandRegistry.ViewShowOutput, (IdeKey.U, Ctrl | Shift));
        AssertBinding(p, linux, IdeCommandRegistry.ViewShowOutput, (IdeKey.K, Ctrl), (IdeKey.H, Ctrl));
        AssertBinding(p, mac, IdeCommandRegistry.EditExpandSelection, (IdeKey.Right, Ctrl | Shift | Cmd));
        AssertBinding(p, win, IdeCommandRegistry.EditExpandSelection, (IdeKey.Right, Shift | Alt));
        AssertBinding(p, linux, IdeCommandRegistry.EditExpandSelection, (IdeKey.Right, Shift | Alt));
        AssertBinding(p, mac, IdeCommandRegistry.EditShrinkSelection, (IdeKey.Left, Ctrl | Shift | Cmd));
        AssertBinding(p, win, IdeCommandRegistry.EditShrinkSelection, (IdeKey.Left, Shift | Alt));
        AssertBinding(p, linux, IdeCommandRegistry.EditShrinkSelection, (IdeKey.Left, Shift | Alt));
        AssertBinding(p, mac, IdeCommandRegistry.EditNavigateBack, (IdeKey.Minus, Ctrl));
        AssertBinding(p, win, IdeCommandRegistry.EditNavigateBack, (IdeKey.Left, Alt));
        AssertBinding(p, linux, IdeCommandRegistry.EditNavigateBack, (IdeKey.Minus, Ctrl | Alt));
        AssertBinding(p, mac, IdeCommandRegistry.EditNavigateForward, (IdeKey.Minus, Ctrl | Shift));
        AssertBinding(p, win, IdeCommandRegistry.EditNavigateForward, (IdeKey.Right, Alt));
        AssertBinding(p, linux, IdeCommandRegistry.EditNavigateForward, (IdeKey.Minus, Ctrl | Shift));
        AssertBinding(p, mac, IdeCommandRegistry.EditCommentLines, (IdeKey.K, Cmd), (IdeKey.C, Cmd));
        AssertBinding(p, win, IdeCommandRegistry.EditCommentLines, (IdeKey.K, Ctrl), (IdeKey.C, Ctrl));
        AssertBinding(p, mac, IdeCommandRegistry.EditUncommentLines, (IdeKey.K, Cmd), (IdeKey.U, Cmd));
        AssertBinding(p, win, IdeCommandRegistry.EditUncommentLines, (IdeKey.K, Ctrl), (IdeKey.U, Ctrl));

        // VS Code 无默认的 IDE 命令保持未绑定，不伪造键位
        AssertUnbound(p, win, IdeCommandRegistry.RunStop, IdeKey.Period, Ctrl);
        AssertUnbound(p, mac, IdeCommandRegistry.RunStop, IdeKey.Period, Cmd);
        AssertUnbound(p, win, IdeCommandRegistry.EditGoToLastEdit, IdeKey.Back, Ctrl | Shift);
        AssertUnbound(p, mac, IdeCommandRegistry.EditGoToLastEdit, IdeKey.Back, Cmd | Shift);
        AssertUnbound(p, win, IdeCommandRegistry.ViewToggleNavSearch, IdeKey.F, Ctrl | Shift);
    }

    [Fact]
    public void VSPreset_UsesOfficialVisualStudioKeymapOnAllPlatforms()
    {
        const ShortcutPreset vs = ShortcutPreset.VS;
        foreach (var platform in AllPlatforms)
        {
            AssertBinding(vs, platform, IdeCommandRegistry.FileNewProject, (IdeKey.N, Ctrl | Shift));
            AssertBinding(vs, platform, IdeCommandRegistry.FileOpen, (IdeKey.O, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.FileOpenFolder, (IdeKey.O, Ctrl | Shift));
            AssertBinding(vs, platform, IdeCommandRegistry.FileSave, (IdeKey.S, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.FileSaveAll, (IdeKey.S, Ctrl | Shift));
            AssertBinding(vs, platform, IdeCommandRegistry.FileCloseTab, (IdeKey.F4, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.AppOpenSettings, (IdeKey.Comma, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.SearchEverywhere, (IdeKey.T, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.SearchCommands, (IdeKey.P, Ctrl | Shift));
            AssertBinding(vs, platform, IdeCommandRegistry.SearchInProject, (IdeKey.F, Ctrl | Shift));
            AssertBinding(vs, platform, IdeCommandRegistry.ViewShowProblems,
                (IdeKey.Backslash, Ctrl), (IdeKey.E, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.ViewShowOutput, (IdeKey.O, Ctrl | Alt));
            AssertBinding(vs, platform, IdeCommandRegistry.ViewNextProblem, (IdeKey.F8, None));
            AssertBinding(vs, platform, IdeCommandRegistry.ViewPreviousProblem, (IdeKey.F8, Shift));

            // IDE 扩展面板键位在 VS 预设保留
            AssertBinding(vs, platform, IdeCommandRegistry.ViewToggleLeftSidebar, (IdeKey.D0, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.ViewToggleNavFiles, (IdeKey.D1, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.ViewToggleNavOutline, (IdeKey.D2, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.ViewToggleNavSearch, (IdeKey.D3, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.ViewToggleNavDebug, (IdeKey.D4, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.ViewToggleBottomArea, (IdeKey.Y, Ctrl | Shift));
            AssertBinding(vs, platform, IdeCommandRegistry.ViewToggleRightInspector, (IdeKey.D0, Ctrl | Alt));

            AssertBinding(vs, platform, IdeCommandRegistry.EditContextActions, (IdeKey.Period, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.EditComplete, (IdeKey.Space, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.EditCommentLines, (IdeKey.K, Ctrl), (IdeKey.C, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.EditUncommentLines, (IdeKey.K, Ctrl), (IdeKey.U, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.EditFormat, (IdeKey.K, Ctrl), (IdeKey.D, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.EditToggleComment, (IdeKey.Slash, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.EditFind, (IdeKey.F, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.EditReplace, (IdeKey.H, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.EditGoToLine, (IdeKey.G, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.EditGoToDefinition, (IdeKey.F12, None));
            AssertBinding(vs, platform, IdeCommandRegistry.EditFindReferences, (IdeKey.F12, Shift));
            AssertBinding(vs, platform, IdeCommandRegistry.EditRename,
                (IdeKey.R, Ctrl), (IdeKey.R, Ctrl));
            Assert.NotEqual(
                "F2",
                Table.GetHint(IdeCommandRegistry.EditRename, ShortcutPreset.VS, platform));
            AssertBinding(vs, platform, IdeCommandRegistry.EditExpandSelection, (IdeKey.Equal, Shift | Alt));
            AssertBinding(vs, platform, IdeCommandRegistry.EditShrinkSelection, (IdeKey.Minus, Shift | Alt));
            AssertBinding(vs, platform, IdeCommandRegistry.EditNavigateBack, (IdeKey.Minus, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.EditNavigateForward, (IdeKey.Minus, Ctrl | Shift));
            AssertBinding(vs, platform, IdeCommandRegistry.RunStart, (IdeKey.F5, Ctrl));
            AssertBinding(vs, platform, IdeCommandRegistry.BuildStart, (IdeKey.B, Ctrl | Shift));
            AssertBinding(vs, platform, ShortcutBindingTable.DebugStartOrContinueCommandId, (IdeKey.F5, None));
            AssertBinding(vs, platform, IdeCommandRegistry.DebugStop, (IdeKey.F5, Shift));
            AssertBinding(vs, platform, IdeCommandRegistry.DebugToggleBreakpoint, (IdeKey.F9, None));
            AssertBinding(vs, platform, IdeCommandRegistry.DebugStepOver, (IdeKey.F10, None));
            AssertBinding(vs, platform, IdeCommandRegistry.DebugStepIn, (IdeKey.F11, None));
            AssertBinding(vs, platform, IdeCommandRegistry.DebugStepOut, (IdeKey.F11, Shift));
        }

        // VS 默认无快捷键的命令不伪装绑定；上下文动作使用官方 Quick Actions（Ctrl+.，而非旧 Alt+Enter）
        AssertUnbound(ShortcutPreset.VS, IdePlatform.Windows, IdeCommandRegistry.FileSaveAs, IdeKey.S, Ctrl | Shift);
        AssertUnbound(ShortcutPreset.VS, IdePlatform.MacOs, IdeCommandRegistry.FileSaveAs, IdeKey.S, Cmd | Shift);
        Assert.NotEqual(
            "Alt+Enter",
            Table.GetHint(IdeCommandRegistry.EditContextActions, ShortcutPreset.VS, IdePlatform.Windows));
        AssertPassThrough(Press(
            new ShortcutDispatcher(), IdeKey.Enter, Alt,
            preset: ShortcutPreset.VS, platform: IdePlatform.Windows,
            commandContext: CommandCtx(ShortcutPreset.VS)));
        AssertUnbound(ShortcutPreset.VS, IdePlatform.Windows, IdeCommandRegistry.RunStop, IdeKey.Period, Ctrl);
        AssertUnbound(ShortcutPreset.VS, IdePlatform.Windows, IdeCommandRegistry.DebugPause, IdeKey.F6, None);
    }

    // ---------------------------------------------------------------------
    // A6：焦点矩阵
    // ---------------------------------------------------------------------

    [Fact]
    public void FocusMatrix_PopupOverlayTextInputUiControlEditor_AllowOnlyExpectedScopes()
    {
        const ShortcutPreset vs = ShortcutPreset.VS;
        const IdePlatform win = IdePlatform.Windows;
        var vsCtx = CommandCtx(vs);

        var gestures = new (IdeKey Key, IdeKeyModifiers Mods)[]
        {
            (IdeKey.S, Ctrl),       // 全局：file.save
            (IdeKey.Comma, Ctrl),   // 全局：app.openSettings
            (IdeKey.F5, None),      // 全局：F5 调试启动
            (IdeKey.Period, Ctrl),   // 源码：edit.contextActions（VS 预设 Ctrl+.）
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
                    IdeKey.Period when mods == Ctrl => IdeCommandRegistry.EditContextActions,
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
            (IdeKey.Period, Ctrl, IdeCommandRegistry.EditContextActions),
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
        const ShortcutPreset vs = ShortcutPreset.VS;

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
                    candidates.Select(c => c.CommandId).ToArray());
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
        const ShortcutPreset vs = ShortcutPreset.VS;
        const IdePlatform win = IdePlatform.Windows;
        var ctx = CommandCtx(vs);

        // Esc 取消：返回 Swallow + 提示，清空等待
        var escDispatcher = new ShortcutDispatcher();
        Assert.Equal(
            ShortcutDispatchKind.SequenceWaiting,
            Press(escDispatcher, IdeKey.K, Ctrl, preset: vs, platform: win, commandContext: ctx).Kind);
        var esc = Press(escDispatcher, IdeKey.Escape,  preset: vs, platform: win, commandContext: ctx);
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
        var plain = Press(plainDispatcher, IdeKey.C,  preset: vs, platform: win, commandContext: ctx);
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
        const ShortcutPreset vs = ShortcutPreset.VS;
        const IdePlatform win = IdePlatform.Windows;
        var ctx = CommandCtx(vs);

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
        var legacyCtx = CommandCtx();
        var afterPresetChange = Press(
            presetDispatcher, IdeKey.C, Ctrl,
            preset: ShortcutPreset.VSCode, platform: win, commandContext: legacyCtx);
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
    public void CtrlBackslashE_Sequence_ShowsProblemsInVS_AndIsUnboundInVSCodePreset()
    {
        const ShortcutPreset vs = ShortcutPreset.VS;
        const ShortcutPreset vscode = ShortcutPreset.VSCode;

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
            Assert.Single(candidates);
            Assert.Equal(IdeCommandRegistry.ViewShowProblems, candidates[0].CommandId);
            Assert.Equal(new ShortcutGesture(IdeKey.E, Ctrl), candidates[0].Gesture);
            Assert.Equal("显示问题", candidates[0].Label);

            var second = Press(
                dispatcher, IdeKey.E, Ctrl,
                preset: vs, platform: platform, commandContext: ctx);
            AssertExecuted(second, IdeCommandRegistry.ViewShowProblems);
            Assert.False(dispatcher.HasPendingSequence);

            // VS Code 预设未绑定 Ctrl+\，不得进入序列等待
            var vscodeDispatcher = new ShortcutDispatcher();
            var vscodeFirst = Press(
                vscodeDispatcher, IdeKey.Backslash, Ctrl,
                preset: vscode, platform: platform, commandContext: CommandCtx(vscode, platform));
            AssertPassThrough(vscodeFirst);
            Assert.False(vscodeDispatcher.HasPendingSequence);
        }

        Assert.Equal(
            "Ctrl+\\",
            ShortcutFormatting.FormatGesture(new ShortcutGesture(IdeKey.Backslash, Ctrl), IdePlatform.Windows));
    }

    // ---------------------------------------------------------------------
    // A8 / A9：预设差异 DiffPresets 与两套官方键位切换
    // ---------------------------------------------------------------------

    [Fact]
    public void DiffPresets_VSCodeAndVS_ReportsChangedAddedAndRemovedWithPlatformDifferences()
    {
        var table = Table;
        var registry = NewRegistry();
        string ResolveTitle(string id) => registry.Find(id)?.Title ?? id;

        var forward = table.DiffPresets(ShortcutPreset.VSCode, ShortcutPreset.VS, IdePlatform.Windows, ResolveTitle);
        Assert.Contains(forward, c =>
            c.Kind == ShortcutPresetChangeKind.Changed && c.Gesture == "Ctrl+Shift+S" &&
            c.OldCommandId == IdeCommandRegistry.FileSaveAs && c.NewCommandId == IdeCommandRegistry.FileSaveAll);
        Assert.Contains(forward, c =>
            c.Kind == ShortcutPresetChangeKind.Changed && c.Gesture == "Ctrl+Shift+O" &&
            c.OldCommandId == IdeCommandRegistry.ViewToggleNavOutline && c.NewCommandId == IdeCommandRegistry.FileOpenFolder);
        Assert.Contains(forward, c =>
            c.Kind == ShortcutPresetChangeKind.Added && c.Gesture == "Ctrl+T" &&
            c.NewCommandId == IdeCommandRegistry.SearchEverywhere);
        Assert.Contains(forward, c =>
            c.Kind == ShortcutPresetChangeKind.Removed && c.Gesture == "Ctrl+P" &&
            c.OldCommandId == IdeCommandRegistry.SearchEverywhere);
        Assert.Contains(forward, c =>
            c.Kind == ShortcutPresetChangeKind.Added && c.Gesture == "Ctrl+K, Ctrl+D" &&
            c.NewCommandId == IdeCommandRegistry.EditFormat);
        Assert.Contains(forward, c =>
            c.Kind == ShortcutPresetChangeKind.Removed && c.Gesture == "Alt+Shift+F" &&
            c.OldCommandId == IdeCommandRegistry.EditFormat);
        Assert.Contains(forward, c =>
            c.Kind == ShortcutPresetChangeKind.Added && c.Gesture == "Ctrl+\\, Ctrl+E" &&
            c.NewCommandId == IdeCommandRegistry.ViewShowProblems);
        Assert.Contains(forward, c =>
            c.Kind == ShortcutPresetChangeKind.Removed && c.Gesture == "Ctrl+Shift+M" &&
            c.OldCommandId == IdeCommandRegistry.ViewShowProblems);
        Assert.Contains(forward, c =>
            c.Kind == ShortcutPresetChangeKind.Removed && c.Gesture == "Ctrl+B" &&
            c.OldCommandId == IdeCommandRegistry.ViewToggleLeftSidebar);
        Assert.Contains(forward, c =>
            c.Kind == ShortcutPresetChangeKind.Added && c.Gesture == "Ctrl+0" &&
            c.NewCommandId == IdeCommandRegistry.ViewToggleLeftSidebar);
        // 相同的官方键位（F5/Ctrl+F5/Ctrl+.）不出现在差异清单
        Assert.DoesNotContain(forward, c => c.Gesture is "F5" or "Ctrl+F5" or "Ctrl+.");

        // 反向：VS → VS Code
        var backward = table.DiffPresets(ShortcutPreset.VS, ShortcutPreset.VSCode, IdePlatform.Windows, ResolveTitle);
        Assert.Contains(backward, c =>
            c.Kind == ShortcutPresetChangeKind.Changed && c.Gesture == "Ctrl+Shift+S" &&
            c.OldCommandId == IdeCommandRegistry.FileSaveAll && c.NewCommandId == IdeCommandRegistry.FileSaveAs);
        Assert.Contains(backward, c =>
            c.Kind == ShortcutPresetChangeKind.Removed && c.Gesture == "Ctrl+T" &&
            c.OldCommandId == IdeCommandRegistry.SearchEverywhere);
        Assert.Contains(backward, c =>
            c.Kind == ShortcutPresetChangeKind.Added && c.Gesture == "Ctrl+P" &&
            c.NewCommandId == IdeCommandRegistry.SearchEverywhere);
        Assert.Contains(backward, c =>
            c.Kind == ShortcutPresetChangeKind.Added && c.Gesture == "Ctrl+K, Ctrl+O" &&
            c.NewCommandId == IdeCommandRegistry.FileOpenFolder);

        // macOS：VS Code 的 Cmd+Shift+S 另存为在物理 Ctrl 的 VS 预设未绑定（移除），Ctrl+Shift+S 新增为全部保存
        var macForward = table.DiffPresets(ShortcutPreset.VSCode, ShortcutPreset.VS, IdePlatform.MacOs, ResolveTitle);
        Assert.Contains(macForward, c =>
            c.Kind == ShortcutPresetChangeKind.Removed && c.Gesture == "Cmd+Shift+S" &&
            c.OldCommandId == IdeCommandRegistry.FileSaveAs);
        Assert.Contains(macForward, c =>
            c.Kind == ShortcutPresetChangeKind.Added && c.Gesture == "Ctrl+Shift+S" &&
            c.NewCommandId == IdeCommandRegistry.FileSaveAll);
        Assert.Contains(macForward, c =>
            c.Kind == ShortcutPresetChangeKind.Removed && c.Gesture == "Cmd+P" &&
            c.OldCommandId == IdeCommandRegistry.SearchEverywhere);
        Assert.Contains(macForward, c =>
            c.Kind == ShortcutPresetChangeKind.Added && c.Gesture == "Ctrl+T" &&
            c.NewCommandId == IdeCommandRegistry.SearchEverywhere);
        Assert.Contains(macForward, c =>
            c.Kind == ShortcutPresetChangeKind.Removed && c.Gesture == "Cmd+F" &&
            c.OldCommandId == IdeCommandRegistry.EditFind);
        Assert.Contains(macForward, c =>
            c.Kind == ShortcutPresetChangeKind.Added && c.Gesture == "Ctrl+F" &&
            c.NewCommandId == IdeCommandRegistry.EditFind);

        Assert.All(forward, c => Assert.False(string.IsNullOrWhiteSpace(c.Summary)));
        Assert.All(forward, c => Assert.Contains(c.KindLabel, allowedKindLabels));
    }

    // ---------------------------------------------------------------------
    // A10：设置项与持久化容错
    // ---------------------------------------------------------------------

    [Fact]
    public void NavigationSettings_ShortcutPreset_DefaultsToVSCode_AndNormalizeFallsBackOnUnknownEnum()
    {
        Assert.Equal(ShortcutPreset.VSCode, new NavigationSettings().ShortcutPreset);
        Assert.Equal(ShortcutPreset.VSCode, IdeSettings.CreateDefault().Navigation.ShortcutPreset);
        Assert.Equal(
            ShortcutPreset.VS,
            new NavigationSettings { ShortcutPreset = ShortcutPreset.VS }.Normalize().ShortcutPreset);

        foreach (var invalid in new[] { (ShortcutPreset)(-1), (ShortcutPreset)2, (ShortcutPreset)99, (ShortcutPreset)int.MaxValue })
        {
            Assert.Equal(
                ShortcutPreset.VSCode,
                new NavigationSettings { ShortcutPreset = invalid }.Normalize().ShortcutPreset);
            var normalized = new IdeSettings
            {
                Navigation = new NavigationSettings { ShortcutPreset = invalid }
            }.Normalize();
            Assert.Equal(ShortcutPreset.VSCode, normalized.Navigation.ShortcutPreset);
        }

        // 旧工作区会话迁移不改动快捷键预设，仍保持默认 VS Code
        var migrated = IdeSettings.MigrateFromLegacySession(new IdeSessionState { DoubleShiftSearchEnabled = false });
        Assert.Equal(ShortcutPreset.VSCode, migrated.Navigation.ShortcutPreset);
        Assert.False(migrated.Navigation.DoubleShiftSearchEnabled);
    }

    [Fact]
    public void SettingsStore_RoundTripsShortcutPreset_MapsLegacyValues_AndFallsBackSafely()
    {
        var dir = Path.Combine(Path.GetTempPath(), "old8lang-ide-shortcuts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        try
        {
            var store = new IdeSettingsStore(path);

            // 往返保存 VS：JSON 中写 "vs"，并能读回
            var settings = IdeSettings.CreateDefault();
            settings.Navigation.ShortcutPreset = ShortcutPreset.VS;
            store.Save(settings);

            var json = File.ReadAllText(path);
            Assert.Contains("\"shortcutPreset\"", json);
            Assert.Contains("\"vs\"", json);

            var roundTripped = store.Load();
            Assert.False(roundTripped.FellBackDueToCorruption);
            Assert.Equal(ShortcutPreset.VS, roundTripped.Settings.Navigation.ShortcutPreset);

            // 默认 VS Code 写入 "vscode" 并可读回
            settings.Navigation.ShortcutPreset = ShortcutPreset.VSCode;
            store.Save(settings);
            Assert.Contains("\"vscode\"", File.ReadAllText(path));
            Assert.Equal(ShortcutPreset.VSCode, store.Load().Settings.Navigation.ShortcutPreset);

            // settings.json 缺少 shortcutPreset 字段 → 回退 VS Code，不算损坏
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
            Assert.Equal(ShortcutPreset.VSCode, missing.Settings.Navigation.ShortcutPreset);
            Assert.False(missing.Settings.Navigation.DoubleShiftSearchEnabled);
            Assert.Equal(400, missing.Settings.Navigation.DoubleShiftWindowMs);

            ShortcutPreset LoadPreset(string json)
            {
                File.WriteAllText(path, json);
                var loaded = store.Load();
                Assert.False(loaded.FellBackDueToCorruption);
                return loaded.Settings.Navigation.ShortcutPreset;
            }

            // 旧版设置键值兼容迁移
            Assert.Equal(ShortcutPreset.VSCode, LoadPreset("""{ "navigation": { "shortcutPreset": "old8Lang" } }"""));
            Assert.Equal(ShortcutPreset.VSCode, LoadPreset("""{ "navigation": { "shortcutPreset": "old8" } }"""));
            Assert.Equal(ShortcutPreset.VSCode, LoadPreset("""{ "navigation": { "shortcutPreset": "default" } }"""));
            Assert.Equal(ShortcutPreset.VS, LoadPreset("""{ "navigation": { "shortcutPreset": "visualStudio" } }"""));
            Assert.Equal(ShortcutPreset.VS, LoadPreset("""{ "navigation": { "shortcutPreset": "Visual Studio 2022" } }"""));
            // 新预设名称及常见大小写/空格写法
            Assert.Equal(ShortcutPreset.VSCode, LoadPreset("""{ "navigation": { "shortcutPreset": "vscode" } }"""));
            Assert.Equal(ShortcutPreset.VSCode, LoadPreset("""{ "navigation": { "shortcutPreset": "VS Code" } }"""));
            Assert.Equal(ShortcutPreset.VSCode, LoadPreset("""{ "navigation": { "shortcutPreset": "code" } }"""));
            Assert.Equal(ShortcutPreset.VS, LoadPreset("""{ "navigation": { "shortcutPreset": "vs" } }"""));
            Assert.Equal(ShortcutPreset.VS, LoadPreset("""{ "navigation": { "shortcutPreset": "visual studio" } }"""));
            // 未知值安全回退 VS Code，不把整份设置判为损坏
            Assert.Equal(ShortcutPreset.VSCode, LoadPreset("""{ "navigation": { "shortcutPreset": "emacs" } }"""));
            Assert.Equal(ShortcutPreset.VSCode, LoadPreset("""{ "navigation": { "shortcutPreset": 99 } }"""));
            // 兼容旧数值：0=VS Code，1=VS
            Assert.Equal(ShortcutPreset.VSCode, LoadPreset("""{ "navigation": { "shortcutPreset": 0 } }"""));
            Assert.Equal(ShortcutPreset.VS, LoadPreset("""{ "navigation": { "shortcutPreset": 1 } }"""));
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

        // 需求点名的提示：两套官方预设分别映射
        Assert.Equal("Cmd+Shift+P", registry.GetShortcutHint(IdeCommandRegistry.SearchCommands, ShortcutPreset.VSCode, IdePlatform.MacOs));
        Assert.Equal("Ctrl+Shift+P", registry.GetShortcutHint(IdeCommandRegistry.SearchCommands, ShortcutPreset.VSCode, IdePlatform.Windows));
        Assert.Equal("Cmd+P", registry.GetShortcutHint(IdeCommandRegistry.SearchEverywhere, ShortcutPreset.VSCode, IdePlatform.MacOs));
        Assert.Equal("Ctrl+P", registry.GetShortcutHint(IdeCommandRegistry.SearchEverywhere, ShortcutPreset.VSCode, IdePlatform.Windows));
        Assert.Equal("Ctrl+T", registry.GetShortcutHint(IdeCommandRegistry.SearchEverywhere, ShortcutPreset.VS, IdePlatform.Windows));
        Assert.Equal("Ctrl+T", registry.GetShortcutHint(IdeCommandRegistry.SearchEverywhere, ShortcutPreset.VS, IdePlatform.MacOs));
        Assert.Equal("Ctrl+K, Ctrl+C", registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, ShortcutPreset.VS, IdePlatform.Windows));
        Assert.Equal("Ctrl+K, Ctrl+C", registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, ShortcutPreset.VS, IdePlatform.MacOs));
        Assert.Equal("Ctrl+K, Ctrl+C", registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, ShortcutPreset.VSCode, IdePlatform.Windows));
        Assert.Equal("Cmd+K, Cmd+C", registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, ShortcutPreset.VSCode, IdePlatform.MacOs));
        Assert.Equal("Ctrl+F", registry.GetShortcutHint(IdeCommandRegistry.EditFind, ShortcutPreset.VS, IdePlatform.Windows));
        Assert.Equal("Ctrl+F", registry.GetShortcutHint(IdeCommandRegistry.EditFind, ShortcutPreset.VSCode, IdePlatform.Windows));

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
            ShortcutPreset.VS, 
            hasUnsavedDocuments: true, hasLocatableProblems: true);
        var vscodeCtx = CommandCtx();

        async Task<UnifiedSearchResult> SearchCommandsAsync(string query, IdeCommandContext context)
        {
            // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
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
            return result;
        }

        // 按 F5 查找：调试启动与继续都命中
        var f5Results = await SearchCommandsAsync("F5", vsCtx);
        Assert.Contains(f5Results.Items, i => i.CommandId == IdeCommandRegistry.DebugStart && i.ShortcutHint == "F5");
        Assert.Contains(f5Results.Items, i => i.CommandId == IdeCommandRegistry.DebugContinue && i.ShortcutHint == "F5");

        // 按 Ctrl+K 查找：VS 连续按键候选命令都命中
        var ctrlKResults = await SearchCommandsAsync("Ctrl+K", vsCtx);
        Assert.Contains(ctrlKResults.Items, i => i.CommandId == IdeCommandRegistry.EditCommentLines && i.ShortcutHint == "Ctrl+K, Ctrl+C");
        Assert.Contains(ctrlKResults.Items, i => i.CommandId == IdeCommandRegistry.EditUncommentLines && i.ShortcutHint == "Ctrl+K, Ctrl+U");
        Assert.Contains(ctrlKResults.Items, i => i.CommandId == IdeCommandRegistry.EditFormat && i.ShortcutHint == "Ctrl+K, Ctrl+D");

        // VS 的 Ctrl+T 与 VS Code 的 Ctrl+P 都映射到统一搜索
        var ctrlTResults = await SearchCommandsAsync("Ctrl+T", vsCtx);
        Assert.Contains(ctrlTResults.Items, i => i.CommandId == IdeCommandRegistry.SearchEverywhere && i.ShortcutHint == "Ctrl+T");
        var ctrlPResults = await SearchCommandsAsync("Ctrl+P", vscodeCtx);
        Assert.Contains(ctrlPResults.Items, i => i.CommandId == IdeCommandRegistry.SearchEverywhere && i.ShortcutHint == "Ctrl+P");

        // 按 Ctrl+R 查找：VS 预设的重命名序列可反查，VS Code 下重命名为 F2
        var ctrlRResults = await SearchCommandsAsync("Ctrl+R", vsCtx);
        Assert.Contains(ctrlRResults.Items, i => i.CommandId == IdeCommandRegistry.EditRename && i.ShortcutHint == "Ctrl+R, Ctrl+R");
        var f2Results = await SearchCommandsAsync("F2", vscodeCtx);
        Assert.Contains(f2Results.Items, i => i.CommandId == IdeCommandRegistry.EditRename && i.ShortcutHint == "F2");

        // VS Code 下未绑定快捷键的命令仍出现在 EvaluateAll 与命令面板结果中，可按标题/命令 ID 执行
        const string unboundId = IdeCommandRegistry.EditGoToLastEdit;
        var vscodeEvaluated = registry.EvaluateAll(vscodeCtx);
        var unbound = Assert.Single(vscodeEvaluated, e => e.Descriptor.Id == unboundId);
        Assert.Null(unbound.ShortcutHint);
        Assert.True(unbound.Availability.CanExecute);

        var unboundSearch = await SearchCommandsAsync("最后编辑", vscodeCtx);
        var item = Assert.Single(unboundSearch.Items, i => i.CommandId == unboundId);
        Assert.Null(item.ShortcutHint);
        Assert.True(item.IsEnabled);

        var executed = 0;
        registry.BindHandler(unboundId, () => { executed++; });
        var route = await registry.ExecuteAsync(item.CommandId!, vscodeCtx);
        Assert.True(route.Executed);
        Assert.Null(route.Reason);
        Assert.Equal(1, executed);
    }

    [Fact]
    public void ShortcutHints_FollowCommandContextPresetAndPlatform()
    {
        var registry = NewRegistry();
        var vscodeWin = new IdeCommandContext
        {
            ShortcutPreset = ShortcutPreset.VSCode,
            Platform = IdePlatform.Windows,
            IsMacOs = false
        };
        var vsWin = vscodeWin with { ShortcutPreset = ShortcutPreset.VS };
        var vscodeMac = new IdeCommandContext
        {
            ShortcutPreset = ShortcutPreset.VSCode,
            Platform = IdePlatform.MacOs,
            IsMacOs = true
        };
        var vsMac = vscodeMac with { ShortcutPreset = ShortcutPreset.VS };

        // 同一命令随预设切换
        Assert.Equal("Ctrl+Shift+S", registry.GetShortcutHint(IdeCommandRegistry.FileSaveAs, vscodeWin));
        Assert.Null(registry.GetShortcutHint(IdeCommandRegistry.FileSaveAs, vsWin));
        Assert.Equal("Ctrl+K, S", registry.GetShortcutHint(IdeCommandRegistry.FileSaveAll, vscodeWin));
        Assert.Equal("Ctrl+Shift+S", registry.GetShortcutHint(IdeCommandRegistry.FileSaveAll, vsWin));
        Assert.Equal("Ctrl+P", registry.GetShortcutHint(IdeCommandRegistry.SearchEverywhere, vscodeWin));
        Assert.Equal("Ctrl+T", registry.GetShortcutHint(IdeCommandRegistry.SearchEverywhere, vsWin));
        Assert.Equal("Ctrl+K, Ctrl+C", registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, vscodeWin));
        Assert.Equal("Ctrl+K, Ctrl+C", registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, vsWin));
        Assert.Equal("Ctrl+F", registry.GetShortcutHint(IdeCommandRegistry.EditFind, vscodeWin));
        Assert.Equal("Ctrl+F", registry.GetShortcutHint(IdeCommandRegistry.EditFind, vsWin));

        // 同一命令随平台切换：VS Code 的 macOS 主提示为 Cmd；VS 保持物理 Ctrl
        Assert.Equal("Cmd+Shift+P", registry.GetShortcutHint(IdeCommandRegistry.SearchCommands, vscodeMac));
        Assert.Equal("Ctrl+Shift+P", registry.GetShortcutHint(IdeCommandRegistry.SearchCommands, vscodeWin));
        Assert.Equal("Ctrl+Shift+P", registry.GetShortcutHint(IdeCommandRegistry.SearchCommands, vsMac));
        Assert.Equal("Cmd+Shift+S", registry.GetShortcutHint(IdeCommandRegistry.FileSaveAs, vscodeMac));
        Assert.Null(registry.GetShortcutHint(IdeCommandRegistry.FileSaveAs, vsMac));
        Assert.Equal("Cmd+Alt+S", registry.GetShortcutHint(IdeCommandRegistry.FileSaveAll, vscodeMac));
        Assert.Equal("Ctrl+Shift+S", registry.GetShortcutHint(IdeCommandRegistry.FileSaveAll, vsMac));
        Assert.Equal("Cmd+K, Cmd+C", registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, vscodeMac));
        Assert.Equal("Ctrl+K, Ctrl+C", registry.GetShortcutHint(IdeCommandRegistry.EditCommentLines, vsMac));
        Assert.Equal("Cmd+P", registry.GetShortcutHint(IdeCommandRegistry.SearchEverywhere, vscodeMac));

        // EvaluateAll 输出的 ShortcutHint 与上下文一致
        var vscodeEval = registry.EvaluateAll(vscodeWin).ToDictionary(e => e.Descriptor.Id, StringComparer.Ordinal);
        var vsEval = registry.EvaluateAll(vsWin).ToDictionary(e => e.Descriptor.Id, StringComparer.Ordinal);
        Assert.Equal("Ctrl+P", vscodeEval[IdeCommandRegistry.SearchEverywhere].ShortcutHint);
        Assert.Equal("Ctrl+T", vsEval[IdeCommandRegistry.SearchEverywhere].ShortcutHint);
        Assert.Equal("Ctrl+F", vscodeEval[IdeCommandRegistry.EditFind].ShortcutHint);
        Assert.Equal("Ctrl+F", vsEval[IdeCommandRegistry.EditFind].ShortcutHint);
        Assert.Equal("Ctrl+G", vscodeEval[IdeCommandRegistry.EditGoToLine].ShortcutHint);
        Assert.Equal("Ctrl+G", vsEval[IdeCommandRegistry.EditGoToLine].ShortcutHint);
        Assert.Equal("F2", vscodeEval[IdeCommandRegistry.EditRename].ShortcutHint);
        Assert.Equal("Ctrl+R, Ctrl+R", vsEval[IdeCommandRegistry.EditRename].ShortcutHint);
    }
}
