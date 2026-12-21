using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using AvaloniaEdit.TextMate;
using IconPacks.Avalonia.Codicons;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Sessions;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Editor;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;
using TextMateSharp.Grammars;

namespace Old8Lang.Ide.Views;

partial class MainWindow
{
    private void ShowHoverPopup(string markdown, int line, int column, LspDiagnostic? diagnostic = null)
    {
        // 保留 _hoverLine/_hoverColumn/_activeHoverRange：同一符号上的鼠标微动不应关闭并延迟重开悬浮。
        CloseHoverPopup();

        var textView = CodeEditor.TextArea.TextView;
        textView.EnsureVisualLines();

        var anchorColumn = _activeHoverRange is not null && _activeHoverRange.Start.Line == line - 1
            ? Math.Max(1, _activeHoverRange.Start.Character + 1)
            : column;
        var anchorPos = new TextViewPosition(line, anchorColumn);
        var lineTop = textView.GetVisualPosition(anchorPos, VisualYPosition.LineTop) - textView.ScrollOffset;
        var lineBottom = textView.GetVisualPosition(anchorPos, VisualYPosition.LineBottom) - textView.ScrollOffset;
        var lineHeight = Math.Max(lineBottom.Y - lineTop.Y, textView.DefaultLineHeight);

        if (lineBottom.Y < 0 || lineTop.Y > textView.Bounds.Height)
        {
            return;
        }

        // 上下各留 6px 缓冲，确保向下弹出或自动向上翻转时均不覆盖当前行与鼠标指针，避免 PointerExited 闪烁循环。
        var anchorRect = new Rect(Math.Max(0, lineTop.X), lineTop.Y, 1, lineHeight)
            .Inflate(new Thickness(0, 6));

        var text = new TextBlock
        {
            Text = markdown,
            FontSize = 12,
            FontFamily = new FontFamily("SF Mono, Menlo, JetBrains Mono, Cascadia Code, Consolas, monospace"),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 420,
            MaxHeight = 240,
            Foreground = HoverForeground
        };

        var border = new Border
        {
            Background = HoverBackground,
            BorderBrush = HoverBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(9, 7),
            Child = text
        };
        if (diagnostic is not null && _vm?.ActiveTab is { } sourceTab)
        {
            var version = sourceTab.DocumentVersion;
            var actionHint = _vm?.GetShortcutHint(IdeCommandRegistry.EditContextActions);
            var fix = new Button
            {
                Content = string.IsNullOrWhiteSpace(actionHint)
                    ? "查看修复操作"
                    : $"查看修复操作  ({actionHint})",
                FontSize = 12
            };
            fix.Click += async (_, _) =>
            {
                HideHover();
                if (_vm?.ActiveTab != sourceTab || version != sourceTab.DocumentVersion ||
                    !sourceTab.Diagnostics.Contains(diagnostic)) return;
                await ShowCodeActionsAsync(diagnostic.Range, fixesOnly: true);
            };
            border.Child = null;
            border.Child = new StackPanel { Spacing = 6, Children = { text, fix } };
        }
        border.PointerEntered += (_, _) => CancelScheduledHoverClose();
        border.PointerExited += (_, _) => ScheduleHoverClose();
        _hoverPopupContent = border;

        _hoverPopup = new Popup
        {
            PlacementTarget = textView,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            PlacementRect = anchorRect,
            IsLightDismissEnabled = false,
            Child = border
        };
        _hoverPopup.Open();
    }

    private void ScheduleHoverClose()
    {
        CancelScheduledHoverClose();
        if (_hoverPopup is not { IsOpen: true } && _hoverCts is null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _hoverCloseCts = cts;
        _ = CloseHoverAfterGracePeriodAsync(cts.Token);
    }

    private async Task CloseHoverAfterGracePeriodAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(100, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested) return;
        if (CodeEditor.TextArea.TextView.IsPointerOver || _hoverPopupContent?.IsPointerOver == true)
        {
            return;
        }

        HideHover();
    }

    private void CancelScheduledHoverClose()
    {
        _hoverCloseCts?.Cancel();
        _hoverCloseCts = null;
    }

    private void HideHover()
    {
        CloseHoverPopup();
        _hoverLine = -1;
        _hoverColumn = -1;
        _activeHoverRange = null;
    }

    private void CloseHoverPopup()
    {
        CancelScheduledHoverClose();
        _hoverCts?.Cancel();
        _hoverCts = null;
        _hoverPopup?.Close();
        _hoverPopup = null;
        _hoverPopupContent = null;
    }

    // ==================== 统一快捷键分发与命令入口 ====================

