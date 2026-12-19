namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// 桌面 IDE 快捷键绑定表（预设、平台、作用域、按键序列与命令 ID 的唯一事实来源）。
/// 提示、分发、命令面板、原生菜单、工具栏与设置页都从本表派生，避免多处各自维护。
/// </summary>
public sealed class ShortcutBindingTable
{
    /// <summary>F5 的合成命令 ID：由 <see cref="ResolveCommandId"/> 按调试状态解析为启动或继续。</summary>
    public const string DebugStartOrContinueCommandId = "debug.startOrContinue";

    public const int DefaultSequenceTimeoutMs = 2000;

    private static readonly IReadOnlyDictionary<string, string> SyntheticTitles =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [DebugStartOrContinueCommandId] = "启动或继续调试"
        };

    private static readonly IReadOnlyDictionary<string, string> SequenceShortLabels =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [IdeCommandRegistry.EditCommentLines] = "注释",
            [IdeCommandRegistry.EditUncommentLines] = "取消注释",
            [IdeCommandRegistry.EditFormat] = "格式化",
            [IdeCommandRegistry.ViewShowProblems] = "显示问题",
            [IdeCommandRegistry.EditFind] = "查找",
            [IdeCommandRegistry.EditReplace] = "替换",
            [IdeCommandRegistry.EditGoToLine] = "转到行",
            [IdeCommandRegistry.EditRename] = "重命名"
        };

    private static readonly ShortcutBindingTable DefaultInstance = CreateDefault();

    private readonly IReadOnlyList<ShortcutBinding> _bindings;
    private readonly Dictionary<(ShortcutPreset Preset, IdePlatform Platform), IReadOnlyList<ShortcutBinding>> _byPresetPlatform;

    private ShortcutBindingTable(IReadOnlyList<ShortcutBinding> bindings)
    {
        _bindings = bindings;
        _byPresetPlatform = bindings
            .GroupBy(b => (b.Preset, b.Platform))
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ShortcutBinding>)g.OrderBy(b => b.Order).ToArray());
    }

    public static ShortcutBindingTable Default => DefaultInstance;

    public IReadOnlyList<ShortcutBinding> Bindings => _bindings;

    public static IReadOnlyList<ShortcutPreset> SupportedPresets { get; } =
        [ShortcutPreset.VSCode, ShortcutPreset.VS];

    public static string GetPresetDisplayName(ShortcutPreset preset) => preset switch
    {
        ShortcutPreset.VS => "VS",
        _ => "VS Code"
    };

    public static ShortcutPreset ParsePreset(string? text) => ShortcutPresetJsonConverter.Parse(text);

    public static string? GetCommandDisplayTitle(string commandId, Func<string, string>? titleResolver = null)
    {
        if (SyntheticTitles.TryGetValue(commandId, out var synthetic)) return synthetic;
        var resolved = titleResolver?.Invoke(commandId);
        return string.IsNullOrWhiteSpace(resolved) ? null : resolved;
    }

    /// <summary>序列状态栏提示使用的短标签（如 Ctrl+K 的 C 注释 / D 格式化）。</summary>
    public static string GetSequenceShortLabel(string commandId, Func<string, string>? titleResolver = null)
    {
        if (SequenceShortLabels.TryGetValue(commandId, out var label)) return label;
        return GetCommandDisplayTitle(commandId, titleResolver) ?? commandId;
    }

    /// <summary>返回指定预设/平台下的全部绑定（按加入顺序）。</summary>
    public IReadOnlyList<ShortcutBinding> GetBindings(ShortcutPreset preset, IdePlatform platform) =>
        _byPresetPlatform.TryGetValue((preset, platform), out var list) ? list : [];

    /// <summary>找出与给定完整按键序列精确匹配的绑定（可能跨作用域，由分发器按焦点过滤）。</summary>
    public IReadOnlyList<ShortcutBinding> FindExact(
        ShortcutPreset preset,
        IdePlatform platform,
        IReadOnlyList<ShortcutGesture> steps) =>
        GetBindings(preset, platform).Where(b => StepsEqual(b.Steps, steps)).ToArray();

    /// <summary>找出以给定按键作为第一步的序列绑定（如 Ctrl+K 开头）。</summary>
    public IReadOnlyList<ShortcutBinding> FindSequencesByPrefix(
        ShortcutPreset preset,
        IdePlatform platform,
        ShortcutGesture firstStep) =>
        GetBindings(preset, platform)
            .Where(b => b.Steps.Count > 1 && b.Steps[0] == firstStep)
            .ToArray();

    /// <summary>按命令 ID 查询绑定；调试启动/继续命令映射到 F5 合成绑定。</summary>
    public IReadOnlyList<ShortcutBinding> GetBindingsForCommand(
        string commandId,
        ShortcutPreset preset,
        IdePlatform platform)
    {
        var lookupId = NormalizeCommandId(commandId);
        return GetBindings(preset, platform)
            .Where(b => string.Equals(b.CommandId, lookupId, StringComparison.Ordinal))
            .OrderByDescending(b => b.IsPrimaryHint)
            .ThenByDescending(b => b.Order)
            .ToArray();
    }

    /// <summary>
    /// 当前预设与平台下某个命令的主快捷键提示；未绑定返回 null。
    /// </summary>
    public string? GetHint(string commandId, ShortcutPreset preset, IdePlatform platform)
    {
        var bindings = GetBindingsForCommand(commandId, preset, platform);
        if (bindings.Count == 0)
        {
            return null;
        }

        var primary = bindings.FirstOrDefault(b => b.IsPrimaryHint) ?? bindings[0];
        return primary.DisplayText;
    }

    /// <summary>返回某命令在指定预设/平台的全部绑定展示（主键在前，其余按加入顺序倒序）。</summary>
    public IReadOnlyList<ShortcutBindingDisplay> GetBindingDisplays(
        string commandId,
        ShortcutPreset preset,
        IdePlatform platform) =>
        GetBindingsForCommand(commandId, preset, platform)
            .Select(b => new ShortcutBindingDisplay(b.CommandId, b.DisplayText, b.Scope, b.IsPrimaryHint, b.Stage))
            .ToArray();

    /// <summary>
    /// 命令的固有作用域：只要在任一预设/平台的绑定中被登记为编辑器作用域即为编辑器，否则为全局。
    /// 用于设置页给当前预设下未绑定的命令标注作用域。
    /// </summary>
    public ShortcutScope GetIntendedScope(string commandId)
    {
        var lookupId = NormalizeCommandId(commandId);
        return _bindings.Any(b =>
            string.Equals(b.CommandId, lookupId, StringComparison.Ordinal) && b.Scope == ShortcutScope.Editor)
            ? ShortcutScope.Editor
            : ShortcutScope.Global;
    }

    /// <summary>命令在其它平台与当前平台次要绑定上的别名说明，用于设置页展示。</summary>
    public string? GetPlatformAliasText(string commandId, ShortcutPreset preset, IdePlatform platform)
    {
        var current = GetBindingsForCommand(commandId, preset, platform);
        var primary = (current.FirstOrDefault(b => b.IsPrimaryHint) ?? current.FirstOrDefault())?.DisplayText;
        var aliases = new List<string>();

        // 同平台其它绑定（同一命令在同一预设/平台的次要绑定）
        foreach (var binding in current)
        {
            if (string.Equals(binding.DisplayText, primary, StringComparison.Ordinal)) continue;
            AddAlias(aliases, $"别名：{binding.DisplayText}");
        }

        // 其它平台与当前主键不同的全部绑定（包含被保留的旧平台主键，如 Windows 上查看 macOS 的 Cmd 别名）
        var windowsDisplays = CollectOtherPlatformDisplays(commandId, preset, IdePlatform.Windows, primary);
        var linuxDisplays = CollectOtherPlatformDisplays(commandId, preset, IdePlatform.Linux, primary);
        var macDisplays = CollectOtherPlatformDisplays(commandId, preset, IdePlatform.MacOs, primary);

        if (platform is IdePlatform.Windows or IdePlatform.Linux)
        {
            if (platform == IdePlatform.Windows)
            {
                AddPlatformAlias(aliases, "Linux", linuxDisplays);
            }
            else
            {
                AddPlatformAlias(aliases, "Windows", windowsDisplays);
            }
        }
        else
        {
            if (windowsDisplays.Count > 0 &&
                windowsDisplays.SequenceEqual(linuxDisplays, StringComparer.Ordinal))
            {
                AddPlatformAlias(aliases, "Windows/Linux", windowsDisplays);
            }
            else
            {
                AddPlatformAlias(aliases, "Windows", windowsDisplays);
                AddPlatformAlias(aliases, "Linux", linuxDisplays);
            }
        }

        if (platform != IdePlatform.MacOs)
        {
            AddPlatformAlias(aliases, "macOS", macDisplays);
        }

        if (string.Equals(commandId, IdeCommandRegistry.SearchEverywhere, StringComparison.Ordinal) &&
            !string.Equals(primary, "双 Shift", StringComparison.Ordinal))
        {
            AddAlias(aliases, "别名：双 Shift");
        }

        return aliases.Count == 0 ? null : string.Join("；", aliases);
    }

    private IReadOnlyList<string> CollectOtherPlatformDisplays(
        string commandId,
        ShortcutPreset preset,
        IdePlatform platform,
        string? primary)
    {
        var result = new List<string>();
        foreach (var binding in GetBindingsForCommand(commandId, preset, platform))
        {
            if (string.Equals(binding.DisplayText, primary, StringComparison.Ordinal)) continue;
            if (!result.Contains(binding.DisplayText, StringComparer.Ordinal))
            {
                result.Add(binding.DisplayText);
            }
        }

        return result;
    }

    private static void AddAlias(List<string> aliases, string entry)
    {
        if (!aliases.Contains(entry, StringComparer.Ordinal))
        {
            aliases.Add(entry);
        }
    }

    private static void AddPlatformAlias(List<string> aliases, string label, IReadOnlyList<string> displays)
    {
        if (displays.Count == 0) return;
        AddAlias(aliases, $"{label}：{string.Join(" / ", displays)}");
    }

    /// <summary>F5 合成命令按调试状态解析为 debug.continue 或 debug.start；其它命令原样返回。</summary>
    public static string ResolveCommandId(string commandId, IdeCommandContext? context)
    {
        if (!string.Equals(commandId, DebugStartOrContinueCommandId, StringComparison.Ordinal))
        {
            return commandId;
        }

        return context?.CanDebugContinue == true
            ? IdeCommandRegistry.DebugContinue
            : IdeCommandRegistry.DebugStart;
    }

    public static string NormalizeCommandId(string commandId) => commandId switch
    {
        IdeCommandRegistry.DebugStart or IdeCommandRegistry.DebugContinue => DebugStartOrContinueCommandId,
        _ => commandId
    };

    /// <summary>
    /// 校验同一预设/平台/有效作用域内是否存在重复绑定或单键与序列前缀冲突。
    /// 返回空列表表示无冲突。
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        foreach (var preset in Enum.GetValues<ShortcutPreset>())
        {
            foreach (var platform in Enum.GetValues<IdePlatform>())
            {
                var bindings = GetBindings(preset, platform);
                for (var i = 0; i < bindings.Count; i++)
                {
                    var a = bindings[i];
                    if (a.CommandId is not { Length: > 0 } ||
                        a.Steps.Count == 0 ||
                        a.Steps.Any(s => !s.IsValid))
                    {
                        errors.Add($"{preset}/{platform}: 存在无效绑定（命令 {a.CommandId}）");
                        continue;
                    }

                    for (var j = i + 1; j < bindings.Count; j++)
                    {
                        var b = bindings[j];
                        if (StepsEqual(a.Steps, b.Steps))
                        {
                            errors.Add(
                                $"{preset}/{platform}: 重复绑定 {ShortcutFormatting.FormatSteps(a.Steps, platform)}（{a.CommandId} 与 {b.CommandId}）");
                        }
                        else if (IsStrictPrefix(a.Steps, b.Steps) || IsStrictPrefix(b.Steps, a.Steps))
                        {
                            errors.Add(
                                $"{preset}/{platform}: 单键与序列前缀冲突 {ShortcutFormatting.FormatSteps(a.Steps, platform)}（{a.CommandId}）与 {ShortcutFormatting.FormatSteps(b.Steps, platform)}（{b.CommandId}）");
                        }
                    }
                }
            }
        }

        return errors;
    }

    /// <summary>
    /// 计算从 <paramref name="from"/> 预切换到 <paramref name="to"/> 预设时各按键用途的变化：
    /// 改变用途（重绑）、新增、移除。用于切换前列出将改变用途的键。
    /// </summary>
    public IReadOnlyList<ShortcutPresetChange> DiffPresets(
        ShortcutPreset from,
        ShortcutPreset to,
        IdePlatform platform,
        Func<string, string>? titleResolver = null)
    {
        var oldMap = BuildEffectiveMap(from, platform);
        var newMap = BuildEffectiveMap(to, platform);
        var keys = oldMap.Keys.Union(newMap.Keys, StringComparer.Ordinal).ToArray();
        var changes = new List<ShortcutPresetChange>(keys.Length);

        foreach (var key in keys)
        {
            oldMap.TryGetValue(key, out var oldBinding);
            newMap.TryGetValue(key, out var newBinding);
            var oldId = oldBinding?.CommandId;
            var newId = newBinding?.CommandId;
            if (string.Equals(oldId, newId, StringComparison.Ordinal)) continue;

            var gesture = newBinding?.DisplayText ?? oldBinding?.DisplayText ?? key;
            var kind = oldId is null
                ? ShortcutPresetChangeKind.Added
                : newId is null
                    ? ShortcutPresetChangeKind.Removed
                    : ShortcutPresetChangeKind.Changed;
            changes.Add(new ShortcutPresetChange(
                kind,
                gesture,
                oldId,
                newId,
                oldId is null ? null : GetCommandDisplayTitle(oldId, titleResolver) ?? oldId,
                newId is null ? null : GetCommandDisplayTitle(newId, titleResolver) ?? newId));
        }

        return changes
            .OrderBy(c => c.Kind == ShortcutPresetChangeKind.Changed ? 0 : c.Kind == ShortcutPresetChangeKind.Removed ? 1 : 2)
            .ThenBy(c => c.Gesture, StringComparer.Ordinal)
            .ToArray();
    }

    private Dictionary<string, ShortcutBinding> BuildEffectiveMap(ShortcutPreset preset, IdePlatform platform)
    {
        var map = new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
        foreach (var binding in GetBindings(preset, platform))
        {
            map[StepsKey(binding.Steps)] = binding;
        }

        return map;
    }

    private static string StepsKey(IReadOnlyList<ShortcutGesture> steps) =>
        string.Join(';', steps.Select(s => $"{(int)s.Modifiers}:{(int)s.Key}"));

    private static bool StepsEqual(IReadOnlyList<ShortcutGesture> a, IReadOnlyList<ShortcutGesture> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i]) return false;
        }

        return true;
    }

    private static bool IsStrictPrefix(IReadOnlyList<ShortcutGesture> shorter, IReadOnlyList<ShortcutGesture> longer)
    {
        if (shorter.Count >= longer.Count) return false;
        for (var i = 0; i < shorter.Count; i++)
        {
            if (shorter[i] != longer[i]) return false;
        }

        return true;
    }

    private static ShortcutBindingTable CreateDefault()
    {
        var builder = new Builder();
        AddVSCodeBindings(builder);
        AddVisualStudioBindings(builder);
        return new ShortcutBindingTable(builder.Build());
    }

    /// <summary>
    /// VS Code 官方默认键位（US 键盘）：macOS 使用 Cmd（Meta），Windows/Linux 使用 Ctrl；
    /// 官方明确使用 Control/Alt 的组合（如 macOS Ctrl+G、Ctrl+Space、Option+Cmd+F 等）按平台分别登记。
    /// IDE 特有扩展键位（右侧检查器）在注释中明确标识，不冒充官方默认。
    /// </summary>
    private static void AddVSCodeBindings(Builder builder)
    {
        const ShortcutPreset p = ShortcutPreset.VSCode;
        const ShortcutScope s = ShortcutScope.Global;
        const ShortcutScope e = ShortcutScope.Editor;
        const IdeKeyModifiers none = IdeKeyModifiers.None;
        const IdeKeyModifiers ctrl = IdeKeyModifiers.Control;
        const IdeKeyModifiers meta = IdeKeyModifiers.Meta;
        const IdeKeyModifiers shift = IdeKeyModifiers.Shift;
        const IdeKeyModifiers alt = IdeKeyModifiers.Alt;

        // 文件管理
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.FileNewProject, IdeKey.N, shift, 1);
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.FileOpen, IdeKey.O, none, 1);
        AddSequence(builder, p, s, IdeCommandRegistry.FileOpenFolder, ShortcutPlatforms.MacOs, 1,
            new ShortcutGesture(IdeKey.K, meta), new ShortcutGesture(IdeKey.O, meta));
        AddSequence(builder, p, s, IdeCommandRegistry.FileOpenFolder, ShortcutPlatforms.NonMac, 1,
            new ShortcutGesture(IdeKey.K, ctrl), new ShortcutGesture(IdeKey.O, ctrl));
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.FileSave, IdeKey.S, none, 1);
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.FileSaveAs, IdeKey.S, shift, 1);
        // Save All：macOS Option+Cmd+S；Windows/Linux Ctrl+K S（第二键不带修饰键，与 VS Code 默认一致）
        AddSingle(builder, p, s, IdeCommandRegistry.FileSaveAll, ShortcutPlatforms.MacOs, 1,
            new ShortcutGesture(IdeKey.S, alt | meta));
        AddSequence(builder, p, s, IdeCommandRegistry.FileSaveAll, ShortcutPlatforms.NonMac, 1,
            new ShortcutGesture(IdeKey.K, ctrl), new ShortcutGesture(IdeKey.S, none));
        // 关闭标签：macOS Cmd+W；Windows Ctrl+F4；Linux Ctrl+W
        AddSingle(builder, p, s, IdeCommandRegistry.FileCloseTab, ShortcutPlatforms.MacOs, 1,
            new ShortcutGesture(IdeKey.W, meta));
        AddSingle(builder, p, s, IdeCommandRegistry.FileCloseTab, ShortcutPlatforms.Windows, 1,
            new ShortcutGesture(IdeKey.F4, ctrl));
        AddSingle(builder, p, s, IdeCommandRegistry.FileCloseTab, ShortcutPlatforms.Linux, 1,
            new ShortcutGesture(IdeKey.W, ctrl));

        // 偏好与搜索（VS Code 默认）
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.AppOpenSettings, IdeKey.Comma, none, 1);
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.SearchEverywhere, IdeKey.P, none, 1);
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.SearchCommands, IdeKey.P, shift, 1);
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.SearchInProject, IdeKey.F, shift, 1);
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.ViewShowProblems, IdeKey.M, shift, 1);
        AddAll(builder, p, s, IdeCommandRegistry.ViewNextProblem, IdeKey.F8, none, 1);
        AddAll(builder, p, s, IdeCommandRegistry.ViewPreviousProblem, IdeKey.F8, shift, 1);
        // Show Output：macOS Cmd+Shift+U；Windows Ctrl+Shift+U；Linux Ctrl+K Ctrl+H
        AddSingle(builder, p, s, IdeCommandRegistry.ViewShowOutput, ShortcutPlatforms.MacOs, 1,
            new ShortcutGesture(IdeKey.U, meta | shift));
        AddSingle(builder, p, s, IdeCommandRegistry.ViewShowOutput, ShortcutPlatforms.Windows, 1,
            new ShortcutGesture(IdeKey.U, ctrl | shift));
        AddSequence(builder, p, s, IdeCommandRegistry.ViewShowOutput, ShortcutPlatforms.Linux, 1,
            new ShortcutGesture(IdeKey.K, ctrl), new ShortcutGesture(IdeKey.H, ctrl));

        // 视图与面板（VS Code 官方默认 + 明确标注的 IDE 扩展）
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.ViewToggleLeftSidebar, IdeKey.B, none, 1);
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.ViewToggleNavFiles, IdeKey.E, shift, 1);
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.ViewToggleNavOutline, IdeKey.O, shift, 1);
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.ViewToggleNavDebug, IdeKey.D, shift, 1);
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.ViewToggleBottomArea, IdeKey.J, none, 1);
        // IDE 扩展：VS Code 无右侧检查器命令，保留 Ctrl/Cmd+Alt+0 作为本 IDE 面板开关
        AddSingle(builder, p, s, IdeCommandRegistry.ViewToggleRightInspector, ShortcutPlatforms.MacOs, 1,
            new ShortcutGesture(IdeKey.D0, alt | meta));
        AddSingle(builder, p, s, IdeCommandRegistry.ViewToggleRightInspector, ShortcutPlatforms.NonMac, 1,
            new ShortcutGesture(IdeKey.D0, ctrl | alt));

        // 编辑、导航与重构
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.EditContextActions, IdeKey.Period, none, 1);
        AddAll(builder, p, e, IdeCommandRegistry.EditComplete, IdeKey.Space, ctrl, 1);
        // Format Document：macOS/Windows Shift+Alt+F；Linux Ctrl+Shift+I
        AddSingle(builder, p, e, IdeCommandRegistry.EditFormat, ShortcutPlatforms.MacOs, 1,
            new ShortcutGesture(IdeKey.F, shift | alt));
        AddSingle(builder, p, e, IdeCommandRegistry.EditFormat, ShortcutPlatforms.Windows, 1,
            new ShortcutGesture(IdeKey.F, shift | alt));
        AddSingle(builder, p, e, IdeCommandRegistry.EditFormat, ShortcutPlatforms.Linux, 1,
            new ShortcutGesture(IdeKey.I, ctrl | shift));
        AddPrimarySingle(builder, p, e, IdeCommandRegistry.EditToggleComment, IdeKey.Slash, none, 1);
        AddPrimarySequence(builder, p, e, IdeCommandRegistry.EditCommentLines, IdeKey.K, IdeKey.C, 1);
        AddPrimarySequence(builder, p, e, IdeCommandRegistry.EditUncommentLines, IdeKey.K, IdeKey.U, 1);
        AddPrimarySingle(builder, p, e, IdeCommandRegistry.EditFind, IdeKey.F, none, 1);
        // Replace：macOS Option+Cmd+F；Windows/Linux Ctrl+H
        AddSingle(builder, p, e, IdeCommandRegistry.EditReplace, ShortcutPlatforms.MacOs, 1,
            new ShortcutGesture(IdeKey.F, alt | meta));
        AddSingle(builder, p, e, IdeCommandRegistry.EditReplace, ShortcutPlatforms.NonMac, 1,
            new ShortcutGesture(IdeKey.H, ctrl));
        // Go to Line：三平台均为 Control+G（macOS 官方为 Ctrl+G）
        AddAll(builder, p, e, IdeCommandRegistry.EditGoToLine, IdeKey.G, ctrl, 1);
        AddAll(builder, p, e, IdeCommandRegistry.EditGoToDefinition, IdeKey.F12, none, 1);
        AddAll(builder, p, e, IdeCommandRegistry.EditFindReferences, IdeKey.F12, shift, 1);
        AddAll(builder, p, e, IdeCommandRegistry.EditRename, IdeKey.F2, none, 1);
        // Expand/Shrink AST Selection：macOS Ctrl+Shift+Cmd+Right/Left；Windows/Linux Shift+Alt+Right/Left
        AddSingle(builder, p, e, IdeCommandRegistry.EditExpandSelection, ShortcutPlatforms.MacOs, 1,
            new ShortcutGesture(IdeKey.Right, ctrl | shift | meta));
        AddSingle(builder, p, e, IdeCommandRegistry.EditExpandSelection, ShortcutPlatforms.NonMac, 1,
            new ShortcutGesture(IdeKey.Right, shift | alt));
        AddSingle(builder, p, e, IdeCommandRegistry.EditShrinkSelection, ShortcutPlatforms.MacOs, 1,
            new ShortcutGesture(IdeKey.Left, ctrl | shift | meta));
        AddSingle(builder, p, e, IdeCommandRegistry.EditShrinkSelection, ShortcutPlatforms.NonMac, 1,
            new ShortcutGesture(IdeKey.Left, shift | alt));
        // 导航历史：Go Back / Go Forward
        AddSingle(builder, p, e, IdeCommandRegistry.EditNavigateBack, ShortcutPlatforms.MacOs, 1,
            new ShortcutGesture(IdeKey.Minus, ctrl));
        AddSingle(builder, p, e, IdeCommandRegistry.EditNavigateBack, ShortcutPlatforms.Windows, 1,
            new ShortcutGesture(IdeKey.Left, alt));
        AddSingle(builder, p, e, IdeCommandRegistry.EditNavigateBack, ShortcutPlatforms.Linux, 1,
            new ShortcutGesture(IdeKey.Minus, ctrl | alt));
        AddSingle(builder, p, e, IdeCommandRegistry.EditNavigateForward, ShortcutPlatforms.MacOs, 1,
            new ShortcutGesture(IdeKey.Minus, ctrl | shift));
        AddSingle(builder, p, e, IdeCommandRegistry.EditNavigateForward, ShortcutPlatforms.Windows, 1,
            new ShortcutGesture(IdeKey.Right, alt));
        AddSingle(builder, p, e, IdeCommandRegistry.EditNavigateForward, ShortcutPlatforms.Linux, 1,
            new ShortcutGesture(IdeKey.Minus, ctrl | shift));

        // 运行与调试
        // Run Without Debugging：macOS/Windows/Linux 均为 Ctrl+F5
        AddAll(builder, p, s, IdeCommandRegistry.RunStart, IdeKey.F5, ctrl, 1);
        AddPrimarySingle(builder, p, s, IdeCommandRegistry.BuildStart, IdeKey.B, shift, 1);
        AddAll(builder, p, s, DebugStartOrContinueCommandId, IdeKey.F5, none, 1);
        AddAll(builder, p, s, IdeCommandRegistry.DebugStop, IdeKey.F5, shift, 1);
        AddAll(builder, p, e, IdeCommandRegistry.DebugToggleBreakpoint, IdeKey.F9, none, 1);
        AddAll(builder, p, s, IdeCommandRegistry.DebugPause, IdeKey.F6, none, 1);
        AddAll(builder, p, s, IdeCommandRegistry.DebugStepOver, IdeKey.F10, none, 1);
        AddAll(builder, p, s, IdeCommandRegistry.DebugStepIn, IdeKey.F11, none, 1);
        AddAll(builder, p, s, IdeCommandRegistry.DebugStepOut, IdeKey.F11, shift, 1);
    }

    /// <summary>
    /// Visual Studio 2022 General 默认键位（物理 Ctrl，三平台一致）+ 标注清楚的 IDE 扩展键位。
    /// </summary>
    private static void AddVisualStudioBindings(Builder builder)
    {
        const ShortcutPreset vs = ShortcutPreset.VS;
        const ShortcutScope g = ShortcutScope.Global;
        const ShortcutScope e = ShortcutScope.Editor;
        const IdeKeyModifiers none = IdeKeyModifiers.None;
        const IdeKeyModifiers ctrl = IdeKeyModifiers.Control;
        const IdeKeyModifiers ctrlShift = IdeKeyModifiers.Control | IdeKeyModifiers.Shift;
        const IdeKeyModifiers ctrlAlt = IdeKeyModifiers.Control | IdeKeyModifiers.Alt;
        const IdeKeyModifiers shift = IdeKeyModifiers.Shift;
        const IdeKeyModifiers alt = IdeKeyModifiers.Alt;

        // 文件
        AddAll(builder, vs, g, IdeCommandRegistry.FileNewProject, IdeKey.N, ctrlShift, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.FileOpen, IdeKey.O, ctrl, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.FileOpenFolder, IdeKey.O, ctrlShift, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.FileSave, IdeKey.S, ctrl, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.FileSaveAll, IdeKey.S, ctrlShift, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.FileCloseTab, IdeKey.F4, ctrl, 1);
        // IDE 扩展：VS 默认无独立设置页快捷键，保留 Ctrl+, 打开设置
        AddAll(builder, vs, g, IdeCommandRegistry.AppOpenSettings, IdeKey.Comma, ctrl, 1);

        // 搜索与导航
        AddAll(builder, vs, g, IdeCommandRegistry.SearchEverywhere, IdeKey.T, ctrl, 1);
        // IDE 扩展：命令面板保留 Ctrl+Shift+P
        AddAll(builder, vs, g, IdeCommandRegistry.SearchCommands, IdeKey.P, ctrlShift, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.SearchInProject, IdeKey.F, ctrlShift, 1);
        AddSequence(builder, vs, g, IdeCommandRegistry.ViewShowProblems,
            ShortcutPlatforms.All, 1,
            new ShortcutGesture(IdeKey.Backslash, ctrl), new ShortcutGesture(IdeKey.E, ctrl));
        AddAll(builder, vs, g, IdeCommandRegistry.ViewShowOutput, IdeKey.O, ctrlAlt, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.ViewNextProblem, IdeKey.F8, none, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.ViewPreviousProblem, IdeKey.F8, shift, 1);

        // IDE 扩展：左侧导航与面板切换（VS 官方无对应命令，沿用 IDE 既有面板快捷键）
        AddAll(builder, vs, g, IdeCommandRegistry.ViewToggleLeftSidebar, IdeKey.D0, ctrl, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.ViewToggleNavFiles, IdeKey.D1, ctrl, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.ViewToggleNavOutline, IdeKey.D2, ctrl, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.ViewToggleNavSearch, IdeKey.D3, ctrl, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.ViewToggleNavDebug, IdeKey.D4, ctrl, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.ViewToggleBottomArea, IdeKey.Y, ctrlShift, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.ViewToggleRightInspector, IdeKey.D0, ctrlAlt, 1);

        // 编辑
        // Visual Studio Show Smart Tag / Quick Actions：Ctrl+.
        AddAll(builder, vs, g, IdeCommandRegistry.EditContextActions, IdeKey.Period, ctrl, 1);
        AddAll(builder, vs, e, IdeCommandRegistry.EditComplete, IdeKey.Space, ctrl, 1);
        AddSequence(builder, vs, e, IdeCommandRegistry.EditCommentLines,
            ShortcutPlatforms.All, 1,
            new ShortcutGesture(IdeKey.K, ctrl), new ShortcutGesture(IdeKey.C, ctrl));
        AddSequence(builder, vs, e, IdeCommandRegistry.EditUncommentLines,
            ShortcutPlatforms.All, 1,
            new ShortcutGesture(IdeKey.K, ctrl), new ShortcutGesture(IdeKey.U, ctrl));
        AddSequence(builder, vs, e, IdeCommandRegistry.EditFormat,
            ShortcutPlatforms.All, 1,
            new ShortcutGesture(IdeKey.K, ctrl), new ShortcutGesture(IdeKey.D, ctrl));
        // VS 2022 17.11+ Toggle Line Comment：Ctrl+/
        AddAll(builder, vs, e, IdeCommandRegistry.EditToggleComment, IdeKey.Slash, ctrl, 1);
        AddAll(builder, vs, e, IdeCommandRegistry.EditFind, IdeKey.F, ctrl, 1);
        AddAll(builder, vs, e, IdeCommandRegistry.EditReplace, IdeKey.H, ctrl, 1);
        AddAll(builder, vs, e, IdeCommandRegistry.EditGoToLine, IdeKey.G, ctrl, 1);
        AddAll(builder, vs, e, IdeCommandRegistry.EditGoToDefinition, IdeKey.F12, none, 1);
        AddAll(builder, vs, e, IdeCommandRegistry.EditFindReferences, IdeKey.F12, shift, 1);
        // Refactor.Rename：Visual Studio General 默认 Ctrl+R, Ctrl+R（不是 VS Code 的 F2）
        AddSequence(builder, vs, e, IdeCommandRegistry.EditRename,
            ShortcutPlatforms.All, 1,
            new ShortcutGesture(IdeKey.R, ctrl), new ShortcutGesture(IdeKey.R, ctrl));
        // Text Editor Expand/Contract Selection：Shift+Alt+= / Shift+Alt+-
        AddAll(builder, vs, e, IdeCommandRegistry.EditExpandSelection, IdeKey.Equal, shift | alt, 1);
        AddAll(builder, vs, e, IdeCommandRegistry.EditShrinkSelection, IdeKey.Minus, shift | alt, 1);
        // View.NavigateBackward / NavigateForward：Ctrl+- / Ctrl+Shift+-
        AddAll(builder, vs, e, IdeCommandRegistry.EditNavigateBack, IdeKey.Minus, ctrl, 1);
        AddAll(builder, vs, e, IdeCommandRegistry.EditNavigateForward, IdeKey.Minus, ctrl | shift, 1);

        // 构建、运行与调试
        AddAll(builder, vs, g, IdeCommandRegistry.BuildStart, IdeKey.B, ctrlShift, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.RunStart, IdeKey.F5, ctrl, 1);
        AddAll(builder, vs, g, DebugStartOrContinueCommandId, IdeKey.F5, none, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.DebugStop, IdeKey.F5, shift, 1);
        AddAll(builder, vs, e, IdeCommandRegistry.DebugToggleBreakpoint, IdeKey.F9, none, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.DebugStepOver, IdeKey.F10, none, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.DebugStepIn, IdeKey.F11, none, 1);
        AddAll(builder, vs, g, IdeCommandRegistry.DebugStepOut, IdeKey.F11, shift, 1);
    }

    private static void AddAll(
        Builder builder,
        ShortcutPreset preset,
        ShortcutScope scope,
        string commandId,
        IdeKey key,
        IdeKeyModifiers modifiers,
        int stage) =>
        builder.Add(preset, scope, commandId, ShortcutPlatforms.All, primary: true, stage,
            new ShortcutGesture(key, modifiers));

    private static void AddSingle(
        Builder builder,
        ShortcutPreset preset,
        ShortcutScope scope,
        string commandId,
        ShortcutPlatforms platforms,
        int stage,
        ShortcutGesture step) =>
        builder.Add(preset, scope, commandId, platforms, primary: true, stage, step);

    private static void AddSequence(
        Builder builder,
        ShortcutPreset preset,
        ShortcutScope scope,
        string commandId,
        ShortcutPlatforms platforms,
        int stage,
        params ShortcutGesture[] steps) =>
        builder.Add(preset, scope, commandId, platforms, primary: true, stage, steps);

    private static void AddPrimarySingle(
        Builder builder,
        ShortcutPreset preset,
        ShortcutScope scope,
        string commandId,
        IdeKey key,
        IdeKeyModifiers extraModifiers,
        int stage)
    {
        builder.Add(preset, scope, commandId, ShortcutPlatforms.NonMac, primary: true, stage,
            new ShortcutGesture(key, IdeKeyModifiers.Control | extraModifiers));
        builder.Add(preset, scope, commandId, ShortcutPlatforms.MacOs, primary: true, stage,
            new ShortcutGesture(key, IdeKeyModifiers.Meta | extraModifiers));
    }

    private static void AddPrimarySequence(
        Builder builder,
        ShortcutPreset preset,
        ShortcutScope scope,
        string commandId,
        IdeKey firstKey,
        IdeKey secondKey,
        int stage)
    {
        builder.Add(preset, scope, commandId, ShortcutPlatforms.NonMac, primary: true, stage,
            new ShortcutGesture(firstKey, IdeKeyModifiers.Control),
            new ShortcutGesture(secondKey, IdeKeyModifiers.Control));
        builder.Add(preset, scope, commandId, ShortcutPlatforms.MacOs, primary: true, stage,
            new ShortcutGesture(firstKey, IdeKeyModifiers.Meta),
            new ShortcutGesture(secondKey, IdeKeyModifiers.Meta));
    }

    private sealed class Builder
    {
        private readonly Dictionary<(ShortcutPreset, IdePlatform, ShortcutScope, string), ShortcutBinding> _map = new();
        private int _order;

        public void Add(
            ShortcutPreset preset,
            ShortcutScope scope,
            string commandId,
            ShortcutPlatforms platforms,
            bool primary,
            int stage,
            params ShortcutGesture[] steps)
        {
            var key = StepsKey(steps);
            foreach (var platform in Expand(platforms))
            {
                _map[(preset, platform, scope, key)] = new ShortcutBinding(
                    preset, platform, scope, commandId, steps, primary, stage, ++_order);
            }
        }

        public IReadOnlyList<ShortcutBinding> Build() =>
            _map.Values.OrderBy(b => b.Order).ToArray();

        private static IEnumerable<IdePlatform> Expand(ShortcutPlatforms platforms)
        {
            if (platforms.HasFlag(ShortcutPlatforms.Windows)) yield return IdePlatform.Windows;
            if (platforms.HasFlag(ShortcutPlatforms.Linux)) yield return IdePlatform.Linux;
            if (platforms.HasFlag(ShortcutPlatforms.MacOs)) yield return IdePlatform.MacOs;
        }
    }
}
