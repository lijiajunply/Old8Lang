using System.Text.Json;
using System.Text.Json.Serialization;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Workspace;

namespace Old8Lang.Ide.Core.Ui;

public sealed record IdeSettingsLoadResult(
    IdeSettings Settings,
    bool MigratedFromLegacySession,
    bool FellBackDueToCorruption,
    string? WarningMessage = null);

/// <summary>
/// 用户全局设置 <c>settings.json</c> 的原子读写与旧会话无损迁移存储。
/// 支持通过构造函数或环境变量 <c>OLD8LANG_IDE_SETTINGS_PATH</c> 隔离配置路径。
/// </summary>
public sealed class IdeSettingsStore
{
    public const string SettingsPathEnvVar = "OLD8LANG_IDE_SETTINGS_PATH";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public IdeSettingsStore(string? settingsFilePath = null)
    {
        SettingsFilePath = !string.IsNullOrWhiteSpace(settingsFilePath)
            ? Path.GetFullPath(settingsFilePath)
            : ResolveDefaultSettingsPath();
    }

    public string SettingsFilePath { get; }

    public static string ResolveDefaultSettingsPath()
    {
        var envPath = Environment.GetEnvironmentVariable(SettingsPathEnvVar);
        if (!string.IsNullOrWhiteSpace(envPath))
        {
            return Path.GetFullPath(envPath.Trim());
        }

        if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, "Library", "Application Support", "Old8Lang.Ide", "settings.json");
        }

        if (OperatingSystem.IsWindows())
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "Old8Lang.Ide", "settings.json");
        }

        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (!string.IsNullOrWhiteSpace(xdg))
        {
            return Path.Combine(xdg.Trim(), "old8lang-ide", "settings.json");
        }

        var linuxHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(linuxHome, ".config", "old8lang-ide", "settings.json");
    }

    public IdeSettingsLoadResult Load(IdeSessionState? legacySessionForMigration = null)
    {
        if (File.Exists(SettingsFilePath))
        {
            try
            {
                var json = File.ReadAllText(SettingsFilePath);
                var parsed = JsonSerializer.Deserialize<IdeSettings>(json, JsonOptions);
                if (parsed is not null)
                {
                    return new IdeSettingsLoadResult(
                        parsed.Normalize(),
                        MigratedFromLegacySession: false,
                        FellBackDueToCorruption: false);
                }

                return new IdeSettingsLoadResult(
                    IdeSettings.CreateDefault(),
                    MigratedFromLegacySession: false,
                    FellBackDueToCorruption: true,
                    WarningMessage: "全局设置文件为空，已回退默认设置。");
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                return new IdeSettingsLoadResult(
                    IdeSettings.CreateDefault(),
                    MigratedFromLegacySession: false,
                    FellBackDueToCorruption: true,
                    WarningMessage: "全局设置文件损坏或无法读取，已回退默认设置。");
            }
        }

        if (IdeSettings.HasLegacyGlobalPreferences(legacySessionForMigration))
        {
            var migrated = IdeSettings.MigrateFromLegacySession(legacySessionForMigration!);
            TrySave(migrated);
            return new IdeSettingsLoadResult(
                migrated,
                MigratedFromLegacySession: true,
                FellBackDueToCorruption: false,
                WarningMessage: "已自动从旧版工作区会话迁移全局外观与导航设置。");
        }

        return new IdeSettingsLoadResult(
            IdeSettings.CreateDefault(),
            MigratedFromLegacySession: false,
            FellBackDueToCorruption: false);
    }

    public void Save(IdeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = settings.Normalize();
        var directory = Path.GetDirectoryName(SettingsFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(normalized, JsonOptions);
        AtomicFile.Save(SettingsFilePath, json);
    }

    public bool TrySave(IdeSettings settings)
    {
        try
        {
            Save(settings);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
