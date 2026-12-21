using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Documents;

namespace Old8Lang.Ide.ViewModels;

/// <summary>Partial implementation split from ProjectFormViewModel.</summary>
public partial class ProjectFormViewModel
{

    public void RemoveEnvironmentVariable(ProjectEnvVariableRow row)
    {
        if (_suppress || !IsWritable) return;
        var removed = ApplyEdit(editor => editor.TryRemoveProperty(
            ["old8lang", "environments", row.EnvironmentName, "env"], row.OriginalKey, out var updated, out var error)
            ? (true, updated, null)
            : (false, editor.Text, error));

        if (removed)
        {
            EnvironmentVariables.Remove(row);
        }
    }

    [RelayCommand]
    private void AddScript()
    {
        var name = NewScriptName.Trim();
        var command = NewScriptCommand;
        if (name.Length == 0)
        {
            StatusMessage = "请先填写脚本名称。";
            return;
        }

        if (Scripts.Any(s => string.Equals(s.Name, name, StringComparison.Ordinal) && !s.IsEnvironment))
        {
            StatusMessage = $"脚本名 “{name}” 已存在。";
            return;
        }

        // scripts 对象不存在时由 SetOrAddString 先补齐父级，避免直接向根加键失败。
        if (!ApplyEdit(editor => SetOrAddString(editor, ["scripts", name], command)))
        {
            return;
        }

        NewScriptName = "";
        NewScriptCommand = "";
        ReloadFromText();
        StatusMessage = $"已添加脚本 “{name}”。";
    }

    [RelayCommand]
    private void AddEnvironmentVariable()
    {
        if (SelectedEnvironment is null)
        {
            StatusMessage = "请先选择或新增一个环境。";
            return;
        }

        var key = NewEnvKey.Trim();
        if (key.Length == 0 || key.Contains('=', StringComparison.Ordinal))
        {
            StatusMessage = "变量名不能为空且不能包含等号。";
            return;
        }

        if (EnvironmentVariables.Any(v => v.Key == key))
        {
            StatusMessage = $"变量 “{key}” 已存在。";
            return;
        }

        if (!ApplyEdit(editor => SetOrAddString(
                editor,
                ["old8lang", "environments", SelectedEnvironment, "env", key],
                NewEnvValue)))
        {
            return;
        }

        NewEnvKey = "";
        NewEnvValue = "";
        ReloadFromText();
        StatusMessage = $"已添加环境变量 “{key}”。";
    }

    [RelayCommand]
    private void AddEnvironment()
    {
        var name = NewEnvironmentName.Trim();
        if (name.Length == 0)
        {
            StatusMessage = "请先填写环境名称。";
            return;
        }

        if (Environments.Contains(name))
        {
            StatusMessage = $"环境 “{name}” 已存在。";
            return;
        }

        var text = _tab.Document.Text;
        var error = "";
        if (!EnsureObject(ref text, ["old8lang"]) ||
            !EnsureObject(ref text, ["old8lang", "environments"]) ||
            !ProjectJsonTextEditor.TryCreate(text, out var editor, out error) ||
            !editor.TryAddProperty(["old8lang", "environments"], name, "{}", out text, out error))
        {
            StatusMessage = $"新增环境失败：{error}";
            return;
        }

        ReplaceDocument(text);
        NewEnvironmentName = "";
        ReloadFromText();
        SelectedEnvironment = name;
        StatusMessage = $"已新增环境 “{name}”。";
    }

    [RelayCommand]
    private void AddDependency()
    {
        var packageId = NewPackageId.Trim();
        if (packageId.Length == 0)
        {
            StatusMessage = "请先填写包标识。";
            return;
        }

        var raw = JsonSerializer.Serialize(new
        {
            packageId,
            version = NewPackageVersion.Trim(),
            isDevDependency = NewPackageIsDev
        });

        if (!ApplyEdit(editor =>
            {
                var references = JsonSourceIndex.Parse(editor.Text).FindBySegments("references");
                if (references is null)
                {
                    return editor.TryAddProperty([], "references", $"[{raw}]", out var added, out var error)
                        ? (true, added, null)
                        : (false, editor.Text, error);
                }

                if (references.Kind != JsonValueKind.Array)
                {
                    return (false, editor.Text, "references 不是数组，表单已暂停写入");
                }

                return editor.TryAddArrayItem("references", raw, out var updated, out var addError)
                    ? (true, updated, null)
                    : (false, editor.Text, addError);
            }))
        {
            return;
        }

        NewPackageId = "";
        NewPackageVersion = "";
        NewPackageIsDev = false;
        ReloadFromText();
    }

    public void UpdateDependencyVersion(DependencyFormRow row, string version)
    {
        if (_suppress || !IsWritable) return;
        ApplyEdit(editor => editor.TrySetString(["references", row.Index.ToString(), "version"], version, out var updated, out var error)
            ? (true, updated, null)
            : (false, editor.Text, error));
    }