    private string ResolveShortcutTitle(string commandId)
    {
        var registry = _vm?.CommandRegistry;
        return registry?.Find(commandId)?.Title ?? commandId;
    }

    private static string CanonicalShortcutKey(IdeKey key, IdeKeyModifiers modifiers) =>
        $"{(int)key}:{(int)modifiers}";

    private static KeyGesture? BuildKeyGesture(ShortcutGesture step)
    {
        var key = ShortcutKeyMapper.ToAvaloniaKey(step.Key);
        if (key == Key.None) return null;
        return new KeyGesture(key, ShortcutKeyMapper.ToAvaloniaModifiers(step.Modifiers));
    }

    /// <summary>由焦点、浮层、补全与文本输入控件推导快捷键分发上下文。</summary>
    private ShortcutFocusKind ResolveShortcutFocus()
    {
        if (_vm is null) return ShortcutFocusKind.Popup;
        // 悬停文档不抢焦点、属纯阅读提示，不能把常规快捷键整体判为 Popup 而失效；
        // 仅补全弹窗按 Popup 处理，菜单/下拉项由下方焦点祖先判定覆盖。
        if (_completionWindow is not null)
        {
            return ShortcutFocusKind.Popup;
        }

        if (_vm.Settings.IsOpen || _vm.UnifiedSearch.IsOpen || _vm.NewProject.IsOpen)
        {
            return ShortcutFocusKind.Overlay;
        }

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (focused is null) return ShortcutFocusKind.UiControl;

        var visualAncestors = focused is Visual visual
            ? visual.GetSelfAndVisualAncestors().ToList()
            : [];
        var logicalAncestors = focused is ILogical logical
            ? logical.GetSelfAndLogicalAncestors().ToList()
            : [];

        // 弹出层：桌面 PopupRoot 是独立 TopLevel；Overlay 模式为 OverlayPopupHost；
        // 菜单项与 ComboBox 下拉项可能只在逻辑祖先里关联到 Popup/ComboBox。
        if ((focused is Visual focusedVisual && TopLevel.GetTopLevel(focusedVisual) is PopupRoot) ||
            visualAncestors.Any(a => a is PopupRoot or OverlayPopupHost or Popup or MenuItem or ComboBoxItem) ||
            logicalAncestors.Any(a => a is Popup or MenuItem or ComboBoxItem))
        {
            return ShortcutFocusKind.Popup;
        }

        // 局部输入控件优先：搜索框、终端输入、表单输入与设置搜索框都先按文本输入处理。
        // 编辑器内 SearchPanel 的搜索/替换框是 TextArea 的视觉子节点，必须先于编辑器正文判定。
        if (visualAncestors.Any(a => a is TextBox or ComboBox or NumericUpDown or AutoCompleteBox) ||
            logicalAncestors.Any(a => a is TextBox or ComboBox or NumericUpDown or AutoCompleteBox))
        {
            return ShortcutFocusKind.TextInput;
        }

        if (focused is TextArea || visualAncestors.Contains(CodeEditor) || visualAncestors.Any(a => a is TextArea))
        {
            return ShortcutFocusKind.Editor;
        }

        return ShortcutFocusKind.UiControl;
    }

    private void ApplyShortcutDispatchResult(ShortcutDispatchResult result, KeyEventArgs e)
    {
        if (_vm is null) return;
        switch (result.Kind)
        {
            case ShortcutDispatchKind.PassThrough:
                if (!_shortcutDispatcher.HasPendingSequence)
                {
                    StopShortcutSequenceTimer();
                }

                if (result.StatusMessage is not null)
                {
                    _vm.SetShortcutHint(null);
                    _vm.StatusBarMessage = result.StatusMessage;
                }
                else if (!_shortcutDispatcher.HasPendingSequence)
                {
                    // 若等待状态因焦点/输入法变化被清空，同步收起残留的序列提示。
                    _vm.SetShortcutHint(null);
                }

                break;

            case ShortcutDispatchKind.Swallow:
                e.Handled = true;
                if (_shortcutDispatcher.HasPendingSequence)
                {
                    // 序列等待期间忽略重复前缀键，保留等待状态与提示。
                    break;
                }

                StopShortcutSequenceTimer();
                _vm.SetShortcutHint(null);
                if (result.StatusMessage is not null)
                {
                    _vm.StatusBarMessage = result.StatusMessage;
                }

                break;

            case ShortcutDispatchKind.Execute:
                // 命中即同步消费事件，再异步执行；禁用原因由统一注册表给出且不降级。
                e.Handled = true;
                StopShortcutSequenceTimer();
                _vm.SetShortcutHint(null);
                HideHover();
                var notice = result.StatusMessage;
                if (notice is not null)
                {
                    _vm.StatusBarMessage = notice;
                }

                if (!string.IsNullOrWhiteSpace(result.CommandId))
                {
                    _ = ExecuteShortcutCommandAsync(result.CommandId!, notice);
                }

                break;

            case ShortcutDispatchKind.SequenceWaiting:
                e.Handled = true;
                _vm.SetShortcutHint(result.StatusMessage);
                StartShortcutSequenceTimer();
                break;
        }
    }

