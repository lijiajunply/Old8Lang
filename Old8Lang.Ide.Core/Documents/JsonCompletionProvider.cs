using System.Text.Json;

namespace Old8Lang.Ide.Core.Documents;

public sealed record JsonCompletionCandidate(
    string Label,
    string InsertText,
    string Detail,
    bool IsProperty);

/// <summary>
/// 项目配置 JSON 的按层字段补全与通用 JSON 的结构提示。
/// 只根据 <c>o8package.json</c> 已知结构给出字段；其它 JSON 不猜业务字段，仅提示结构符号与布尔/空值。
/// </summary>
public static class JsonCompletionProvider
{
    public static IReadOnlyList<JsonCompletionCandidate> GetCandidates(string text, int offset, bool isProjectConfig)
    {
        var index = JsonSourceIndex.Parse(text);
        var enclosingPath = index.GetEnclosingObjectPath(offset);
        var existing = index.PropertyNamesAt(enclosingPath);

        var candidates = new List<JsonCompletionCandidate>();
        var prev = PreviousNonWhitespace(text, offset);
        var inValuePosition = prev == ':';
        var inPropertyPosition = prev is '{' or ',' or null;

        if (isProjectConfig && inPropertyPosition)
        {
            foreach (var field in GetFields(enclosingPath))
            {
                if (existing.Contains(field.Name)) continue;
                candidates.Add(new JsonCompletionCandidate(
                    field.Name,
                    $"\"{field.Name}\": ",
                    $"{field.Type} · {field.Description}",
                    IsProperty: true));
            }
        }

        if (inValuePosition || inPropertyPosition)
        {
            var valuePath = inValuePosition
                ? PendingKeyPath(text, offset, enclosingPath)
                : enclosingPath;
            foreach (var literal in GetValueLiterals(valuePath, inValuePosition))
            {
                candidates.Add(new JsonCompletionCandidate(literal.Label, literal.InsertText, literal.Detail, IsProperty: false));
            }
        }

        return candidates;
    }

    public static IReadOnlyList<(string Name, string Type, string Description)> GetFields(string objectPath)
    {
        if (objectPath.Length == 0)
        {
            return
            [
                ("projectName", "string", "项目名称"),
                ("version", "string", "项目版本"),
                ("description", "string", "项目描述"),
                ("author", "string", "作者"),
                ("license", "string", "许可证"),
                ("projectUrl", "string", "项目主页"),
                ("tags", "string[]", "包标签"),
                ("registry", "string", "远程包仓库地址"),
                ("main", "string", "入口源码文件"),
                ("scripts", "object", "命名脚本命令表"),
                ("references", "object[]", "包依赖列表"),
                ("sources", "object[]", "包源列表"),
                ("framework", "string", "目标框架"),
                ("old8lang", "object", "运行时与插件配置")
            ];
        }

        if (objectPath == "old8lang")
        {
            return
            [
                ("version", "string", "要求的 Old8Lang 版本"),
                ("runtime", "string", "解释器/虚拟机/IL 运行时"),
                ("environments", "object", "按环境覆盖的配置"),
                ("plugins", "object[]", "DSL 插件清单")
            ];
        }

        if (objectPath.StartsWith("old8lang.environments.", StringComparison.Ordinal) &&
            objectPath.Count(c => c == '.') == 2)
        {
            return
            [
                ("env", "object", "环境变量键值"),
                ("runtime", "string", "环境运行时覆盖"),
                ("debug", "boolean", "调试开关"),
                ("logLevel", "string", "日志级别"),
                ("dependencies", "object", "环境依赖"),
                ("scripts", "object", "环境脚本（当前 CLI 不合并执行）")
            ];
        }

        if (IsArrayItemPath(objectPath, "references"))
        {
            return
            [
                ("packageId", "string", "包标识"),
                ("version", "string", "版本范围"),
                ("isDevDependency", "boolean", "是否开发依赖")
            ];
        }

        if (IsArrayItemPath(objectPath, "sources"))
        {
            return
            [
                ("name", "string", "源名称"),
                ("source", "string", "源地址"),
                ("isEnabled", "boolean", "是否启用")
            ];
        }

        if (IsArrayItemPath(objectPath, "old8lang.plugins"))
        {
            return
            [
                ("packageId", "string", "提供插件的包标识"),
                ("entryAssembly", "string", "包内入口程序集文件"),
                ("entryType", "string", "插件工厂类型全名")
            ];
        }

        // scripts / env / dependencies 等自由键值对象不猜键名
        return [];
    }

