namespace Old8Lang.Ide.Core.Ui;

/// <summary>一次按键事件（已从 UI 框架转换为逻辑键码与精确修饰键集合）。</summary>
public sealed record ShortcutKeyEvent(
    IdeKey Key,
    IdeKeyModifiers Modifiers,
    bool IsRepeat = false,
    bool IsImeOrDeadKey = false);

/// <summary>按键按下时的状态快照；<see cref="CommandContext"/> 用于解析 F5 等状态相关命令。</summary>
public sealed record ShortcutDispatchContext(
    ShortcutPreset Preset,
    IdePlatform Platform,
    ShortcutFocusKind Focus,
    bool IsHandled = false,
    bool IsImeComposing = false,
    IdeCommandContext? CommandContext = null,
    DateTimeOffset? Now = null);

public enum ShortcutDispatchKind
{
    /// <summary>未命中匹配或焦点不适用，交回控件处理。</summary>
    PassThrough = 0,

    /// <summary>命中但不应执行（重复按键/取消序列等），事件已被同步消费。</summary>
    Swallow = 1,

    /// <summary>命中命令：调用方同步标记已处理，再异步执行命令（禁用时由注册表给出原因且不降级）。</summary>
    Execute = 2,

    /// <summary>已进入连续按键等待，调用方同步标记已处理并显示状态栏提示，启动超时计时。</summary>
    SequenceWaiting = 3
}

/// <summary>序列等待时状态栏提示所需要的候选命令。</summary>
public sealed record ShortcutSequenceCandidate(
    string CommandId,
    ShortcutGesture Gesture,
    string Display,
    string Label);

/// <summary>分发结果；<see cref="Handled"/> 为 false 时必须把事件交回控件。</summary>
public sealed record ShortcutDispatchResult(
    ShortcutDispatchKind Kind,
    string? CommandId = null,
    ShortcutBinding? Binding = null,
    string? StatusMessage = null,
    ShortcutGesture? PrefixGesture = null,
    IReadOnlyList<ShortcutSequenceCandidate>? SequenceCandidates = null,
    bool WasTimeoutCleared = false)
{
    public bool Handled => Kind != ShortcutDispatchKind.PassThrough;
}

/// <summary>
/// 桌面 IDE 快捷键统一分发器（纯逻辑，不依赖 Avalonia）：
/// 精确比较全部修饰键、按焦点过滤作用域、处理连续按键（默认 2 秒超时）、
/// 忽略已处理事件/输入法/死键/重复按键，错误第二键按普通单键重新分发且不回放前缀。
/// </summary>
public sealed class ShortcutDispatcher
{
    private readonly ShortcutBindingTable _table;
    private readonly Func<string, string>? _titleResolver;
    private readonly int _sequenceTimeoutMs;

    private ShortcutGesture? _pendingPrefix;
    private IReadOnlyList<ShortcutBinding> _pendingBindings = [];
    private ShortcutFocusKind _pendingFocus;
    private ShortcutPreset _pendingPreset;
    private IdePlatform _pendingPlatform;
    private DateTimeOffset _pendingDeadline;

    public ShortcutDispatcher(
        ShortcutBindingTable? table = null,
        Func<string, string>? titleResolver = null,
        int sequenceTimeoutMs = ShortcutBindingTable.DefaultSequenceTimeoutMs)
    {
        _table = table ?? ShortcutBindingTable.Default;
        _titleResolver = titleResolver;
        _sequenceTimeoutMs = Math.Max(100, sequenceTimeoutMs);
    }

    public ShortcutBindingTable Table => _table;

    public int SequenceTimeoutMs => _sequenceTimeoutMs;

    public bool HasPendingSequence => _pendingPrefix is not null;

    public ShortcutGesture? PendingPrefix => _pendingPrefix;

    /// <summary>当前等待状态的状态栏提示；无等待时为 null。</summary>
    public string? PendingHint { get; private set; }

    /// <summary>清空连续按键等待状态（失焦、换文档、弹窗、输入法开始、切换预设时调用）。</summary>
    public void Reset()
    {
        _pendingPrefix = null;
        _pendingBindings = [];
        _pendingDeadline = default;
        PendingHint = null;
    }

    /// <summary>
    /// 由超时计时器调用：若等待已超时则清空并返回状态栏提示文本；否则返回 null。
    /// </summary>
    public string? ExpireIfNeeded(DateTimeOffset now)
    {
        if (_pendingPrefix is null || now < _pendingDeadline)
        {
            return null;
        }

        Reset();
        return "快捷键序列已超时取消";
    }