    private async Task ExecuteShortcutCommandAsync(string commandId, string? notice = null)
    {
        if (_vm is null) return;
        try
        {
            await _vm.ExecuteShortcutCommandAsync(commandId);
        }
        catch (Exception ex)
        {
            _vm.StatusBarMessage = $"快捷键执行失败：{ex.Message}";
        }

        if (notice is not null)
        {
            var after = _vm.StatusBarMessage;
            if (!string.Equals(after, notice, StringComparison.Ordinal))
            {
                _vm.StatusBarMessage = string.IsNullOrWhiteSpace(after) ? notice : $"{notice}；{after}";
            }
        }
    }

    private void StartShortcutSequenceTimer()
    {
        _shortcutSequenceTimer.Stop();
        _shortcutSequenceTimer.Interval = TimeSpan.FromMilliseconds(_shortcutDispatcher.SequenceTimeoutMs);
        _shortcutSequenceTimer.Start();
    }

    private void StopShortcutSequenceTimer() => _shortcutSequenceTimer.Stop();

    private void OnShortcutSequenceTimerTick(object? sender, EventArgs e)
    {
        _shortcutSequenceTimer.Stop();
        var notice = _shortcutDispatcher.ExpireIfNeeded(DateTimeOffset.UtcNow);
        if (notice is null)
        {
            // 计时器偶发提前触发：仍处于等待则继续计时；否则收起可能残留的提示。
            if (_shortcutDispatcher.HasPendingSequence)
            {
                _shortcutSequenceTimer.Start();
            }
            else
            {
                _vm?.SetShortcutHint(null);
            }

            return;
        }

        if (_vm is null) return;
        _vm.SetShortcutHint(null);
        _vm.StatusBarMessage = notice;
    }

    private void ResetShortcutSequence()
    {
        _shortcutDispatcher.Reset();
        StopShortcutSequenceTimer();
        _vm?.SetShortcutHint(null);
    }

    private void OnShortcutPresetChanged(ShortcutPreset preset)
    {
        ResetShortcutSequence();
        RebuildNativeMenu();
    }

    private static readonly (string Header, string?[] Entries)[] NativeMenuLayout =
    [
        ("文件",
        [
            IdeCommandRegistry.FileNewProject, null,
            IdeCommandRegistry.FileOpen, IdeCommandRegistry.FileOpenFolder, null,
            IdeCommandRegistry.FileSave, IdeCommandRegistry.FileSaveAll, IdeCommandRegistry.FileSaveAs, null,
            IdeCommandRegistry.FileCloseTab
        ]),
        ("编辑",
        [
            IdeCommandRegistry.EditFind, IdeCommandRegistry.EditReplace, IdeCommandRegistry.EditGoToLine, null,
            IdeCommandRegistry.EditCommentLines, IdeCommandRegistry.EditUncommentLines,
            IdeCommandRegistry.EditToggleComment, IdeCommandRegistry.EditFormat, null,
            IdeCommandRegistry.EditGoToDefinition, IdeCommandRegistry.EditFindReferences, IdeCommandRegistry.EditRename,
            IdeCommandRegistry.EditChangeSignatureImpact, null,
            IdeCommandRegistry.EditContextActions, IdeCommandRegistry.EditComplete
        ]),
        ("视图",
        [
            IdeCommandRegistry.SearchEverywhere, IdeCommandRegistry.SearchCommands, IdeCommandRegistry.SearchInProject, null,
            IdeCommandRegistry.ViewShowProblems, IdeCommandRegistry.ViewNextProblem, IdeCommandRegistry.ViewPreviousProblem,
            IdeCommandRegistry.ViewShowOutput, null,
            IdeCommandRegistry.ViewToggleLeftSidebar, IdeCommandRegistry.ViewToggleNavFiles,
            IdeCommandRegistry.ViewToggleNavOutline, IdeCommandRegistry.ViewToggleNavSearch,
            IdeCommandRegistry.ViewToggleNavDebug, IdeCommandRegistry.ViewToggleBottomArea,
            IdeCommandRegistry.ViewToggleRightInspector, null,
            IdeCommandRegistry.AppOpenSettings, IdeCommandRegistry.ViewResetLayout
        ]),
        ("运行",
        [
            IdeCommandRegistry.RunStart, IdeCommandRegistry.RunStop, IdeCommandRegistry.BuildStart,
            IdeCommandRegistry.RunSyntaxCheck, IdeCommandRegistry.RunProfile,
            IdeCommandRegistry.RunProjectEntry, IdeCommandRegistry.RunLastScript
        ]),
        ("调试",
        [
            ShortcutBindingTable.DebugStartOrContinueCommandId, IdeCommandRegistry.DebugStop, null,
            IdeCommandRegistry.DebugStepOver, IdeCommandRegistry.DebugStepIn, IdeCommandRegistry.DebugStepOut, null,
            IdeCommandRegistry.DebugToggleBreakpoint, IdeCommandRegistry.DebugPause
        ])
    ];

