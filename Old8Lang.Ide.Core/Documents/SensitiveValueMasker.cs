using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// 差异/悬停预览的脱敏：把项目配置里环境变量值、环境文件中的全部值替换为 <c>***</c>；
/// 只用于展示，绝不改写真实文档，也不把值写入日志或会话。
/// </summary>
public static class SensitiveValueMasker
{
    public const string Mask = "***";

    private static readonly Regex SecretAssignmentPattern = new(
        @"(?<prefix>(?:\b[A-Za-z0-9_]*(?:TOKEN|SECRET|PASSWORD|API_KEY|APIKEY|AUTH)[A-Za-z0-9_]*\s*=|--?[A-Za-z0-9-]*(?:token|password|secret|apikey|api-key|auth)[A-Za-z0-9-]*=))(?<value>\S+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// 命令行预览脱敏：遮盖 <c>TOKEN=...</c>、<c>--password=...</c> 这类疑似密钥的值。
    /// </summary>
    public static string MaskCommand(string command)
    {
        if (string.IsNullOrEmpty(command))
        {
            return command;
        }

        return SecretAssignmentPattern.Replace(command, m => m.Groups["prefix"].Value + Mask);
    }

    public static string MaskJsonEnvironmentValues(string jsonText)
    {
        var index = JsonSourceIndex.Parse(jsonText);
        if (index.Root is null)
        {
            return jsonText;
        }

        var targets = new List<JsonSourceIndex.Node>();
        var old8lang = index.Root.Children.FirstOrDefault(c => c.Key == "old8lang");
        var environments = old8lang?.Children.FirstOrDefault(c => c.Key == "environments");
        if (environments is { Kind: JsonValueKind.Object })
        {
            foreach (var env in environments.Children)
            {
                var envValues = env.Children.FirstOrDefault(c => c.Key == "env");
                if (envValues is { Kind: JsonValueKind.Object })
                {
                    targets.AddRange(envValues.Children);
                }
            }
        }

        if (targets.Count == 0)
        {
            return jsonText;
        }

        var sb = new StringBuilder(jsonText);
        foreach (var node in targets.OrderByDescending(n => n.ValueStart))
        {
            sb.Remove(node.ValueStart, node.ValueEnd - node.ValueStart)
                .Insert(node.ValueStart, $"\"{Mask}\"");
        }

        return sb.ToString();
    }

    public static string MaskEnvFileValues(string envText, bool isOld8EnvFormat)
    {
        var document = EnvDocument.Parse(envText, isOld8EnvFormat);
        if (document.Entries.Count == 0)
        {
            return envText;
        }

        var sb = new StringBuilder(envText);
        foreach (var entry in document.Entries.OrderByDescending(e => e.ValueStartOffset))
        {
            if (entry.ValueEndOffset <= entry.ValueStartOffset)
            {
                continue;
            }

            var replacement = entry.Quote is { } q ? $"{q}{Mask}{q}" : Mask;
            sb.Remove(entry.ValueStartOffset, entry.ValueEndOffset - entry.ValueStartOffset)
                .Insert(entry.ValueStartOffset, replacement);
        }

        return sb.ToString();
    }
}
