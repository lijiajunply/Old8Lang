using System.Collections;
using System.Globalization;
using Old8Lang;

namespace Old8LangLib;

/// <summary>
/// 命令行参数解析模块（模块名 <c>Args</c>）：支持标志、选项、位置参数与帮助文本生成。
/// </summary>
public static class ArgsLib
{
    private sealed record ParameterSpec(string Name, string[] Aliases, bool HasDefault, string? DefaultValue);

    private sealed class ParsedSchema
    {
        public List<ParameterSpec> Flags { get; } = [];
        public List<ParameterSpec> Options { get; } = [];
        public List<string> Positionals { get; } = [];
    }

    /// <summary>返回当前脚本运行期实参列表。</summary>
    public static string[] GetArgs() => [.. ScriptArguments.Current];

    /// <summary>当前脚本运行期实参（<see cref="GetArgs"/> 的别名）。</summary>
    public static string[] RuntimeArgs() => GetArgs();

    /// <summary>当前脚本运行期实参（<see cref="GetArgs"/> 的别名）。</summary>
    public static string[] Current() => GetArgs();

    /// <summary>
    /// 解析命令行参数。
    /// </summary>
    /// <param name="args">参数列表；null 时使用当前脚本运行期实参</param>
    /// <param name="flags">标志规格列表（如 <c>["verbose", "debug|d"]</c>）</param>
    /// <param name="options">选项规格列表（如 <c>["output|o", "count|c=1"]</c>）</param>
    /// <param name="positionals">位置参数名称列表（如 <c>["input", "output"]</c>）</param>
    /// <returns>包含 flags / options / positionals 及扁平键的字典</returns>
    public static Dictionary<string, object?> Parse(
        object? args = null,
        object? flags = null,
        object? options = null,
        object? positionals = null)
    {
        var schema = BuildSchema(ref flags, ref options, ref positionals);
        var tokens = args is null ? [.. ScriptArguments.Current] : ToStringList(args);

        var flagValues = new Dictionary<string, bool>(StringComparer.Ordinal);
        var optionValues = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var flag in schema.Flags) flagValues[flag.Name] = false;
        foreach (var option in schema.Options)
            optionValues[option.Name] = option.HasDefault ? option.DefaultValue : null;