    public void UpdateDependencyDev(DependencyFormRow row, bool isDev)
    {
        if (_suppress || !IsWritable) return;
        ApplyEdit(editor => editor.TrySetRaw(
                ["references", row.Index.ToString(), "isDevDependency"],
                isDev ? "true" : "false",
                out var updated,
                out var error)
            ? (true, updated, null)
            : (false, editor.Text, error));
    }

    public void RemoveDependency(DependencyFormRow row)
    {
        if (_suppress || !IsWritable) return;
        ApplyEdit(editor => editor.TryRemoveArrayItem("references", row.Index, out var updated, out var error)
            ? (true, updated, null)
            : (false, editor.Text, error));
        ReloadFromText();
    }

    [RelayCommand]
    private void RefreshDiff()
    {
        var disk = File.Exists(_tab.FilePath) ? File.ReadAllText(_tab.FilePath) : "";
        var maskedDisk = SensitiveValueMasker.MaskJsonEnvironmentValues(disk);
        var maskedBuffer = SensitiveValueMasker.MaskJsonEnvironmentValues(_tab.Document.Text);
        DiffPreview = SimpleLineDiff.Build(maskedDisk, maskedBuffer);
        ShowDiff = true;
    }

    [RelayCommand]
    private void OpenEnvironmentFile()
    {
        if (SelectedEnvironment is null || SelectedEnvironment.Length == 0)
        {
            StatusMessage = "请先选择环境。";
            return;
        }

        var root = Path.GetDirectoryName(_tab.FilePath) ?? "";
        var path = Path.Combine(root, $".old8env.{SelectedEnvironment}");
        if (!File.Exists(path))
        {
            StatusMessage = $"未找到 {Path.GetFileName(path)}；各环境文件需单独创建与保存。";
            return;
        }

        OpenFileRequested?.Invoke(path);
    }

    private void UpdateMainEntryWarning()
    {
        if (Main.Length == 0)
        {
            MainEntryWarning = "未配置 main 入口：“运行项目入口”目标不可用。";
            return;
        }

        var fullPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(_tab.FilePath) ?? "", Main));
        MainEntryWarning = File.Exists(fullPath)
            ? ""
            : $"main 入口不存在：{Main}；“运行项目入口”目标不可用。";
    }

    private static string[] ScriptPath(ProjectScriptFormRow row)
        => row.IsEnvironment && row.EnvironmentName is not null
            ? ["old8lang", "environments", row.EnvironmentName, "scripts"]
            : ["scripts"];

    private void ApplyString(string[] segments, string value)
    {
        if (_suppress || !IsWritable) return;
        ApplyEdit(editor => SetOrAddString(editor, segments, value));
    }

    private void ApplyOptionalString(string[] segments, string value)
    {
        if (string.IsNullOrEmpty(value) && !NodeExists(segments)) return;
        ApplyString(segments, value);
    }

    private void ApplyOptionalRaw(string[] segments, string raw)
    {
        if (_suppress || !IsWritable) return;
        ApplyEdit(editor => SetOrAddRaw(editor, segments, raw));
    }

    private bool NodeExists(string[] segments)
        => JsonSourceIndex.Parse(_tab.Document.Text).FindBySegments(segments) is not null;

    private bool ApplyEdit(Func<ProjectJsonTextEditor, (bool Ok, string Updated, string? Error)> mutate)
    {
        if (_suppress || !IsWritable) return false;
        if (!ProjectJsonTextEditor.TryCreate(_tab.Document.Text, out var editor, out var createError))
        {
            StatusMessage = $"表单写入暂停：{createError}";
            return false;
        }

        var result = mutate(editor);
        if (!result.Ok)
        {
            StatusMessage = result.Error ?? "表单写入失败。";
            return false;
        }

        if (!string.Equals(result.Updated, editor.Text, StringComparison.Ordinal))
        {
            ReplaceDocument(result.Updated);
        }

        return true;
    }

    private void ReplaceDocument(string text)
    {
        _suppress = true;
        try
        {
            _tab.Document.Text = text;
            _tab.IsDirty = true;
            _tab.LocalStatusMessage = "表单修改已写入缓冲区，保存后生效。";
        }
        finally
        {
            _suppress = false;
        }
    }

    private static (bool Ok, string Updated, string? Error) SetOrAddString(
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

    private static (bool Ok, string Updated, string? Error) SetOrAddRaw(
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

    private static bool EnsureObject(ref string text, string[] segments)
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

    private static string ReadString(JsonSourceIndex index, params string[] segments)
        => index.FindBySegments(segments) is { Kind: JsonValueKind.String } node
            ? node.StringValue ?? ""
            : "";

    public void RunScriptFromRow(ProjectScriptFormRow row)
    {
        foreach (var entry in ProjectScriptIndex.Parse(_tab.Document.Text))
        {
            if (string.Equals(entry.Name, row.OriginalName, StringComparison.Ordinal) &&
                entry.IsEnvironmentScript == row.IsEnvironment &&
                string.Equals(entry.EnvironmentName, row.EnvironmentName, StringComparison.Ordinal))
            {
                RunScriptRequested?.Invoke(entry);
                return;
            }
        }

        StatusMessage = "脚本已失效，请先保存或刷新配置。";
    }
}
