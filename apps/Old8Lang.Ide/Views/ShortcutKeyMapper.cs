using Avalonia.Input;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.Views;

/// <summary>
/// Avalonia 按键事件与核心快捷键逻辑键码之间的映射。
/// 逻辑层不依赖 Avalonia，窗口只负责把物理按键转换为结构化键码与精确修饰键集合。
/// </summary>
internal static class ShortcutKeyMapper
{
    public static IdeKeyModifiers MapModifiers(KeyModifiers modifiers)
    {
        var result = IdeKeyModifiers.None;
        if (modifiers.HasFlag(KeyModifiers.Control)) result |= IdeKeyModifiers.Control;
        if (modifiers.HasFlag(KeyModifiers.Shift)) result |= IdeKeyModifiers.Shift;
        if (modifiers.HasFlag(KeyModifiers.Alt)) result |= IdeKeyModifiers.Alt;
        if (modifiers.HasFlag(KeyModifiers.Meta)) result |= IdeKeyModifiers.Meta;
        return result;
    }

    public static KeyModifiers ToAvaloniaModifiers(IdeKeyModifiers modifiers)
    {
        var result = KeyModifiers.None;
        if (modifiers.HasFlag(IdeKeyModifiers.Control)) result |= KeyModifiers.Control;
        if (modifiers.HasFlag(IdeKeyModifiers.Shift)) result |= KeyModifiers.Shift;
        if (modifiers.HasFlag(IdeKeyModifiers.Alt)) result |= KeyModifiers.Alt;
        if (modifiers.HasFlag(IdeKeyModifiers.Meta)) result |= KeyModifiers.Meta;
        return result;
    }

    public static IdeKey MapKey(Key key) => key switch
    {
        Key.A => IdeKey.A,
        Key.B => IdeKey.B,
        Key.C => IdeKey.C,
        Key.D => IdeKey.D,
        Key.E => IdeKey.E,
        Key.F => IdeKey.F,
        Key.G => IdeKey.G,
        Key.H => IdeKey.H,
        Key.I => IdeKey.I,
        Key.J => IdeKey.J,
        Key.K => IdeKey.K,
        Key.L => IdeKey.L,
        Key.M => IdeKey.M,
        Key.N => IdeKey.N,
        Key.O => IdeKey.O,
        Key.P => IdeKey.P,
        Key.Q => IdeKey.Q,
        Key.R => IdeKey.R,
        Key.S => IdeKey.S,
        Key.T => IdeKey.T,
        Key.U => IdeKey.U,
        Key.V => IdeKey.V,
        Key.W => IdeKey.W,
        Key.X => IdeKey.X,
        Key.Y => IdeKey.Y,
        Key.Z => IdeKey.Z,
        Key.D0 => IdeKey.D0,
        Key.D1 => IdeKey.D1,
        Key.D2 => IdeKey.D2,
        Key.D3 => IdeKey.D3,
        Key.D4 => IdeKey.D4,
        Key.D5 => IdeKey.D5,
        Key.D6 => IdeKey.D6,
        Key.D7 => IdeKey.D7,
        Key.D8 => IdeKey.D8,
        Key.D9 => IdeKey.D9,
        Key.NumPad0 => IdeKey.D0,
        Key.NumPad1 => IdeKey.D1,
        Key.NumPad2 => IdeKey.D2,
        Key.NumPad3 => IdeKey.D3,
        Key.NumPad4 => IdeKey.D4,
        Key.NumPad5 => IdeKey.D5,
        Key.NumPad6 => IdeKey.D6,
        Key.NumPad7 => IdeKey.D7,
        Key.NumPad8 => IdeKey.D8,
        Key.NumPad9 => IdeKey.D9,
        Key.F1 => IdeKey.F1,
        Key.F2 => IdeKey.F2,
        Key.F3 => IdeKey.F3,
        Key.F4 => IdeKey.F4,
        Key.F5 => IdeKey.F5,
        Key.F6 => IdeKey.F6,
        Key.F7 => IdeKey.F7,
        Key.F8 => IdeKey.F8,
        Key.F9 => IdeKey.F9,
        Key.F10 => IdeKey.F10,
        Key.F11 => IdeKey.F11,
        Key.F12 => IdeKey.F12,
        Key.OemComma => IdeKey.Comma,
        Key.OemPeriod => IdeKey.Period,
        Key.OemQuestion => IdeKey.Slash,
        // 美式键盘反斜杠键在 Avalonia 为 OemPipe；ISO 键盘的额外反斜杠键为 OemBackslash，两者都映射为 Backslash。
        Key.OemPipe or Key.OemBackslash => IdeKey.Backslash,
        Key.Space => IdeKey.Space,
        Key.Enter => IdeKey.Enter,
        Key.Escape => IdeKey.Escape,
        Key.Tab => IdeKey.Tab,
        Key.Back => IdeKey.Back,
        Key.Delete => IdeKey.Delete,
        Key.Up => IdeKey.Up,
        Key.Down => IdeKey.Down,
        Key.Left => IdeKey.Left,
        Key.Right => IdeKey.Right,
        Key.Home => IdeKey.Home,
        Key.End => IdeKey.End,
        Key.PageUp => IdeKey.PageUp,
        Key.PageDown => IdeKey.PageDown,
        Key.OemMinus => IdeKey.Minus,
        Key.OemPlus => IdeKey.Equal,
        Key.OemSemicolon => IdeKey.Semicolon,
        Key.OemQuotes => IdeKey.Quote,
        Key.OemOpenBrackets => IdeKey.OpenBracket,
        Key.OemCloseBrackets => IdeKey.CloseBracket,
        Key.OemTilde => IdeKey.Backquote,
        _ => IdeKey.None
    };