    public ShortcutDispatchResult Dispatch(ShortcutKeyEvent ev, ShortcutDispatchContext ctx)
    {
        var now = ctx.Now ?? DateTimeOffset.UtcNow;

        // 已由更内层处理的按键、输入法组合/死键：忽略并清空等待，避免串键。
        if (ctx.IsHandled)
        {
            Reset();
            return new ShortcutDispatchResult(ShortcutDispatchKind.PassThrough);
        }

        if (ev.IsImeOrDeadKey || ctx.IsImeComposing || ev.Key == IdeKey.None)
        {
            Reset();
            return new ShortcutDispatchResult(ShortcutDispatchKind.PassThrough);
        }

        var timeoutCleared = false;
        if (_pendingPrefix is not null)
        {
            if (ctx.Focus != _pendingFocus || ctx.Preset != _pendingPreset || ctx.Platform != _pendingPlatform)
            {
                Reset();
            }
            else if (now >= _pendingDeadline)
            {
                Reset();
                timeoutCleared = true;
            }
        }

        // 按住重复：命中当前可用绑定或序列前缀时吞掉，防止重复启动/重复执行；其余交回控件。
        if (ev.IsRepeat)
        {
            var repeatMatched = _pendingPrefix is not null || MatchesAnyAllowed(ctx, new ShortcutGesture(ev.Key, ev.Modifiers));
            return new ShortcutDispatchResult(
                repeatMatched ? ShortcutDispatchKind.Swallow : ShortcutDispatchKind.PassThrough,
                WasTimeoutCleared: timeoutCleared);
        }

        if (_pendingPrefix is not null)
        {
            return CompletePendingSequence(ev, ctx, timeoutCleared);
        }

        var gesture = new ShortcutGesture(ev.Key, ev.Modifiers);
        var exact = FindAllowedExact(ctx, [gesture]);
        if (exact is not null)
        {
            return BuildExecuteResult(exact, ctx, timeoutCleared);
        }

        var prefixBindings = FindAllowedSequences(ctx, gesture);
        if (prefixBindings.Count > 0)
        {
            _pendingPrefix = gesture;
            _pendingBindings = prefixBindings;
            _pendingFocus = ctx.Focus;
            _pendingPreset = ctx.Preset;
            _pendingPlatform = ctx.Platform;
            _pendingDeadline = now.AddMilliseconds(_sequenceTimeoutMs);
            var hint = BuildSequenceHint(gesture, prefixBindings, ctx.Platform);
            PendingHint = hint;
            return new ShortcutDispatchResult(
                ShortcutDispatchKind.SequenceWaiting,
                StatusMessage: hint,
                PrefixGesture: gesture,
                SequenceCandidates: BuildSequenceCandidates(prefixBindings, ctx.Platform),
                WasTimeoutCleared: timeoutCleared);
        }

        return new ShortcutDispatchResult(
            ShortcutDispatchKind.PassThrough,
            StatusMessage: timeoutCleared ? "快捷键序列已超时取消" : null,
            WasTimeoutCleared: timeoutCleared);
    }

    private ShortcutDispatchResult CompletePendingSequence(
        ShortcutKeyEvent ev,
        ShortcutDispatchContext ctx,
        bool timeoutCleared)
    {
        var prefix = _pendingPrefix!;
        var candidates = _pendingBindings;

        // Esc（含 Shift+Esc）取消等待并消费本次按键，不继续关闭更下层浮层。
        if (ev.Key == IdeKey.Escape && (ev.Modifiers & ~IdeKeyModifiers.Shift) == IdeKeyModifiers.None)
        {
            Reset();
            return new ShortcutDispatchResult(
                ShortcutDispatchKind.Swallow,
                StatusMessage: "已取消快捷键序列",
                WasTimeoutCleared: timeoutCleared);
        }

        var second = new ShortcutGesture(ev.Key, ev.Modifiers);
        var matched = candidates.FirstOrDefault(b => b.Steps.Count == 2 && b.Steps[1] == second);
        if (matched is not null)
        {
            Reset();
            return BuildExecuteResult(matched, ctx, timeoutCleared);
        }

        // 错误第二键：提示后按普通单键重新分发一次，不回放前缀；普通字符交回控件。
        Reset();
        var prefixDisplay = ShortcutFormatting.FormatGesture(prefix, ctx.Platform);
        var notice = $"快捷键序列 {prefixDisplay} 未匹配，已按单键重新处理";
        var single = FindAllowedExact(ctx, [second]);
        if (single is not null)
        {
            var executed = BuildExecuteResult(single, ctx, timeoutCleared);
            return executed with { StatusMessage = notice };
        }

        return new ShortcutDispatchResult(
            ShortcutDispatchKind.PassThrough,
            StatusMessage: notice,
            WasTimeoutCleared: timeoutCleared);
    }

