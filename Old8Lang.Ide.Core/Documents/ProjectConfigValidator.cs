using System.Text.Json;

namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// 保存前的 <c>o8package.json</c> 结构校验：JSON 语法、重复键与已知字段类型。
/// 只拒绝会破坏 IDE 表单/运行入口解析的结构错误，不限制未知扩展字段；
/// 可选字段允许显式 null，必需字段（projectName/version）与结构性容器仍要求正确类型。
/// </summary>
public static class ProjectConfigValidator
{
    private static readonly string[][] RequiredStringFields =
    [
        ["projectName"], ["version"]
    ];

    private static readonly string[][] OptionalStringFields =
    [
        ["description"], ["author"], ["license"], ["projectUrl"], ["main"],
        ["framework"], ["registry"],
        ["old8lang", "version"], ["old8lang", "runtime"]
    ];

    public static bool TryValidate(string text, out string? error)
    {
        error = null;
        var index = JsonSourceIndex.Parse(text);
        if (!index.IsValid || index.Root is null)
        {
            error = $"JSON 无效：{index.ErrorMessage ?? "无法解析"}";
            return false;
        }

        if (index.DuplicateKeys.Count > 0)
        {
            var duplicate = index.DuplicateKeys[0];
            var line = JsonSourceIndex.LineFromOffset(text, duplicate.SecondKeyStart) + 1;
            error = $"重复的键 “{duplicate.Key}”（第 {line} 行），请先合并重复项";
            return false;
        }

        if (index.Root.Kind != JsonValueKind.Object)
        {
            error = "项目配置根节点必须是 JSON 对象";
            return false;
        }

        foreach (var segments in RequiredStringFields)
        {
            if (!CheckKind(index, text, segments, JsonValueKind.String, "字符串", ref error))
            {
                return false;
            }
        }

        foreach (var segments in OptionalStringFields)
        {
            if (!CheckKind(index, text, segments, JsonValueKind.String, "字符串", ref error, allowNull: true))
            {
                return false;
            }
        }

        if (!CheckKind(index, text, ["tags"], JsonValueKind.Array, "数组", ref error) ||
            !CheckKind(index, text, ["scripts"], JsonValueKind.Object, "对象", ref error) ||
            !CheckKind(index, text, ["references"], JsonValueKind.Array, "数组", ref error) ||
            !CheckKind(index, text, ["sources"], JsonValueKind.Array, "数组", ref error) ||
            !CheckKind(index, text, ["old8lang"], JsonValueKind.Object, "对象", ref error) ||
            !CheckKind(index, text, ["old8lang", "environments"], JsonValueKind.Object, "对象", ref error) ||
            !CheckKind(index, text, ["old8lang", "plugins"], JsonValueKind.Array, "数组", ref error))
        {
            return false;
        }

        if (!CheckStringMap(index, text, ["scripts"], ref error) ||
            !CheckObjectArray(index, text, ["references"], ["packageId", "version"], ["isDevDependency"], ref error) ||
            !CheckObjectArray(index, text, ["sources"], ["name", "source"], ["isEnabled"], ref error) ||
            !CheckObjectArray(index, text,
                ["old8lang", "plugins"],
                ["packageId", "entryAssembly", "entryType"], [], ref error))
        {
            return false;
        }

        var environments = index.FindBySegments("old8lang", "environments");
        if (environments is { Kind: JsonValueKind.Object })
        {
            foreach (var environment in environments.Children)
            {
                if (environment.Key is null)
                {
                    continue;
                }

                if (environment.Kind != JsonValueKind.Object)
                {
                    error = $"old8lang.environments.{environment.Key} 应为对象";
                    return false;
                }

                var prefix = new[] { "old8lang", "environments", environment.Key };
                if (!CheckKind(index, text, [.. prefix, "runtime"], JsonValueKind.String, "字符串", ref error, allowNull: true) ||
                    !CheckKind(index, text, [.. prefix, "logLevel"], JsonValueKind.String, "字符串", ref error, allowNull: true) ||
                    !CheckKind(index, text, [.. prefix, "debug"], JsonValueKind.True, "布尔值", ref error, allowFalse: true) ||
                    !CheckKind(index, text, [.. prefix, "env"], JsonValueKind.Object, "对象", ref error) ||
                    !CheckKind(index, text, [.. prefix, "dependencies"], JsonValueKind.Object, "对象", ref error, allowNull: true) ||
                    !CheckKind(index, text, [.. prefix, "scripts"], JsonValueKind.Object, "对象", ref error, allowNull: true))
                {
                    return false;
                }

                if (!CheckStringMap(index, text, [.. prefix, "env"], ref error) ||
                    !CheckStringMap(index, text, [.. prefix, "scripts"], ref error))
                {
                    return false;
                }
            }
        }

        error = null;
        return true;
    }

    private static bool CheckKind(
        JsonSourceIndex index,
        string text,
        string[] segments,
        JsonValueKind expected,
        string expectedLabel,
        ref string? error,
        bool allowFalse = false,
        bool allowNull = false)
    {
        var node = index.FindBySegments(segments);
        if (node is null)
        {
            return true;
        }

        if (node.Kind == expected ||
            (allowFalse && node.Kind == JsonValueKind.False) ||
            (allowNull && node.Kind == JsonValueKind.Null))
        {
            return true;
        }

        error = $"{Label(segments)} 应为{expectedLabel}（第 {LineOf(text, node)} 行）";
        return false;
    }

    private static bool CheckStringMap(
        JsonSourceIndex index, string text, string[] segments, ref string? error)
    {
        var node = index.FindBySegments(segments);
        if (node is not { Kind: JsonValueKind.Object })
        {
            return true;
        }

        foreach (var child in node.Children)
        {
            if (child.Key is not null && child.Kind != JsonValueKind.String)
            {
                error = $"{Label([.. segments, child.Key])} 应为字符串（第 {LineOf(text, child)} 行）";
                return false;
            }
        }

        return true;
    }

    private static bool CheckObjectArray(
        JsonSourceIndex index,
        string text,
        string[] segments,
        string[] stringFields,
        string[] boolFields,
        ref string? error)
    {
        var node = index.FindBySegments(segments);
        if (node is not { Kind: JsonValueKind.Array })
        {
            return true;
        }

        for (var i = 0; i < node.Children.Count; i++)
        {
            var item = node.Children[i];
            if (item.Kind != JsonValueKind.Object)
            {
                error = $"{Label(segments)} 的第 {i + 1} 项应为对象（第 {LineOf(text, item)} 行）";
                return false;
            }

            foreach (var field in stringFields)
            {
                var fieldNode = item.Children.FirstOrDefault(c => c.Key == field);
                if (fieldNode is not null && fieldNode.Kind != JsonValueKind.String)
                {
                    error = $"{Label(segments)}[{i}].{field} 应为字符串（第 {LineOf(text, fieldNode)} 行）";
                    return false;
                }
            }

            foreach (var field in boolFields)
            {
                var fieldNode = item.Children.FirstOrDefault(c => c.Key == field);
                if (fieldNode is not null &&
                    fieldNode.Kind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    error = $"{Label(segments)}[{i}].{field} 应为布尔值（第 {LineOf(text, fieldNode)} 行）";
                    return false;
                }
            }
        }

        return true;
    }

    private static int LineOf(string text, JsonSourceIndex.Node node)
        => JsonSourceIndex.LineFromOffset(text, node.KeyStart >= 0 ? node.KeyStart : node.ValueStart) + 1;

    private static string Label(string[] segments) => string.Join('.', segments);
}
