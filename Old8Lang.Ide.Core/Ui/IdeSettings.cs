using System.Text.Json.Serialization;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// 桌面 IDE 用户全局设置（跨工作区持久化在用户配置目录的 <c>settings.json</c>）。
/// 与项目级 <see cref="IdeSessionState"/> 彻底分离。
/// </summary>
public sealed class IdeSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public AppearanceSettings Appearance { get; set; } = new();
    public EditorSettings Editor { get; set; } = new();
    public NavigationSettings Navigation { get; set; } = new();
    public RunSettings Run { get; set; } = new();
    public DebugSettings Debug { get; set; } = new();
    public ServicesSettings Services { get; set; } = new();

    public static IdeSettings CreateDefault() => new();

    /// <summary>
    /// 返回一份所有字段均经过安全范围夹紧与空值兜底的深拷贝。
    /// </summary>
    public IdeSettings Normalize() => new()
    {
        SchemaVersion = CurrentSchemaVersion,
        Appearance = (Appearance ?? new AppearanceSettings()).Normalize(),
        Editor = (Editor ?? new EditorSettings()).Normalize(),
        Navigation = (Navigation ?? new NavigationSettings()).Normalize(),
        Run = (Run ?? new RunSettings()).Normalize(),
        Debug = (Debug ?? new DebugSettings()).Normalize(),
        Services = (Services ?? new ServicesSettings()).Normalize()
    };

    /// <summary>
    /// 从旧版 <c>session.json</c> 中无损迁移外观与导航全局偏好。
    /// </summary>
    public static IdeSettings MigrateFromLegacySession(IdeSessionState legacySession)
    {
        ArgumentNullException.ThrowIfNull(legacySession);
        var settings = CreateDefault();
        settings.Appearance.Theme = IdeUiPreferences.ParseTheme(legacySession.ThemePreference);
        settings.Appearance.Density = IdeUiPreferences.ParseDensity(legacySession.DensityPreference);
        settings.Appearance.HighContrast = legacySession.HighContrastEnabled;
        settings.Appearance.Motion = IdeUiPreferences.ParseMotion(legacySession.MotionPreference);
        settings.Navigation.DoubleShiftSearchEnabled = legacySession.DoubleShiftSearchEnabled;
        return settings.Normalize();
    }

    public static bool HasLegacyGlobalPreferences(IdeSessionState? legacySession) =>
        legacySession is not null &&
        (!string.IsNullOrWhiteSpace(legacySession.ThemePreference) ||
         !string.IsNullOrWhiteSpace(legacySession.DensityPreference) ||
         legacySession.HighContrastEnabled ||
         !string.IsNullOrWhiteSpace(legacySession.MotionPreference) ||
         !legacySession.DoubleShiftSearchEnabled);
}

public sealed class AppearanceSettings
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public UiThemePreference Theme { get; set; } = UiThemePreference.System;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public UiDensity Density { get; set; } = UiDensity.Standard;

    public bool UseIslandsLayout { get; set; } = true;
    public bool HighContrast { get; set; }
    public bool EnableWindowTransparency { get; set; } = true;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public UiMotionPreference Motion { get; set; } = UiMotionPreference.System;

    public AppearanceSettings Normalize() => new()
    {
        Theme = Enum.IsDefined(Theme) ? Theme : UiThemePreference.System,
        Density = Enum.IsDefined(Density) ? Density : UiDensity.Standard,
        UseIslandsLayout = UseIslandsLayout,
        HighContrast = HighContrast,
        EnableWindowTransparency = EnableWindowTransparency,
        Motion = Enum.IsDefined(Motion) ? Motion : UiMotionPreference.System
    };
}

public sealed class EditorSettings
{
    public const double MinFontSize = 11;
    public const double MaxFontSize = 24;
    public const double DefaultFontSize = 13;
    public const int DefaultTabSize = 4;

    public string FontFamily { get; set; } = "";
    public double FontSize { get; set; } = DefaultFontSize;
    public int TabSize { get; set; } = DefaultTabSize;
    public bool ConvertTabsToSpaces { get; set; } = true;
    public bool WordWrap { get; set; }
    public bool ShowLineNumbers { get; set; } = true;
    public bool ShowWhitespace { get; set; }
    public bool FormatOnSave { get; set; }
    public bool ParameterHints { get; set; } = true;
    public bool InferredTypeHints { get; set; }
    public bool CodeLensReferences { get; set; } = true;
    public bool DocumentHighlights { get; set; } = true;
    public bool Folding { get; set; } = true;
    public bool DocumentLinks { get; set; } = true;
    public bool SemanticTokens { get; set; } = true;
    public bool CompletionHistory { get; set; }
    public string DiagnosticsLevel { get; set; } = "warning";
    public Dictionary<string, string> DiagnosticRules { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static int NormalizeTabSize(int value) => value switch
    {
        <= 2 => 2,
        <= 6 => 4,
        _ => 8
    };

    public EditorSettings Normalize() => new()
    {
        FontFamily = (FontFamily ?? "").Trim(),
        FontSize = double.IsFinite(FontSize)
            ? Math.Clamp(Math.Round(FontSize, 1), MinFontSize, MaxFontSize)
            : DefaultFontSize,
        TabSize = NormalizeTabSize(TabSize),
        ConvertTabsToSpaces = ConvertTabsToSpaces,
        WordWrap = WordWrap,
        ShowLineNumbers = ShowLineNumbers,
        ShowWhitespace = ShowWhitespace,
        FormatOnSave = FormatOnSave,
        ParameterHints = ParameterHints,
        InferredTypeHints = InferredTypeHints,
        CodeLensReferences = CodeLensReferences,
        DocumentHighlights = DocumentHighlights,
        Folding = Folding,
        DocumentLinks = DocumentLinks,
        SemanticTokens = SemanticTokens,
        CompletionHistory = CompletionHistory,
        DiagnosticsLevel = NormalizeDiagnosticsLevel(DiagnosticsLevel),
        DiagnosticRules = new Dictionary<string, string>(
            (DiagnosticRules ?? []).Where(pair => !string.IsNullOrWhiteSpace(pair.Key)),
            StringComparer.OrdinalIgnoreCase)
    };

    public static string NormalizeDiagnosticsLevel(string? level) =>
        (level ?? "").Trim().ToLowerInvariant() switch
        {
            "error" or "warning" or "information" or "hint" => level!.Trim().ToLowerInvariant(),
            _ => "warning"
        };
}

public sealed class NavigationSettings
{
    public const int MinDoubleShiftWindowMs = 200;
    public const int MaxDoubleShiftWindowMs = 600;
    public const int DefaultDoubleShiftWindowMs = 350;

