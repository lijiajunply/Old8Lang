namespace Old8Lang.GuiLib;

public enum GuiValueKind
{
    String,
    Bool,
    Number,
    List,
    Dictionary
}

/// <summary>
/// 会话持有的状态引用，支持字符串、布尔、数值，以及由它们组成的列表和字典。
/// 集合按值保存：写入和读取都会复制，必须调用 <see cref="Set"/> 才会刷新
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

        if (!GuiStateValue.TryNormalize(value, out var normalized, out var kind))
        {
            throw GuiErrors.Argument("Gui.State", 1, GuiStateValue.Requirement);
        }

        _value = normalized;
        Kind = kind;
    }

    public GuiValueKind Kind { get; private set; }

    public object Get()
    {
        _activeRenderSession?.Observe(this);
        object value;
        lock (_gate)
        {
            value = _value;
        }

        // 已保存的值不会再被修改，因此可以在锁外复制。
        return GuiStateValue.Copy(value);
    }

    public void Set(object? value)
    {
        if (_activeRenderSession is not null)
        {
            throw new GuiException("Gui.Set: 禁止在渲染期间写入状态");
        }

        if (!GuiStateValue.TryNormalize(value, out var normalized, out var kind))
        {
            throw GuiErrors.Argument("Gui.Set", 1, GuiStateValue.Requirement);
        }

        // 语言中的 {} 是空列表：空列表与字典可以互相写入。
        if (kind == GuiValueKind.List && Kind == GuiValueKind.Dictionary && normalized is List<object?> { Count: 0 })
        {
            normalized = new Dictionary<object, object?>();
            kind = GuiValueKind.Dictionary;
        }

        var replacesEmptyList = kind == GuiValueKind.Dictionary && GetForBinding() is List<object?> { Count: 0 };
        if (kind != Kind && !replacesEmptyList)
        {
            throw GuiErrors.Argument("Gui.Set", 1, $"状态类型不匹配，期望{GuiValueText.KindName(Kind)}，实际为{GuiValueText.KindName(kind)}");
        }

        GuiSession[] observers;
        lock (_gate)
        {
            if (GuiStateValue.AreEqual(_value, normalized))
            {
                return;
            }

            _value = normalized;
            Kind = kind;
            observers = [.. _observers];
        }

        foreach (var observer in observers)
        {
            observer.NotifyStateChanged(this);
        }
    }

    public GuiBinding Bind()
    {
        if (Kind is GuiValueKind.List or GuiValueKind.Dictionary)
        {
            throw new GuiException("Gui.Bind: 只能对字符串、布尔或数值状态创建绑定");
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
}

/// <summary>
/// 标量状态的可读写引用，供输入类控件使用
/// </summary>
public sealed class GuiBinding
{
    internal GuiState State { get; }

    internal GuiBinding(GuiState state)
    {
        State = state;
    }

    public object Get() => State.Get();

    public void Set(object? value)
    {
        if (!GuiStateValue.TryNormalize(value, out _, out var kind) || kind != State.Kind)
        {
            throw GuiErrors.Argument("Gui.Binding.Set", 1, $"必须是{GuiValueText.KindName(State.Kind)}");
        }

        State.Set(value);
    }

    internal void RequireKind(string functionName, int argumentPosition, GuiValueKind kind)
    {
        if (State.Kind != kind)
        {
            throw GuiErrors.Argument(functionName, argumentPosition,
                $"必须是{GuiValueText.KindName(kind)}状态的绑定，实际为{GuiValueText.KindName(State.Kind)}");
        }
    }
}

public static class GuiValueText
{
    public static string KindName(GuiValueKind kind) => kind switch
    {
        GuiValueKind.String => "字符串",
        GuiValueKind.Bool => "布尔",
        GuiValueKind.Number => "数值",
        GuiValueKind.List => "列表",
        GuiValueKind.Dictionary => "字典",
        _ => "未知"
    };
}
