using System.Text.Json;
using System.Text.Json.Serialization;

namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// 桌面 IDE 快捷键预设：VS Code 官方默认键位（默认）与 Visual Studio 2022 General 键位。
/// </summary>
public enum ShortcutPreset
{
    VSCode = 0,
    VS = 1
}

/// <summary>桌面平台；用于按键显示别名与平台限定绑定。</summary>
public enum IdePlatform
{
    Windows = 0,
    Linux = 1,
    MacOs = 2
}

[Flags]
public enum ShortcutPlatforms
{
    None = 0,
    Windows = 1 << 0,
    Linux = 1 << 1,
    MacOs = 1 << 2,
    NonMac = Windows | Linux,
    All = NonMac | MacOs
}

/// <summary>结构化修饰键集合；与 Avalonia 解耦，便于纯逻辑测试。</summary>
[Flags]
public enum IdeKeyModifiers
{
    None = 0,
    Control = 1 << 0,
    Shift = 1 << 1,
    Alt = 1 << 2,
    Meta = 1 << 3
}

/// <summary>快捷键模型使用的逻辑键码（不含输入法/死键）。</summary>
public enum IdeKey
{
    None = 0,
    A,
    B,
    C,
    D,
    E,
    F,
    G,
    H,
    I,
    J,
    K,
    L,
    M,
    N,
    O,
    P,
    Q,
    R,
    S,
    T,
    U,
    V,
    W,
    X,
    Y,
    Z,
    D0,
    D1,
    D2,
    D3,
    D4,
    D5,
    D6,
    D7,
    D8,
    D9,
    F1,
    F2,
    F3,
    F4,
    F5,
    F6,
    F7,
    F8,
    F9,
    F10,
    F11,
    F12,
    Comma,
    Period,
    Slash,
    Backslash,
    Space,
    Enter,
    Escape,
    Tab,
    Back,
    Delete,
    Up,
    Down,
    Left,
    Right,
    Home,
    End,
    PageUp,
    PageDown,
    Minus,
    Equal,
    Semicolon,
    Quote,
    OpenBracket,
    CloseBracket,
    Backquote
}

/// <summary>
/// 绑定作用域。Global 表示工作区全局命令（弹窗/补全/局部输入控件优先处理时除外）；
/// Editor 表示只在源码编辑器获得焦点时生效的源码操作。
/// </summary>
public enum ShortcutScope
{
    Global = 0,
    Editor = 1
}

/// <summary>按键按下时的焦点上下文，用于决定哪些作用域可参与匹配。</summary>
public enum ShortcutFocusKind
{
    Editor = 0,
    TextInput = 1,
    Overlay = 2,
    Popup = 3,
    UiControl = 4
}

/// <summary>一步按键：逻辑键码 + 精确修饰键集合。</summary>
public sealed record ShortcutGesture(IdeKey Key, IdeKeyModifiers Modifiers)
{
    public bool IsValid => Key != IdeKey.None;

    public override string ToString() => ShortcutFormatting.FormatGesture(this, IdePlatform.Windows);
}

/// <summary>
/// 一条快捷键绑定。序列绑定（如 Ctrl+K, Ctrl+C）用多步 <see cref="Steps"/> 表示，
/// 每一步都有完整修饰键；同一有效作用域内不允许重复绑定或单键与序列前缀冲突。
/// </summary>
public sealed record ShortcutBinding(
    ShortcutPreset Preset,
    IdePlatform Platform,
    ShortcutScope Scope,
    string CommandId,
    IReadOnlyList<ShortcutGesture> Steps,
    bool IsPrimaryHint,
    int Stage,
    int Order)
{
    public bool IsSequence => Steps.Count > 1;

    public string DisplayText => ShortcutFormatting.FormatSteps(Steps, Platform);
}

/// <summary>设置页按键查询用：一条命令在当前预设/平台上的绑定展示信息。</summary>
public sealed record ShortcutBindingDisplay(
    string CommandId,
    string Gesture,
    ShortcutScope Scope,
    bool IsPrimary,
    int Stage)
{
    public string ScopeDisplay => Scope == ShortcutScope.Editor ? "编辑器" : "全局";
}

public enum ShortcutPresetChangeKind
{
    Changed = 0,
    Added = 1,
    Removed = 2
}

/// <summary>预设切换前的按键用途差异（列出将改变用途、新增或移除的键）。</summary>
public sealed record ShortcutPresetChange(
    ShortcutPresetChangeKind Kind,
    string Gesture,
    string? OldCommandId,
    string? NewCommandId,
    string? OldCommandTitle,
    string? NewCommandTitle)
{
    public string KindLabel => Kind switch
    {
        ShortcutPresetChangeKind.Changed => "改变用途",
        ShortcutPresetChangeKind.Added => "新增",
        ShortcutPresetChangeKind.Removed => "移除",
        _ => ""
    };

    public string Summary
    {
        get
        {
            var oldTitle = OldCommandTitle ?? "未绑定";
            var newTitle = NewCommandTitle ?? "未绑定";
            return Kind switch
            {
                ShortcutPresetChangeKind.Changed => $"{Gesture}：{oldTitle} → {newTitle}",
                ShortcutPresetChangeKind.Added => $"{Gesture}：{newTitle}",
                ShortcutPresetChangeKind.Removed => $"{Gesture}：{oldTitle}",
                _ => Gesture
            };
        }
    }
}

