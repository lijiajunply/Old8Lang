namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// 双 Shift（Search Everywhere）触发检测器。
/// 规则：
/// - 可随时关闭（IsEnabled = false 时永不触发）；
/// - IME 组合输入期间绝不触发并重置挂起状态；
/// - 期间按下任何非 Shift 键或修饰组合键立即取消；
/// - 两次独立按下并释放 Shift 的间隔在阈值内（默认 400ms）触发，触发后立即重置避免三连击重复触发。
/// </summary>
public sealed class DoubleShiftDetector(TimeSpan? threshold = null)
{
    private DateTimeOffset? _lastCleanShiftUpUtc;
    private bool _shiftDownClean;
    private bool _shiftCurrentlyDown;

    public TimeSpan Threshold { get; set; } = threshold ?? TimeSpan.FromMilliseconds(350);

    public bool IsEnabled { get; set; } = true;

    public void Reset()
    {
        _lastCleanShiftUpUtc = null;
        _shiftDownClean = false;
        _shiftCurrentlyDown = false;
    }

    public void OnKeyDown(bool isShiftKey, bool hasOtherModifiers, bool isImeComposing, DateTimeOffset nowUtc)
    {
        if (!IsEnabled || isImeComposing)
        {
            Reset();
            return;
        }

        if (!isShiftKey || hasOtherModifiers)
        {
            // 按下任何其他键或与其它修饰键组合，本次不算纯 Shift 敲击
            _shiftDownClean = false;
            _lastCleanShiftUpUtc = null;
            return;
        }

        if (_shiftCurrentlyDown)
        {
            // 操作系统按住产生的 KeyRepeat，不视为新的按下
            return;
        }

        _shiftCurrentlyDown = true;
        _shiftDownClean = true;
    }

    /// <summary>在按键释放时调用；返回 true 表示触发了双 Shift。</summary>
    public bool OnKeyUp(bool isShiftKey, bool isImeComposing, DateTimeOffset nowUtc)
    {
        if (!IsEnabled || isImeComposing)
        {
            Reset();
            return false;
        }

        if (!isShiftKey)
        {
            return false;
        }

        var wasClean = _shiftCurrentlyDown && _shiftDownClean;
        _shiftCurrentlyDown = false;
        _shiftDownClean = false;

        if (!wasClean)
        {
            _lastCleanShiftUpUtc = null;
            return false;
        }

        if (_lastCleanShiftUpUtc is { } previous && nowUtc - previous <= Threshold && nowUtc >= previous)
        {
            _lastCleanShiftUpUtc = null;
            return true;
        }

        _lastCleanShiftUpUtc = nowUtc;
        return false;
    }

    public void OnFocusLost() => Reset();
}