        var flagKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var optionKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var flag in schema.Flags)
        {
            flagKeys[flag.Name] = flag.Name;
            foreach (var alias in flag.Aliases) flagKeys[alias] = flag.Name;
        }

        foreach (var option in schema.Options)
        {
            optionKeys[option.Name] = option.Name;
            foreach (var alias in option.Aliases) optionKeys[alias] = option.Name;
        }

        var positionalsRaw = new List<string>();
        var optionsEnded = false;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (!optionsEnded && token == "--")
            {
                optionsEnded = true;
                continue;
            }

            if (!optionsEnded && token.StartsWith("--", StringComparison.Ordinal) && token.Length > 2)
            {
                var body = token[2..];
                var equalsIndex = body.IndexOf('=');
                var name = equalsIndex >= 0 ? body[..equalsIndex] : body;
                var inline = equalsIndex >= 0 ? body[(equalsIndex + 1)..] : null;
                ConsumeLong(name, inline, tokens, ref i, flagKeys, optionKeys, flagValues, optionValues);
                continue;
            }

            if (!optionsEnded && token.StartsWith('-') && token.Length > 1 && !IsNegativeNumber(token))
            {
                var body = token[1..];
                var equalsIndex = body.IndexOf('=');
                var name = equalsIndex >= 0 ? body[..equalsIndex] : body;
                var inline = equalsIndex >= 0 ? body[(equalsIndex + 1)..] : null;
                if (inline is null && name.Length > 1 &&
                    name.All(static ch => ch != '-') &&
                    optionKeys.ContainsKey(name) is false &&
                    name.All(ch => flagKeys.ContainsKey(ch.ToString())))
                {
                    foreach (var ch in name)
                        flagValues[flagKeys[ch.ToString()]] = true;
                    continue;
                }

                ConsumeLong(name, inline, tokens, ref i, flagKeys, optionKeys, flagValues, optionValues);
                continue;
            }

            positionalsRaw.Add(token);
        }

        var positionalValues = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var i = 0; i < schema.Positionals.Count; i++)
            positionalValues[schema.Positionals[i]] = i < positionalsRaw.Count ? positionalsRaw[i] : null;
        var extra = positionalsRaw.Count > schema.Positionals.Count
            ? [.. positionalsRaw.Skip(schema.Positionals.Count)]
            : new List<string>();

        var result = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["flags"] = flagValues.ToDictionary(pair => pair.Key, pair => (object?)pair.Value, StringComparer.Ordinal),
            ["options"] = optionValues.ToDictionary(pair => pair.Key, pair => (object?)pair.Value, StringComparer.Ordinal),
            ["positionals"] = positionalValues.ToDictionary(pair => pair.Key, pair => (object?)pair.Value, StringComparer.Ordinal),
            ["args"] = positionalsRaw.Cast<object?>().ToList(),
            ["extra"] = extra.Cast<object?>().ToList()
        };

        foreach (var (name, value) in flagValues)
            if (!result.ContainsKey(name)) result[name] = value;
        foreach (var (name, value) in optionValues)
            if (!result.ContainsKey(name)) result[name] = value;
        foreach (var (name, value) in positionalValues)
            if (!result.ContainsKey(name)) result[name] = value;

        return result;
    }

    /// <summary>解析命令行参数（<see cref="Parse"/> 的别名）。</summary>
    public static Dictionary<string, object?> ParseArgs(
        object? args = null,
        object? flags = null,
        object? options = null,
        object? positionals = null) => Parse(args, flags, options, positionals);

    /// <summary>解析命令行参数（<see cref="Parse"/> 的别名）。</summary>
    public static Dictionary<string, object?> ParseArguments(
        object? args = null,
        object? flags = null,
        object? options = null,
        object? positionals = null) => Parse(args, flags, options, positionals);

    /// <summary>生成帮助文本。</summary>
    public static string Help(
        string programName = "program",
        string description = "",
        object? flags = null,
        object? options = null,
        object? positionals = null)
    {
        var schema = BuildSchema(ref flags, ref options, ref positionals);
        var lines = new List<string>();
        var positionalSummary = schema.Positionals.Count > 0
            ? " " + string.Join(" ", schema.Positionals.Select(static name => $"<{name}>"))
            : string.Empty;
        var usage = $"Usage: {programName} [options]{positionalSummary}";
        lines.Add(usage);
        if (!string.IsNullOrWhiteSpace(description))
        {
            lines.Add(string.Empty);
            lines.Add(description.Trim());
        }

        if (schema.Flags.Count > 0 || schema.Options.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("Options:");
            foreach (var flag in schema.Flags)
                lines.Add($"  {FormatSpec(flag)}");
            foreach (var option in schema.Options)
            {
                var line = $"  {FormatSpec(option)} <value>";
                if (option.HasDefault) line += $" (default: {option.DefaultValue})";
                lines.Add(line);
            }
        }

        if (schema.Positionals.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("Positionals:");
            foreach (var positional in schema.Positionals)
                lines.Add($"  {positional}");
        }

        return string.Join("\n", lines);
    }

    /// <summary>生成帮助文本（<see cref="Help"/> 的别名）。</summary>
    public static string FormatHelp(
        string programName = "program",
        string description = "",
        object? flags = null,
        object? options = null,
        object? positionals = null) => Help(programName, description, flags, options, positionals);

    /// <summary>生成帮助文本（<see cref="Help"/> 的别名）。</summary>
    public static string GenerateHelp(
        string programName = "program",
        string description = "",
        object? flags = null,
        object? options = null,
        object? positionals = null) => Help(programName, description, flags, options, positionals);

    private static void ConsumeLong(string name, string? inline, List<string> tokens, ref int index,
        Dictionary<string, string> flagKeys, Dictionary<string, string> optionKeys,
        Dictionary<string, bool> flagValues, Dictionary<string, string?> optionValues)
    {
        if (flagKeys.TryGetValue(name, out var flagName))
        {
            if (inline is not null)
                throw new ArgumentException($"标志 '--{name}' 不接受取值");
            flagValues[flagName] = true;
            return;
        }

        if (optionKeys.TryGetValue(name, out var optionName))
        {
            string value;
            if (inline is not null)
            {
                value = inline;
            }
            else if (index + 1 < tokens.Count)
            {
                index++;
                value = tokens[index];
            }
            else
            {
                throw new ArgumentException($"选项 '--{name}' 缺少取值");
            }

            optionValues[optionName] = value;
            return;
        }

        throw new ArgumentException($"未知选项: {name}");
    }

    private static bool IsNegativeNumber(string token) =>
        token.Length > 1 && token[1..].All(static ch => char.IsDigit(ch) || ch == '.');

    private static ParsedSchema BuildSchema(ref object? flags, ref object? options, ref object? positionals)
    {
        var schema = new ParsedSchema();
        if (flags is IDictionary schemaDictionary &&
            (schemaDictionary.Contains("flags") || schemaDictionary.Contains("options") ||
             schemaDictionary.Contains("positionals")))
        {
            flags = schemaDictionary["flags"];
            options = schemaDictionary.Contains("options") ? schemaDictionary["options"] : options;
            positionals = schemaDictionary.Contains("positionals") ? schemaDictionary["positionals"] : positionals;
        }

        foreach (var spec in ReadSpecs(flags, isOption: false))
            schema.Flags.Add(spec);
        foreach (var spec in ReadSpecs(options, isOption: true))
            schema.Options.Add(spec);
        foreach (var name in ToStringList(positionals))
        {
            if (!string.IsNullOrWhiteSpace(name)) schema.Positionals.Add(name.Trim());
        }

        return schema;
    }

    private static IEnumerable<ParameterSpec> ReadSpecs(object? value, bool isOption)
    {
        switch (value)
        {
            case null:
                return [];
            case IDictionary dictionary:
            {
                var specs = new List<ParameterSpec>();
                foreach (DictionaryEntry entry in dictionary)
                {
                    var name = Convert.ToString(entry.Key, CultureInfo.InvariantCulture)?.Trim();
                    if (string.IsNullOrEmpty(name)) continue;
                    var aliases = new List<string>();
                    string? defaultValue = null;
                    var hasDefault = false;
                    if (entry.Value is string text && !string.IsNullOrWhiteSpace(text))
                    {
                        var equals = text.IndexOf('=');
                        var aliasPart = equals >= 0 ? text[..equals] : text;
                        foreach (var alias in aliasPart.Split(['|', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                            aliases.Add(alias);
                        if (equals >= 0)
                        {
                            hasDefault = true;
                            defaultValue = text[(equals + 1)..];
                        }
                    }

                    specs.Add(new ParameterSpec(name, [.. aliases], hasDefault, defaultValue));
                }

                return specs;
            }
            default:
                return ToStringList(value).Where(static spec => !string.IsNullOrWhiteSpace(spec))
                    .Select(spec => ParseSpec(spec, isOption)) is var parsed ? [.. parsed] : [];
        }
    }

    private static ParameterSpec ParseSpec(string spec, bool isOption)
    {
        string? defaultValue = null;
        var hasDefault = false;
        var equalsIndex = spec.IndexOf('=');
        var head = spec;
        if (equalsIndex >= 0)
        {
            head = spec[..equalsIndex];
            defaultValue = spec[(equalsIndex + 1)..];
            hasDefault = true;
        }

        var parts = head.Split('|', StringSplitOptions.TrimEntries);
        var name = parts[0].TrimStart('-');
        if (string.IsNullOrEmpty(name))
            throw new ArgumentException($"无效的{(isOption ? "选项" : "标志")}规格: '{spec}'");
        var aliases = parts.Skip(1)
            .Select(static alias => alias.Trim().TrimStart('-'))
            .Where(static alias => alias.Length > 0)
            .ToArray();
        return new ParameterSpec(name, aliases, hasDefault && isOption, hasDefault ? defaultValue : null);
    }

    private static string FormatSpec(ParameterSpec spec)
    {
        var shortAlias = spec.Aliases.FirstOrDefault(static alias => alias.Length == 1);
        var otherAliases = spec.Aliases.Where(alias => alias != shortAlias)
            .Select(static alias => $"--{alias}").ToList();
        if (shortAlias is not null)
            return $"-{shortAlias}, --{spec.Name}" + (otherAliases.Count > 0 ? ", " + string.Join(", ", otherAliases) : string.Empty);
        return $"--{spec.Name}" + (otherAliases.Count > 0 ? ", " + string.Join(", ", otherAliases) : string.Empty);
    }

    private static List<string> ToStringList(object? value)
    {
        var result = new List<string>();
        CollectStrings(value, result);
        return result;
    }

    private static void CollectStrings(object? value, List<string> result)
    {
        switch (value)
        {
            case null:
                return;
            case string text:
                result.Add(text);
                return;
            case IEnumerable enumerable:
                foreach (var item in enumerable) CollectStrings(item, result);
                return;
            default:
                result.Add(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
                return;
        }
    }
}
