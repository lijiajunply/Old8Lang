using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.Modules.Official;

/// <summary>
/// 结构化分级日志模块（模块名 <c>Log</c>）：支持 Debug/Info/Warn/Error、级别过滤、
/// 结构化字段、文本/JSON 输出格式与可配置输出目标；配置按执行会话隔离。
/// </summary>
public static class LogLib
{
    private sealed class LogState
    {
        public int MinimumLevel { get; set; } = LevelInfo;
        public string Format { get; set; } = "text";
        public string Output { get; set; } = "stdout";
    }

    private const int LevelDebug = 0;
    private const int LevelInfo = 1;
    private const int LevelWarn = 2;
    private const int LevelError = 3;

    private static readonly ConditionalWeakTable<object, LogState> Sessions = new();

    private static LogState CurrentState() =>
        Sessions.GetValue(ExecutionSessionContext.ResolveKey(), static _ => new LogState());

    /// <summary>输出 Debug 级别日志。</summary>
    public static void Debug(string message, object? fields = null) => Write("debug", LevelDebug, message, fields);

    /// <summary>输出 Info 级别日志。</summary>
    public static void Info(string message, object? fields = null) => Write("info", LevelInfo, message, fields);

    /// <summary>输出 Warn 级别日志。</summary>
    public static void Warn(string message, object? fields = null) => Write("warn", LevelWarn, message, fields);

    /// <summary>输出 Warn 级别日志（别名）。</summary>
    public static void Warning(string message, object? fields = null) => Write("warn", LevelWarn, message, fields);

    /// <summary>输出 Error 级别日志。</summary>
    public static void Error(string message, object? fields = null) => Write("error", LevelError, message, fields);

    /// <summary>设置最低输出级别（debug / info / warn / error）。</summary>
    public static void SetLevel(string level)
    {
        CurrentState().MinimumLevel = ParseLevel(level);
    }

    /// <summary>获取当前会话的最低输出级别。</summary>
    public static string GetLevel() => LevelName(CurrentState().MinimumLevel);

    /// <summary>设置输出格式（text / json）。</summary>
    public static void SetFormat(string format)
    {
        var normalized = format.Trim().ToLowerInvariant();
        if (normalized is not ("text" or "json"))
            throw new ArgumentException($"未知的日志格式 '{format}'，可选: text / json", nameof(format));
        CurrentState().Format = normalized;
    }

    /// <summary>获取当前会话的输出格式。</summary>
    public static string GetFormat() => CurrentState().Format;

    /// <summary>设置输出目标（stdout / stderr / none 或文件路径）。</summary>
    public static void SetOutput(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
            throw new ArgumentException("日志输出目标不能为空", nameof(target));
        var normalized = target.Trim();
        var lower = normalized.ToLowerInvariant();
        CurrentState().Output = lower switch
        {
            "stdout" or "console" or "out" => "stdout",
            "stderr" or "err" or "error" => "stderr",
            "none" or "silent" or "null" => "none",
            _ => normalized
        };
    }

    /// <summary>获取当前会话的输出目标。</summary>
    public static string GetOutput() => CurrentState().Output;

    /// <summary>重置当前会话的日志配置为默认值（info / text / stdout）。</summary>
    public static void Reset()
    {
        var state = CurrentState();
        state.MinimumLevel = LevelInfo;
        state.Format = "text";
        state.Output = "stdout";
    }

    /// <summary>判断指定级别在当前会话是否会被输出。</summary>
    public static bool IsEnabled(string level) => ParseLevel(level) >= CurrentState().MinimumLevel;

    private static void Write(string levelName, int level, string message, object? fields)
    {
        var state = CurrentState();
        if (level < state.MinimumLevel) return;

        var timestamp = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        var fieldMap = ConvertFields(fields);
        var line = state.Format == "json"
            ? FormatJson(timestamp, levelName, message, fieldMap)
            : FormatText(timestamp, levelName, message, fieldMap);

        lock (state)
        {
            switch (state.Output)
            {
                case "stdout":
                    ExecutionOutput.WriteLine(line);
                    break;
                case "stderr":
                    ExecutionOutput.ErrorWriteLine(line);
                    break;
                case "none":
                    break;
                default:
                    File.AppendAllText(state.Output, line + Environment.NewLine);
                    break;
            }
        }
    }

    private static string FormatText(string timestamp, string level, string message,
        IReadOnlyList<KeyValuePair<string, object?>> fields)
    {
        var parts = new List<string> { timestamp, $"[{level.ToUpperInvariant()}]", message };
        foreach (var (key, value) in fields)
            parts.Add($"{key}={FormatScalar(value)}");
        return string.Join(" ", parts);
    }

    private static string FormatJson(string timestamp, string level, string message,
        IReadOnlyList<KeyValuePair<string, object?>> fields)
    {
        var payload = new Dictionary<string, object?>
        {
            ["timestamp"] = timestamp,
            ["level"] = level,
            ["message"] = message,
            ["fields"] = fields.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
        };
        return JsonSerializer.Serialize(payload);
    }

    private static string FormatScalar(object? value) => value switch
    {
        null => "null",
        string text => text,
        bool boolean => boolean ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty
    };

    private static List<KeyValuePair<string, object?>> ConvertFields(object? fields)
    {
        var result = new List<KeyValuePair<string, object?>>();
        if (fields is null) return result;

        var plain = LanguageValueProjection.ToPlain(fields, VariateManager.CurrentNativeCallManager);
        if (plain is null) return result;
        if (plain is IDictionary dictionary)
        {
            foreach (DictionaryEntry entry in dictionary)
            {
                result.Add(new KeyValuePair<string, object?>(
                    Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? "null",
                    ToPlainJsonScalar(entry.Value)));
            }

            return result;
        }

        foreach (var item in plain is IEnumerable sequence and not string
                     ? sequence.Cast<object?>()
                     : [plain])
        {
            var entry = item is DictionaryEntry dictionaryEntry
                ? new KeyValuePair<string, object?>(
                    Convert.ToString(dictionaryEntry.Key, CultureInfo.InvariantCulture) ?? "null",
                    ToPlainJsonScalar(dictionaryEntry.Value))
                : item is KeyValuePair<string, object?> pair
                    ? new KeyValuePair<string, object?>(pair.Key, ToPlainJsonScalar(pair.Value))
                    : throw new ArgumentException("结构字段必须是键为字符串的字典");
            result.Add(entry);
        }

        return result;
    }

    private static object? ToPlainJsonScalar(object? value) => value switch
    {
        null or string or bool or int or long or double or float or decimal => value,
        IConvertible convertible => convertible.ToString(CultureInfo.InvariantCulture),
        _ => value.ToString()
    };

    private static int ParseLevel(string level)
    {
        return level.Trim().ToLowerInvariant() switch
        {
            "debug" => LevelDebug,
            "info" or "information" => LevelInfo,
            "warn" or "warning" => LevelWarn,
            "error" or "err" => LevelError,
            _ => throw new ArgumentException($"未知的日志级别 '{level}'，可选: debug / info / warn / error", nameof(level))
        };
    }

    private static string LevelName(int level) => level switch
    {
        LevelDebug => "debug",
        LevelInfo => "info",
        LevelWarn => "warn",
        LevelError => "error",
        _ => "info"
    };
}