    public bool DoubleShiftSearchEnabled { get; set; } = true;
    public int DoubleShiftWindowMs { get; set; } = DefaultDoubleShiftWindowMs;

    /// <summary>
    /// 快捷键预设。缺失、未知字符串或越界整数在反序列化与 <see cref="Normalize"/> 中安全回退到 Old8Lang。
    /// </summary>
    [JsonConverter(typeof(ShortcutPresetJsonConverter))]
    public ShortcutPreset ShortcutPreset { get; set; } = ShortcutPreset.Old8Lang;

    public NavigationSettings Normalize() => new()
    {
        DoubleShiftSearchEnabled = DoubleShiftSearchEnabled,
        DoubleShiftWindowMs = Math.Clamp(DoubleShiftWindowMs, MinDoubleShiftWindowMs, MaxDoubleShiftWindowMs),
        ShortcutPreset = Enum.IsDefined(ShortcutPreset) ? ShortcutPreset : ShortcutPreset.Old8Lang
    };
}

public sealed class RunSettings
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ExecutionMode DefaultExecutionMode { get; set; } = ExecutionMode.Interpreter;

    public List<string> DefaultPreprocessorSymbols { get; set; } = [];
    public bool AutoSaveBeforeRun { get; set; } = true;
    public bool FocusOutputOnRun { get; set; }

    public RunSettings Normalize() => new()
    {
        DefaultExecutionMode = Enum.IsDefined(DefaultExecutionMode)
            ? DefaultExecutionMode
            : ExecutionMode.Interpreter,
        DefaultPreprocessorSymbols = (DefaultPreprocessorSymbols ?? [])
            .Select(s => s?.Trim() ?? "")
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList(),
        AutoSaveBeforeRun = AutoSaveBeforeRun,
        FocusOutputOnRun = FocusOutputOnRun
    };
}

public sealed class DebugSettings
{
    public const string DefaultHost = "127.0.0.1";
    public const int DefaultPort = 4711;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ExecutionMode DefaultDebugMode { get; set; } = ExecutionMode.Vm;

    public bool StopOnEntry { get; set; }
    public string DefaultRemoteHost { get; set; } = DefaultHost;
    public int DefaultRemotePort { get; set; } = DefaultPort;

    public DebugSettings Normalize() => new()
    {
        DefaultDebugMode = DefaultDebugMode is ExecutionMode.Interpreter or ExecutionMode.Vm
            ? DefaultDebugMode
            : ExecutionMode.Vm,
        StopOnEntry = StopOnEntry,
        DefaultRemoteHost = string.IsNullOrWhiteSpace(DefaultRemoteHost) ? DefaultHost : DefaultRemoteHost.Trim(),
        DefaultRemotePort = DefaultRemotePort is >= 1 and <= 65535 ? DefaultRemotePort : DefaultPort
    };
}

public sealed class ServicesSettings
{
    public bool LspTraceEnabled { get; set; }

    /// <summary>显式 CLI 路径；空表示自动探测（随附 → PATH → 已识别开发仓库）。</summary>
    public string CliPath { get; set; } = "";

    /// <summary>显式 Language Server 路径，与 CLI 独立探测。</summary>
    public string LspPath { get; set; } = "";

    /// <summary>显式 Worker 路径，与 CLI/LSP 独立探测。</summary>
    public string WorkerPath { get; set; } = "";

    /// <summary>显式源码仓库根目录；配置无效时报错而不是静默回退。</summary>
    public string RepositoryRoot { get; set; } = "";

    public ServicesSettings Normalize() => new()
    {
        LspTraceEnabled = LspTraceEnabled,
        CliPath = (CliPath ?? "").Trim(),
        LspPath = (LspPath ?? "").Trim(),
        WorkerPath = (WorkerPath ?? "").Trim(),
        RepositoryRoot = (RepositoryRoot ?? "").Trim()
    };
}
