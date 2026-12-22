
namespace Old8Lang.Ide.ViewModels;

public sealed record ShortcutReferenceItem(
    string Category,
    string Title,
    string Shortcut,
    string ScopeDisplay = "全局",
    string? PlatformAliases = null,
    string? DisabledReason = null,
    string CommandId = "",
    bool IsBound = true,
    int Stage = 0)
{
    public string DisabledReasonDisplay =>
        string.IsNullOrWhiteSpace(DisabledReason) ? "" : $"当前不可用：{DisabledReason}";

    public bool HasDisabledReason => !string.IsNullOrWhiteSpace(DisabledReason);

    public bool HasPlatformAliases => !string.IsNullOrWhiteSpace(PlatformAliases);

    public string ScopeLine => $"作用域：{ScopeDisplay}";

    public string PlatformAliasesLine => HasPlatformAliases ? $"平台别名：{PlatformAliases}" : "";

    public string StageLabel => Stage switch
    {
        1 => "A",
        2 => "B",
        3 => "C",
        _ => ""
    };
}

public sealed record SettingsChoice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}
