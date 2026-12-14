using System.Text.Json;

namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// 项目脚本入口（仅顶层 <c>scripts</c> 与各环境的 <c>old8lang.environments.&lt;env&gt;.scripts</c>）。
/// </summary>
public sealed record ProjectScriptEntry(
    string Name,
    string Command,
    bool IsEnvironmentScript,
    string? EnvironmentName,
    int KeyLine,
    int KeyColumn,
    int ValueLine,
    int ValueColumn)
{
    public string DisplayLabel => IsEnvironmentScript
        ? $"{Name}  [{EnvironmentName}]"
        : Name;

    /// <summary>悬浮预览用的脱敏命令：只遮盖疑似密钥/令牌的赋值，不改变真实命令。</summary>
    public string MaskedCommand => SensitiveValueMasker.MaskCommand(Command);
}

public static class ProjectScriptIndex
{
    /// <summary>
    /// 脚本命令是否显式使用 <c>--env</c>（含 <c>--env=...</c> 形式）。
    /// 系统环境变量优先级最高，IDE 再注入会覆盖 CLI 读取的环境文件。
    /// </summary>
    public static bool CommandDeclaresEnvFile(string command)
    {
        foreach (var token in command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Equals("--env", StringComparison.Ordinal) ||
                token.StartsWith("--env=", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 解析项目配置文本中的脚本入口。仅识别顶层 <c>scripts</c>（及其环境级脚本），
    /// 绝不把嵌套同名键当作入口；JSON 无效时返回空列表。
    /// </summary>
    public static IReadOnlyList<ProjectScriptEntry> Parse(string jsonText, bool includeEnvironmentScripts = true)
    {
        var index = JsonSourceIndex.Parse(jsonText);
        if (!index.IsValid || index.Root is not { Kind: JsonValueKind.Object })
        {
            return [];
        }

        var results = new List<ProjectScriptEntry>();
        AddScripts(jsonText, index, "scripts", isEnvironmentScript: false, environmentName: null, results);

        if (includeEnvironmentScripts &&
            index.Find("old8lang.environments") is { Kind: JsonValueKind.Object } environments)
        {
            foreach (var env in environments.Children)
            {
                if (env.Key is null)
                {
                    continue;
                }

                AddScripts(jsonText, index, JsonSourceIndex.CombinePath(env.Path, "scripts"),
                    isEnvironmentScript: true, environmentName: env.Key, results);
            }
        }

        return results;
    }

    private static void AddScripts(
        string jsonText,
        JsonSourceIndex index,
        string scriptsPath,
        bool isEnvironmentScript,
        string? environmentName,
        List<ProjectScriptEntry> results)
    {
        if (index.Find(scriptsPath) is not { Kind: JsonValueKind.Object } scripts)
        {
            return;
        }

        foreach (var item in scripts.Children)
        {
            if (item.Key is null)
            {
                continue;
            }

            var command = item.Kind switch
            {
                JsonValueKind.String => item.StringValue ?? "",
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => "null",
                _ => ""
            };

            // 只有可执行命令（字符串）才作为入口展示；对象/数组等结构值不当作脚本命令
            if (item.Kind != JsonValueKind.String)
            {
                continue;
            }

            var keyLine = JsonSourceIndex.LineFromOffset(jsonText, item.KeyStart);
            var keyColumn = JsonSourceIndex.ColumnFromOffset(jsonText, item.KeyStart);
            var valueLine = JsonSourceIndex.LineFromOffset(jsonText, item.ValueStart);
            var valueColumn = JsonSourceIndex.ColumnFromOffset(jsonText, item.ValueStart);

            results.Add(new ProjectScriptEntry(
                item.Key,
                command,
                isEnvironmentScript,
                environmentName,
                keyLine + 1,
                keyColumn + 1,
                valueLine + 1,
                valueColumn + 1));
        }
    }
}
