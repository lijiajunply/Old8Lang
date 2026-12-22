using System.Text.Json;
using Old8Lang.Ide.Core.Documents;

namespace Old8Lang.Ide.ViewModels;

/// <summary>o8package.json 表单的局部 JSON 文本编辑辅助（字符串/原始值/对象补建与字段读取）。</summary>
internal static class ProjectJsonEditHelpers
{
    internal static string[] ScriptPath(ProjectScriptFormRow row)
        => row.IsEnvironment && row.EnvironmentName is not null
            ? ["old8lang", "environments", row.EnvironmentName, "scripts"]
            : ["scripts"];

    internal static (bool Ok, string Updated, string? Error) SetOrAddString(
        ProjectJsonTextEditor editor, string[] segments, string value)
    {
        var index = JsonSourceIndex.Parse(editor.Text);
        var node = index.FindBySegments(segments);
        if (node is not null)
        {
            if (node.Kind != JsonValueKind.String)
            {
                return (false, editor.Text, $"属性 {string.Join('.', segments)} 不是字符串");
            }

            return editor.TrySetString(segments, value, out var updated, out var error)
                ? (true, updated, null)
                : (false, editor.Text, error);
        }

        var text = editor.Text;
        var parent = segments[..^1];
        if (parent.Length > 0 && !EnsureObject(ref text, parent))
        {
            return (false, editor.Text, $"父级对象 {string.Join('.', parent)} 不存在或类型错误");
        }

        if (!ProjectJsonTextEditor.TryCreate(text, out var second, out var createError))
        {
            return (false, editor.Text, createError);
        }

        return second.TryAddProperty(parent, segments[^1], JsonSerializer.Serialize(value), out var added, out var addError)
            ? (true, added, null)
            : (false, editor.Text, addError);
    }

    internal static (bool Ok, string Updated, string? Error) SetOrAddRaw(
        ProjectJsonTextEditor editor, string[] segments, string raw)
    {
        var index = JsonSourceIndex.Parse(editor.Text);
        if (index.FindBySegments(segments) is not null)
        {
            return editor.TrySetRaw(segments, raw, out var updated, out var error)
                ? (true, updated, null)
                : (false, editor.Text, error);
        }

        var text = editor.Text;
        var parent = segments[..^1];
        if (parent.Length > 0 && !EnsureObject(ref text, parent))
        {
            return (false, editor.Text, $"父级对象 {string.Join('.', parent)} 不存在或类型错误");
        }

        if (!ProjectJsonTextEditor.TryCreate(text, out var second, out var createError))
        {
            return (false, editor.Text, createError);
        }

        return second.TryAddProperty(parent, segments[^1], raw, out var added, out var addError)
            ? (true, added, null)
            : (false, editor.Text, addError);
    }

    internal static bool EnsureObject(ref string text, string[] segments)
    {
        var index = JsonSourceIndex.Parse(text);
        var node = index.FindBySegments(segments);
        if (node is not null)
        {
            return node.Kind == JsonValueKind.Object;
        }

        var parent = segments[..^1];
        if (parent.Length > 0 && !EnsureObject(ref text, parent))
        {
            return false;
        }

        if (!ProjectJsonTextEditor.TryCreate(text, out var editor, out _))
        {
            return false;
        }

        if (!editor.TryAddProperty(parent, segments[^1], "{}", out var updated, out _))
        {
            return false;
        }

        text = updated;
        return true;
    }

    internal static string ReadString(JsonSourceIndex index, params string[] segments)
        => index.FindBySegments(segments) is { Kind: JsonValueKind.String } node
            ? node.StringValue ?? ""
            : "";
}