    /// <summary>
    /// 光标位于一个已打开（可能由编辑器自动闭合）的字符串值内部时，只给出字符串枚举候选。
    /// </summary>
    public static IReadOnlyList<JsonCompletionCandidate> GetStringValueCandidates(
        string text, int openingQuoteOffset, bool isProjectConfig)
    {
        if (!isProjectConfig)
        {
            return [];
        }

        var index = JsonSourceIndex.Parse(text);
        var enclosingPath = index.GetEnclosingObjectPath(openingQuoteOffset);
        var valuePath = PendingKeyPath(text, openingQuoteOffset, enclosingPath);
        return GetValueLiterals(valuePath, inValuePosition: true)
            .Where(c => c.InsertText.StartsWith('"') && c.InsertText != "\"\"")
            .DistinctBy(c => c.InsertText, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// 光标位于已打开字符串内部时，返回接受“整段替换字符串”的候选后需要吞掉的字符数（含闭合引号）。
    /// 找不到本行内未转义的闭合引号时返回 0。
    /// </summary>
    public static int GetTrailingStringRemovalLength(string text, int contentOffset)
    {
        var start = Math.Max(0, contentOffset);
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                return 0;
            }

            if (text[i] == '"' && (i == 0 || text[i - 1] != '\\'))
            {
                return i - start + 1;
            }
        }

        return 0;
    }

    private static IReadOnlyList<JsonCompletionCandidate> GetValueLiterals(string objectPath, bool inValuePosition)
    {
        var result = new List<JsonCompletionCandidate>();
        if (!inValuePosition)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AddCandidate(string label, string insertText, string detail)
        {
            if (seen.Add(insertText))
            {
                result.Add(new JsonCompletionCandidate(label, insertText, detail, IsProperty: false));
            }
        }

        void AddStrings(params string[] values)
        {
            foreach (var v in values)
            {
                AddCandidate(v, JsonSerializer.Serialize(v), "可选值");
            }
        }

        void AddBools()
        {
            AddCandidate("true", "true", "布尔值");
            AddCandidate("false", "false", "布尔值");
        }

        if (objectPath.EndsWith(".runtime", StringComparison.Ordinal) || objectPath == "old8lang.runtime")
        {
            AddStrings("interpreter", "vm", "il");
        }
        else if (objectPath.EndsWith(".logLevel", StringComparison.Ordinal))
        {
            AddStrings("debug", "info", "warning", "error");
        }
        else if (objectPath.EndsWith(".isDevDependency", StringComparison.Ordinal) ||
                 objectPath.EndsWith(".isEnabled", StringComparison.Ordinal) ||
                 objectPath.EndsWith(".debug", StringComparison.Ordinal))
        {
            AddBools();
        }
        else if (objectPath == "license")
        {
            AddStrings("MIT");
        }
        else if (objectPath == "old8lang.version")
        {
            AddStrings("^1.0.0");
        }

        AddBools();
        AddCandidate("null", "null", "空值");
        AddCandidate("{}", "{}", "对象");
        AddCandidate("[]", "[]", "数组");
        AddCandidate("\"\"", "\"\"", "空字符串");
        return result;
    }

    private static bool IsArrayItemPath(string objectPath, string arrayPath)
        => objectPath.StartsWith(arrayPath + "[", StringComparison.Ordinal) &&
           objectPath.EndsWith("]", StringComparison.Ordinal) &&
           objectPath.Count(c => c == '.') == arrayPath.Count(c => c == '.');

    private static string PendingKeyPath(string text, int offset, string enclosingPath)
    {
        var i = Math.Clamp(offset, 0, text.Length) - 1;
        while (i >= 0 && char.IsWhiteSpace(text[i]))
        {
            i--;
        }

        if (i < 0 || text[i] != ':')
        {
            return enclosingPath;
        }

        i--;
        while (i >= 0 && char.IsWhiteSpace(text[i]))
        {
            i--;
        }

        if (i < 0 || text[i] != '"')
        {
            return enclosingPath;
        }

        var keyEnd = i;
        i--;
        while (i >= 0 && text[i] != '"')
        {
            i--;
        }

        if (i < 0)
        {
            return enclosingPath;
        }

        return CombinePath(enclosingPath, text[(i + 1)..keyEnd]);
    }

    private static string CombinePath(string parentPath, string key)
        => parentPath.Length == 0 ? key : $"{parentPath}.{key}";

    private static char? PreviousNonWhitespace(string text, int offset)
    {
        for (var i = Math.Clamp(offset, 0, text.Length) - 1; i >= 0; i--)
        {
            if (!char.IsWhiteSpace(text[i]))
            {
                return text[i];
            }
        }

        return null;
    }
}
