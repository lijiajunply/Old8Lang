namespace Old8Lang.GuiLib;

public enum GuiValueKind
{
    String,
    Bool,
    Number
}

/// <summary>
/// 会话持有的状态引用。首版只支持字符串、布尔和数值。
/// </summary>
public sealed class GuiState
{
    [ThreadStatic]
    private static GuiSession? _activeRenderSession;

    private readonly object _gate = new();
    private readonly HashSet<GuiSession> _observers = [];
    private object _value;

    public GuiState(object? value)
    {
        if (_activeRenderSession is not null)
        {
            throw new GuiException("Gui.State: 禁止在渲染期间创建状态");
        }

        if (!TryClassify(value, out var kind))
        {
            throw GuiErrors.Argument("Gui.State", 1,
                "必须是字符串、布尔或有限数值");
        }

        _value = value!;
        Kind = kind;
    }

    public GuiValueKind Kind { get; }

    public object Get()
    {
        _activeRenderSession?.Observe(this);
        lock (_gate)
        {
            return _value;
        }
    }

    public void Set(object? value)
    {
        if (_activeRenderSession is not null)
        {
            throw new GuiException("Gui.Set: 禁止在渲染期间写入状态");
        }

        if (!TryClassify(value, out var kind))
        {
            throw GuiErrors.Argument("Gui.Set", 1,
                "必须是字符串、布尔或有限数值");
        }

        if (kind != Kind)
        {
            throw GuiErrors.Argument("Gui.Set", 1, $"状态类型不匹配，期望{GuiValueText.KindName(Kind)}，实际为{GuiValueText.KindName(kind)}");
        }

        GuiSession[] observers;
        lock (_gate)
        {
            if (ValuesEqual(_value, value!))
            {
                return;
            }

            _value = value!;
            observers = _observers.ToArray();
        }

        foreach (var observer in observers)
        {
            observer.NotifyStateChanged(this);
        }
    }

    public GuiBinding Bind()
    {
        if (Kind != GuiValueKind.String)
        {
            throw new GuiException("Gui.Bind: 只能对字符串状态创建绑定");
        }

        return new GuiBinding(this);
    }

    internal object GetForBinding()
    {
        lock (_gate)
        {
            return _value;
        }
    }

    internal void SetFromBinding(string value)
    {
        Set(value);
    }

    internal void AddObserver(GuiSession session)
    {
        lock (_gate)
        {
            _observers.Add(session);
        }
    }

    internal void RemoveObserver(GuiSession session)
    {
        lock (_gate)
        {
            _observers.Remove(session);
        }
    }

    internal static void PushRenderSession(GuiSession session) => _activeRenderSession = session;

    internal static void PopRenderSession() => _activeRenderSession = null;

    internal static bool IsRendering => _activeRenderSession is not null;

    private static bool TryClassify(object? value, out GuiValueKind kind)
    {
        switch (value)
        {
            case string:
                kind = GuiValueKind.String;
                return true;
            case bool:
                kind = GuiValueKind.Bool;
                return true;
            case sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal:
                var d = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d))
                {
                    kind = default;
                    return false;
                }

                kind = GuiValueKind.Number;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    private static bool ValuesEqual(object first, object second)
    {
        if (first.GetType() == second.GetType())
        {
            return Equals(first, second);
        }

        if (first is sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal &&
            second is sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal)
        {
            return Convert.ToDouble(first, System.Globalization.CultureInfo.InvariantCulture)
                .Equals(Convert.ToDouble(second, System.Globalization.CultureInfo.InvariantCulture));
        }

        return false;
    }
}

/// <summary>
/// 字符串状态的可读写引用，供 Gui.TextField 使用。
/// </summary>
public sealed class GuiBinding
{
    internal GuiState State { get; }

    internal GuiBinding(GuiState state)
    {
        State = state;
    }

    public string Get() => (string)State.Get();

    public void Set(object? value)
    {
        if (value is not string text)
        {
            throw GuiErrors.Argument("Gui.Binding.Set", 1, "必须是字符串");
        }

        State.SetFromBinding(text);
    }
}

public static class GuiValueText
{
    public static string KindName(GuiValueKind kind) => kind switch
    {
        GuiValueKind.String => "字符串",
        GuiValueKind.Bool => "布尔",
        GuiValueKind.Number => "数值",
        _ => "未知"
    };
}