    /// <summary>
    /// 按当前预设/平台重建 macOS 原生菜单：标题与快捷键从统一注册表和绑定表派生，
    /// 菜单项走同一命令入口；接管全局单步组合的菜单项加入排除集合，避免与窗口重复触发。
    /// 只挂载一次根 NativeMenu，之后原地清空/重填同一个根的 Items（Avalonia 12.2.1 在 macOS 上
    /// 替换根 NativeMenu 会因 exporter 仍持有旧实例而抛异常）。
    /// </summary>
    private void RebuildNativeMenu()
    {
        if (_vm is null) return;
        _nativeMenuGestureKeys.Clear();
        var root = _nativeMenuRoot ?? NativeMenu.GetMenu(this);
        var attach = root is null;
        root ??= new NativeMenu();
        root.Items.Clear();
        foreach (var (header, entries) in NativeMenuLayout)
        {
            var submenu = new NativeMenu();
            foreach (var entry in entries)
            {
                if (string.IsNullOrEmpty(entry))
                {
                    submenu.Items.Add(new NativeMenuItemSeparator());
                    continue;
                }

                submenu.Items.Add(CreateNativeMenuItem(entry));
            }

            root.Items.Add(new NativeMenuItem(header) { Menu = submenu });
        }

        _nativeMenuRoot = root;
        if (attach)
        {
            NativeMenu.SetMenu(this, root);
        }
    }

    private NativeMenuItem CreateNativeMenuItem(string commandId)
    {
        var preset = _vm?.ShortcutPreset ?? ShortcutPreset.VSCode;
        var platform = ShortcutFormatting.DetectCurrentPlatform();
        var table = ShortcutBindingTable.Default;
        var title = (string.Equals(commandId, ShortcutBindingTable.DebugStartOrContinueCommandId, StringComparison.Ordinal)
                        ? null
                        : _vm?.CommandRegistry.Find(commandId)?.Title)
                    ?? ShortcutBindingTable.GetCommandDisplayTitle(commandId)
                    ?? commandId;
        var bindings = table.GetBindingsForCommand(commandId, preset, platform);
        var primary = bindings.FirstOrDefault(b => b.IsPrimaryHint) ?? bindings.FirstOrDefault();
        var hint = table.GetHint(commandId, preset, platform);
        var header = title;
        KeyGesture? gesture = null;

        // 全局单步键位由原生菜单接管（仅 macOS，菜单作为系统快捷键/功能键的可见入口）；
        // 编辑器作用域与连续按键不设为菜单快捷键，仍由窗口分发按焦点策略处理。
        if (OperatingSystem.IsMacOS() &&
            primary is not null &&
            !primary.IsSequence &&
            primary.Scope == ShortcutScope.Global &&
            primary.Platform == platform)
        {
            gesture = BuildKeyGesture(primary.Steps[0]);
            if (gesture is not null)
            {
                _nativeMenuGestureKeys.Add(CanonicalShortcutKey(primary.Steps[0].Key, primary.Steps[0].Modifiers));
            }
        }

        if (gesture is null && !string.IsNullOrWhiteSpace(hint))
        {
            header = $"{title} ({hint})";
        }

        var item = new NativeMenuItem(header) { Gesture = gesture };
        item.Click += async (_, _) =>
        {
            if (_vm is null) return;
            try
            {
                await _vm.ExecuteShortcutCommandAsync(commandId);
            }
            catch (Exception ex)
            {
                _vm.StatusBarMessage = $"菜单命令执行失败：{ex.Message}";
            }
        };
        return item;
    }

} 