    public static Key ToAvaloniaKey(IdeKey key) => key switch
    {
        IdeKey.A => Key.A,
        IdeKey.B => Key.B,
        IdeKey.C => Key.C,
        IdeKey.D => Key.D,
        IdeKey.E => Key.E,
        IdeKey.F => Key.F,
        IdeKey.G => Key.G,
        IdeKey.H => Key.H,
        IdeKey.I => Key.I,
        IdeKey.J => Key.J,
        IdeKey.K => Key.K,
        IdeKey.L => Key.L,
        IdeKey.M => Key.M,
        IdeKey.N => Key.N,
        IdeKey.O => Key.O,
        IdeKey.P => Key.P,
        IdeKey.Q => Key.Q,
        IdeKey.R => Key.R,
        IdeKey.S => Key.S,
        IdeKey.T => Key.T,
        IdeKey.U => Key.U,
        IdeKey.V => Key.V,
        IdeKey.W => Key.W,
        IdeKey.X => Key.X,
        IdeKey.Y => Key.Y,
        IdeKey.Z => Key.Z,
        IdeKey.D0 => Key.D0,
        IdeKey.D1 => Key.D1,
        IdeKey.D2 => Key.D2,
        IdeKey.D3 => Key.D3,
        IdeKey.D4 => Key.D4,
        IdeKey.D5 => Key.D5,
        IdeKey.D6 => Key.D6,
        IdeKey.D7 => Key.D7,
        IdeKey.D8 => Key.D8,
        IdeKey.D9 => Key.D9,
        IdeKey.F1 => Key.F1,
        IdeKey.F2 => Key.F2,
        IdeKey.F3 => Key.F3,
        IdeKey.F4 => Key.F4,
        IdeKey.F5 => Key.F5,
        IdeKey.F6 => Key.F6,
        IdeKey.F7 => Key.F7,
        IdeKey.F8 => Key.F8,
        IdeKey.F9 => Key.F9,
        IdeKey.F10 => Key.F10,
        IdeKey.F11 => Key.F11,
        IdeKey.F12 => Key.F12,
        IdeKey.Comma => Key.OemComma,
        IdeKey.Period => Key.OemPeriod,
        IdeKey.Slash => Key.OemQuestion,
        IdeKey.Backslash => Key.OemPipe,
        IdeKey.Space => Key.Space,
        IdeKey.Enter => Key.Enter,
        IdeKey.Escape => Key.Escape,
        IdeKey.Tab => Key.Tab,
        IdeKey.Back => Key.Back,
        IdeKey.Delete => Key.Delete,
        IdeKey.Up => Key.Up,
        IdeKey.Down => Key.Down,
        IdeKey.Left => Key.Left,
        IdeKey.Right => Key.Right,
        IdeKey.Home => Key.Home,
        IdeKey.End => Key.End,
        IdeKey.PageUp => Key.PageUp,
        IdeKey.PageDown => Key.PageDown,
        IdeKey.Minus => Key.OemMinus,
        IdeKey.Equal => Key.OemPlus,
        IdeKey.Semicolon => Key.OemSemicolon,
        IdeKey.Quote => Key.OemQuotes,
        IdeKey.OpenBracket => Key.OemOpenBrackets,
        IdeKey.CloseBracket => Key.OemCloseBrackets,
        IdeKey.Backquote => Key.OemTilde,
        _ => Key.None
    };
}