/// <summary>快捷键显示文本格式化；修饰键顺序固定为 Cmd/Meta、Ctrl、Alt、Shift。</summary>
public static class ShortcutFormatting
{
    public static string FormatGesture(ShortcutGesture gesture, IdePlatform platform)
    {
        var parts = new List<string>(5);
        if (gesture.Modifiers.HasFlag(IdeKeyModifiers.Meta))
        {
            parts.Add(platform == IdePlatform.MacOs ? "Cmd" : "Win");
        }

        if (gesture.Modifiers.HasFlag(IdeKeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (gesture.Modifiers.HasFlag(IdeKeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (gesture.Modifiers.HasFlag(IdeKeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        parts.Add(FormatKey(gesture.Key));
        return string.Join('+', parts);
    }

    public static string FormatSteps(IReadOnlyList<ShortcutGesture> steps, IdePlatform platform) =>
        string.Join(", ", steps.Select(s => FormatGesture(s, platform)));

    public static string FormatModifiers(IdeKeyModifiers modifiers, IdePlatform platform)
    {
        var parts = new List<string>(4);
        if (modifiers.HasFlag(IdeKeyModifiers.Meta))
        {
            parts.Add(platform == IdePlatform.MacOs ? "Cmd" : "Win");
        }

        if (modifiers.HasFlag(IdeKeyModifiers.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(IdeKeyModifiers.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(IdeKeyModifiers.Shift)) parts.Add("Shift");
        return string.Join('+', parts);
    }

    public static string FormatKey(IdeKey key) => key switch
    {
        IdeKey.D0 => "0",
        IdeKey.D1 => "1",
        IdeKey.D2 => "2",
        IdeKey.D3 => "3",
        IdeKey.D4 => "4",
        IdeKey.D5 => "5",
        IdeKey.D6 => "6",
        IdeKey.D7 => "7",
        IdeKey.D8 => "8",
        IdeKey.D9 => "9",
        IdeKey.Comma => ",",
        IdeKey.Period => ".",
        IdeKey.Slash => "/",
        IdeKey.Backslash => "\\",
        IdeKey.Space => "Space",
        IdeKey.Enter => "Enter",
        IdeKey.Escape => "Esc",
        IdeKey.Tab => "Tab",
        IdeKey.Back => "Backspace",
        IdeKey.Delete => "Delete",
        IdeKey.Up => "Up",
        IdeKey.Down => "Down",
        IdeKey.Left => "Left",
        IdeKey.Right => "Right",
        IdeKey.Home => "Home",
        IdeKey.End => "End",
        IdeKey.PageUp => "PageUp",
        IdeKey.PageDown => "PageDown",
        IdeKey.Minus => "-",
        IdeKey.Equal => "=",
        IdeKey.Semicolon => ";",
        IdeKey.Quote => "'",
        IdeKey.OpenBracket => "[",
        IdeKey.CloseBracket => "]",
        IdeKey.Backquote => "`",
        IdeKey.None => "",
        _ => key.ToString()
    };

    public static IdePlatform DetectCurrentPlatform()
    {
        if (OperatingSystem.IsMacOS()) return IdePlatform.MacOs;
        if (OperatingSystem.IsWindows()) return IdePlatform.Windows;
        return IdePlatform.Linux;
    }

    extension(IdePlatform platform)
    {
        public ShortcutPlatforms ToPlatforms() => platform switch
        {
            IdePlatform.Windows => ShortcutPlatforms.Windows,
            IdePlatform.Linux => ShortcutPlatforms.Linux,
            IdePlatform.MacOs => ShortcutPlatforms.MacOs,
            _ => ShortcutPlatforms.None
        };
    }
}

/// <summary>
/// 容错解析 <see cref="ShortcutPreset"/>：缺失、未知字符串或越界整数安全回退到 VS Code；
/// 旧版 <c>old8Lang</c> 迁移到 VS Code，旧版 <c>visualStudio</c> 迁移到 VS。
/// </summary>
public sealed class ShortcutPresetJsonConverter : JsonConverter<ShortcutPreset>
{
    public static ShortcutPreset Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return ShortcutPreset.VSCode;
        return text.Trim().ToLowerInvariant() switch
        {
            "vscode" or "vs code" or "vscodekeymap" or "code" or
                "old8lang" or "old8" or "default" or "legacy" => ShortcutPreset.VSCode,
            "vs" or "visualstudio" or "visual studio" or "vs2022" or
                "visual studio 2022" or "visualstudiopreset" => ShortcutPreset.VS,
            _ => ShortcutPreset.VSCode
        };
    }

    public override ShortcutPreset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return Parse(reader.GetString());
            case JsonTokenType.Number:
                return reader.TryGetInt32(out var value) && Enum.IsDefined(typeof(ShortcutPreset), value)
                    ? (ShortcutPreset)value
                    : ShortcutPreset.VSCode;
            case JsonTokenType.Null:
                return ShortcutPreset.VSCode;
            default:
                reader.Skip();
                return ShortcutPreset.VSCode;
        }
    }

    public override void Write(Utf8JsonWriter writer, ShortcutPreset value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value == ShortcutPreset.VS ? "vs" : "vscode");
    }
}