    private ShortcutDispatchResult BuildExecuteResult(
        ShortcutBinding binding,
        ShortcutDispatchContext ctx,
        bool timeoutCleared)
    {
        var commandId = ShortcutBindingTable.ResolveCommandId(binding.CommandId, ctx.CommandContext);
        return new ShortcutDispatchResult(
            ShortcutDispatchKind.Execute,
            CommandId: commandId,
            Binding: binding,
            WasTimeoutCleared: timeoutCleared);
    }

    private bool MatchesAnyAllowed(ShortcutDispatchContext ctx, ShortcutGesture gesture)
    {
        if (FindAllowedExact(ctx, [gesture]) is not null) return true;
        return FindAllowedSequences(ctx, gesture).Count > 0;
    }

    private ShortcutBinding? FindAllowedExact(ShortcutDispatchContext ctx, IReadOnlyList<ShortcutGesture> steps)
    {
        var matches = _table.FindExact(ctx.Preset, ctx.Platform, steps);
        if (matches.Count == 0) return null;

        return matches
            .OrderByDescending(b => b.IsPrimaryHint)
            .ThenByDescending(b => b.Order)
            .FirstOrDefault(b => IsAllowed(ctx.Focus, b));
    }

    private IReadOnlyList<ShortcutBinding> FindAllowedSequences(ShortcutDispatchContext ctx, ShortcutGesture firstStep) =>
        _table.FindSequencesByPrefix(ctx.Preset, ctx.Platform, firstStep)
            .Where(b => IsAllowed(ctx.Focus, b))
            .OrderBy(b => b.Order)
            .ToArray();

    /// <summary>
    /// 焦点策略：弹窗/补全优先（不执行任何快捷键）；浮层只允许 Ctrl+, 切换设置；
    /// 文本输入与普通控件只执行全局命令；源码操作只在编辑器焦点生效。
    /// </summary>
    public static bool IsAllowed(ShortcutFocusKind focus, ShortcutBinding binding) => focus switch
    {
        ShortcutFocusKind.Popup => false,
        ShortcutFocusKind.Overlay => binding.Scope == ShortcutScope.Global &&
                                     string.Equals(binding.CommandId, IdeCommandRegistry.AppOpenSettings, StringComparison.Ordinal),
        ShortcutFocusKind.TextInput => binding.Scope == ShortcutScope.Global,
        ShortcutFocusKind.UiControl => binding.Scope == ShortcutScope.Global,
        ShortcutFocusKind.Editor => binding.Scope is ShortcutScope.Editor or ShortcutScope.Global,
        _ => false
    };

    private string BuildSequenceHint(
        ShortcutGesture prefix,
        IReadOnlyList<ShortcutBinding> candidates,
        IdePlatform platform)
    {
        var prefixDisplay = ShortcutFormatting.FormatGesture(prefix, platform);
        var secondGestures = candidates.Select(b => b.Steps[1]).ToArray();
        var commonModifiers = secondGestures[0].Modifiers;
        var uniformModifiers = secondGestures.All(g => g.Modifiers == commonModifiers);

        var parts = new List<string>(candidates.Count);
        foreach (var binding in candidates)
        {
            var second = binding.Steps[1];
            var keyText = uniformModifiers
                ? ShortcutFormatting.FormatKey(second.Key)
                : ShortcutFormatting.FormatGesture(second, platform);
            var label = ShortcutBindingTable.GetSequenceShortLabel(binding.CommandId, _titleResolver);
            parts.Add($"{keyText} {label}");
        }

        var note = uniformModifiers && commonModifiers != IdeKeyModifiers.None
            ? $"（需按住 {ShortcutFormatting.FormatModifiers(commonModifiers, platform)}）"
            : "";
        return $"已按 {prefixDisplay}，{string.Join(" / ", parts)}{note}";
    }

    private IReadOnlyList<ShortcutSequenceCandidate> BuildSequenceCandidates(
        IReadOnlyList<ShortcutBinding> bindings,
        IdePlatform platform) =>
        bindings
            .Select(b => new ShortcutSequenceCandidate(
                b.CommandId,
                b.Steps[1],
                ShortcutFormatting.FormatGesture(b.Steps[1], platform),
                ShortcutBindingTable.GetSequenceShortLabel(b.CommandId, _titleResolver)))
            .ToArray();
}
