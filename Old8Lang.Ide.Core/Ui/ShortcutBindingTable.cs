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
            [IdeCommandRegistry.EditGoToLine] = "转到行"
        };

    private static readonly IReadOnlyDictionary<string, string> HintFallbacks =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [IdeCommandRegistry.SearchEverywhere] = "双 Shift"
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
        [ShortcutPreset.Old8Lang, ShortcutPreset.VisualStudio];

    public static string GetPresetDisplayName(ShortcutPreset preset) => preset switch
    {
        ShortcutPreset.VisualStudio => "Visual Studio",
        _ => "Old8Lang"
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
    /// 当前预设与平台下某个命令的主快捷键提示；未绑定返回 null（Old8Lang 的双 Shift 作为提示兜底）。
    /// </summary>
    public string? GetHint(string commandId, ShortcutPreset preset, IdePlatform platform)
    {
        var bindings = GetBindingsForCommand(commandId, preset, platform);
        if (bindings.Count == 0)
        {
            if (preset == ShortcutPreset.Old8Lang && HintFallbacks.TryGetValue(commandId, out var fallback))
            {
                return fallback;
            }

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

        // 同平台其它绑定（例如 macOS VS 预设下保留的 Cmd+S / Cmd+W / Cmd+R 等）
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
        foreach (var preset in new[] { ShortcutPreset.Old8Lang, ShortcutPreset.VisualStudio })
        {
            AddLegacyOld8LangBindings(builder, preset);
        }

        AddVisualStudioBindings(builder);
        return new ShortcutBindingTable(builder.Build());
    }

    /// <summary>
    /// 既有 Old8Lang 预设键位。Mod 语义：Windows/Linux 为物理 Ctrl；macOS 主提示为 Cmd，
    /// 并对既有 Ctrl/Cmd 混用（旧实现使用 Control || Meta）的键保留 Ctrl 别名。
    /// </summary>
    private static void AddLegacyOld8LangBindings(Builder builder, ShortcutPreset preset)
    {
        const int stageA = 1;
        const IdeKeyModifiers none = IdeKeyModifiers.None;
        const IdeKeyModifiers ctrl = IdeKeyModifiers.Control;
        const IdeKeyModifiers shift = IdeKeyModifiers.Shift;
        const IdeKeyModifiers alt = IdeKeyModifiers.Alt;
        const IdeKeyModifiers meta = IdeKeyModifiers.Meta;

        // 文件
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.FileNewProject, IdeKey.N, shift, macCtrlAlias: true, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.FileOpen, IdeKey.O, none, macCtrlAlias: false, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.FileOpenFolder, IdeKey.O, shift, macCtrlAlias: false, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.FileSave, IdeKey.S, none, macCtrlAlias: true, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.FileSaveAs, IdeKey.S, shift, macCtrlAlias: true, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.FileCloseTab, IdeKey.W, none, macCtrlAlias: false, stageA);

        // 搜索与导航
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.AppOpenSettings, IdeKey.Comma, none, macCtrlAlias: true, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.SearchCommands, IdeKey.P, shift, macCtrlAlias: true, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.ViewToggleNavFiles, IdeKey.D1, none, macCtrlAlias: true, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.ViewToggleNavOutline, IdeKey.D2, none, macCtrlAlias: true, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.ViewToggleNavSearch, IdeKey.D3, none, macCtrlAlias: true, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.ViewToggleNavDebug, IdeKey.D4, none, macCtrlAlias: true, stageA);

        // 编辑
        AddAll(builder, preset, ShortcutScope.Global, IdeCommandRegistry.EditContextActions, IdeKey.Enter, alt, primary: true, stageA);
        AddMod(builder, preset, ShortcutScope.Editor, IdeCommandRegistry.EditToggleComment, IdeKey.Slash, none, macCtrlAlias: true, stageA);
        AddAll(builder, preset, ShortcutScope.Editor, IdeCommandRegistry.EditComplete, IdeKey.Space, ctrl, primary: true, stageA);
        AddAll(builder, preset, ShortcutScope.Editor, IdeCommandRegistry.EditGoToDefinition, IdeKey.F12, none, primary: true, stageA);
        AddAll(builder, preset, ShortcutScope.Editor, IdeCommandRegistry.EditFindReferences, IdeKey.F12, shift, primary: true, stageA);
        AddAll(builder, preset, ShortcutScope.Editor, IdeCommandRegistry.EditRename, IdeKey.F2, none, primary: true, stageA);

        // 视图
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.ViewToggleLeftSidebar, IdeKey.D0, none, macCtrlAlias: false, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.ViewToggleBottomArea, IdeKey.Y, shift, macCtrlAlias: false, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.ViewToggleRightInspector, IdeKey.D0, alt, macCtrlAlias: false, stageA);

        // 运行与构建
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.RunStart, IdeKey.R, none, macCtrlAlias: false, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.RunStop, IdeKey.Period, none, macCtrlAlias: false, stageA);
        AddMod(builder, preset, ShortcutScope.Global, IdeCommandRegistry.BuildStart, IdeKey.B, none, macCtrlAlias: false, stageA);

        // 调试（F 键不带 Mod 语义；精确比较全部修饰键）
        AddAll(builder, preset, ShortcutScope.Editor, IdeCommandRegistry.DebugToggleBreakpoint, IdeKey.F9, none, primary: true, stageA);
        AddAll(builder, preset, ShortcutScope.Global, DebugStartOrContinueCommandId, IdeKey.F5, none, primary: true, stageA);
        AddAll(builder, preset, ShortcutScope.Global, IdeCommandRegistry.DebugStop, IdeKey.F5, shift, primary: true, stageA);
        AddAll(builder, preset, ShortcutScope.Global, IdeCommandRegistry.DebugStepOver, IdeKey.F10, none, primary: true, stageA);
        AddAll(builder, preset, ShortcutScope.Global, IdeCommandRegistry.DebugStepIn, IdeKey.F11, none, primary: true, stageA);
        AddAll(builder, preset, ShortcutScope.Global, IdeCommandRegistry.DebugStepOut, IdeKey.F11, shift, primary: true, stageA);

        // 预留 meta 常量避免未使用告警（Meta 仅在 AddMod 内生成）
        _ = meta;
    }

    /// <summary>
    /// Visual Studio 2022 General 默认键位（A/B/C 全部阶段）+ 显式保留的 Old8Lang 快捷键。
    /// 表中的 Ctrl 是物理 Control（macOS 不批量替换为 Cmd），macOS 原生 Cmd 键位由 legacy 基础保留。
    /// </summary>
    private static void AddVisualStudioBindings(Builder builder)
    {
        const ShortcutPreset vs = ShortcutPreset.VisualStudio;
        const IdeKeyModifiers none = IdeKeyModifiers.None;
        const IdeKeyModifiers ctrl = IdeKeyModifiers.Control;
        const IdeKeyModifiers ctrlShift = IdeKeyModifiers.Control | IdeKeyModifiers.Shift;
        const IdeKeyModifiers ctrlAlt = IdeKeyModifiers.Control | IdeKeyModifiers.Alt;
        const IdeKeyModifiers shift = IdeKeyModifiers.Shift;
        const IdeKeyModifiers alt = IdeKeyModifiers.Alt;

        // ---- A 阶段：现有能力接入 ----
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.FileNewProject, IdeKey.N, ctrlShift, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.FileOpen, IdeKey.O, ctrl, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.FileSave, IdeKey.S, ctrl, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.FileCloseTab, IdeKey.F4, ctrl, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.SearchEverywhere, IdeKey.T, ctrl, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.SearchInProject, IdeKey.F, ctrlShift, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Editor, IdeCommandRegistry.EditGoToDefinition, IdeKey.F12, none, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Editor, IdeCommandRegistry.EditFindReferences, IdeKey.F12, shift, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Editor, IdeCommandRegistry.EditRename, IdeKey.F2, none, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.BuildStart, IdeKey.B, ctrlShift, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.RunStart, IdeKey.F5, ctrl, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, DebugStartOrContinueCommandId, IdeKey.F5, none, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.DebugStop, IdeKey.F5, shift, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Editor, IdeCommandRegistry.DebugToggleBreakpoint, IdeKey.F9, none, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.DebugStepOver, IdeKey.F10, none, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.DebugStepIn, IdeKey.F11, none, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.DebugStepOut, IdeKey.F11, shift, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.ViewShowOutput, IdeKey.O, ctrlAlt, primary: true, stage: 1);

        // 冲突决策中明确继续保留的 Old8Lang 快捷键（显式登记，提示与分发一致）
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.SearchCommands, IdeKey.P, ctrlShift, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.ViewToggleNavFiles, IdeKey.D1, ctrl, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.ViewToggleNavOutline, IdeKey.D2, ctrl, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.ViewToggleNavSearch, IdeKey.D3, ctrl, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.ViewToggleNavDebug, IdeKey.D4, ctrl, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.EditContextActions, IdeKey.Enter, alt, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Editor, IdeCommandRegistry.EditComplete, IdeKey.Space, ctrl, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Editor, IdeCommandRegistry.EditToggleComment, IdeKey.Slash, ctrl, primary: true, stage: 1);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.RunStop, IdeKey.Period, ctrl, primary: true, stage: 1);

        // ---- B 阶段：连续按键与编辑增强 ----
        AddSequence(
            builder, vs, ShortcutScope.Editor, IdeCommandRegistry.EditCommentLines,
            [new ShortcutGesture(IdeKey.K, ctrl), new ShortcutGesture(IdeKey.C, ctrl)],
            stage: 2);
        AddSequence(
            builder, vs, ShortcutScope.Editor, IdeCommandRegistry.EditUncommentLines,
            [new ShortcutGesture(IdeKey.K, ctrl), new ShortcutGesture(IdeKey.U, ctrl)],
            stage: 2);
        AddSequence(
            builder, vs, ShortcutScope.Editor, IdeCommandRegistry.EditFormat,
            [new ShortcutGesture(IdeKey.K, ctrl), new ShortcutGesture(IdeKey.D, ctrl)],
            stage: 2);
        AddSequence(
            builder, vs, ShortcutScope.Global, IdeCommandRegistry.ViewShowProblems,
            [new ShortcutGesture(IdeKey.Backslash, ctrl), new ShortcutGesture(IdeKey.E, ctrl)],
            stage: 2);

        // ---- C 阶段：新增工作流 ----
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.FileSaveAll, IdeKey.S, ctrlShift, primary: true, stage: 3);
        AddAll(builder, vs, ShortcutScope.Editor, IdeCommandRegistry.EditFind, IdeKey.F, ctrl, primary: true, stage: 3);
        AddAll(builder, vs, ShortcutScope.Editor, IdeCommandRegistry.EditReplace, IdeKey.H, ctrl, primary: true, stage: 3);
        AddAll(builder, vs, ShortcutScope.Editor, IdeCommandRegistry.EditGoToLine, IdeKey.G, ctrl, primary: true, stage: 3);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.ViewNextProblem, IdeKey.F8, none, primary: true, stage: 3);
        AddAll(builder, vs, ShortcutScope.Global, IdeCommandRegistry.ViewPreviousProblem, IdeKey.F8, shift, primary: true, stage: 3);
    }

    private static void AddMod(
        Builder builder,
        ShortcutPreset preset,
        ShortcutScope scope,
        string commandId,
        IdeKey key,
        IdeKeyModifiers extraModifiers,
        bool macCtrlAlias,
        int stage)
    {
        builder.Add(preset, scope, commandId, ShortcutPlatforms.NonMac, primary: true, stage,
            new ShortcutGesture(key, IdeKeyModifiers.Control | extraModifiers));
        builder.Add(preset, scope, commandId, ShortcutPlatforms.MacOs, primary: true, stage,
            new ShortcutGesture(key, IdeKeyModifiers.Meta | extraModifiers));
        if (macCtrlAlias)
        {
            builder.Add(preset, scope, commandId, ShortcutPlatforms.MacOs, primary: false, stage,
                new ShortcutGesture(key, IdeKeyModifiers.Control | extraModifiers));
        }
    }

    private static void AddAll(
        Builder builder,
        ShortcutPreset preset,
        ShortcutScope scope,
        string commandId,
        IdeKey key,
        IdeKeyModifiers modifiers,
        bool primary,
        int stage)
    {
        builder.Add(preset, scope, commandId, ShortcutPlatforms.All, primary, stage,
            new ShortcutGesture(key, modifiers));
    }

    private static void AddSequence(
        Builder builder,
        ShortcutPreset preset,
        ShortcutScope scope,
        string commandId,
        IReadOnlyList<ShortcutGesture> steps,
        int stage)
    {
        builder.Add(preset, scope, commandId, ShortcutPlatforms.All, primary: true, stage, steps.ToArray());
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
