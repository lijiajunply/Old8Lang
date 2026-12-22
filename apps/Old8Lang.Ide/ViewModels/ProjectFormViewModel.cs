using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Documents;
using static Old8Lang.Ide.ViewModels.ProjectJsonEditHelpers;

namespace Old8Lang.Ide.ViewModels;

/// <summary>
/// o8package.json 表单：直接读写编辑器缓冲区，按 JSON 路径做局部文本编辑，
/// 无效 JSON 或重复键时暂停写入；不重新序列化整个配置，未知字段保持原样。
/// </summary>
public partial class ProjectFormViewModel : ViewModelBase
{
    private readonly DocumentTabViewModel _tab;
    private bool _suppress;

    public ProjectFormViewModel(DocumentTabViewModel tab)
    {
        _tab = tab;
        ReloadFromText();
    }

    public bool IsApplyingEdit => _suppress;

    internal bool Suppress
    {
        get => _suppress;
        set => _suppress = value;
    }

    internal string DocumentText => _tab.Document.Text;
    internal string DocumentFilePath => _tab.FilePath;

    public event Action<ProjectScriptEntry>? RunScriptRequested;

    public event Action<string>? OpenFileRequested;

    [ObservableProperty]
    public partial bool IsWritable { get; set; } = true;
    [ObservableProperty]
    public partial string ValidationMessage { get; set; } = "";
    [ObservableProperty]
    public partial string MainEntryWarning { get; set; } = "";

    [ObservableProperty]
    public partial string ProjectName { get; set; } = "";
    [ObservableProperty]
    public partial string Version { get; set; } = "";
    [ObservableProperty]
    public partial string Description { get; set; } = "";
    [ObservableProperty]
    public partial string Author { get; set; } = "";
    [ObservableProperty]
    public partial string License { get; set; } = "";
    [ObservableProperty]
    public partial string ProjectUrl { get; set; } = "";
    [ObservableProperty]
    public partial string Main { get; set; } = "";
    [ObservableProperty]
    public partial string Framework { get; set; } = "";
    [ObservableProperty]
    public partial string Registry { get; set; } = "";
    [ObservableProperty]
    public partial string Runtime { get; set; } = "interpreter";

    public IReadOnlyList<string> RuntimeOptions { get; } = ["interpreter", "vm", "il"];
    public IReadOnlyList<string> LogLevelOptions { get; } = ["debug", "info", "warning", "error"];

    public ObservableCollection<ProjectScriptFormRow> Scripts { get; } = [];
    public ObservableCollection<DependencyFormRow> Dependencies { get; } = [];
    public ObservableCollection<string> Environments { get; } = [];
    public ObservableCollection<ProjectEnvVariableRow> EnvironmentVariables { get; } = [];

    [ObservableProperty]
    public partial string? SelectedEnvironment { get; set; }
    [ObservableProperty]
    public partial string EnvRuntime { get; set; } = "";
    [ObservableProperty]
    public partial string EnvLogLevel { get; set; } = "";
    [ObservableProperty]
    public partial bool EnvDebug { get; set; }
    [ObservableProperty]
    public partial string NewScriptName { get; set; } = "";
    [ObservableProperty]
    public partial string NewScriptCommand { get; set; } = "";
    [ObservableProperty]
    public partial string NewEnvKey { get; set; } = "";
    [ObservableProperty]
    public partial string NewEnvValue { get; set; } = "";
    [ObservableProperty]
    public partial string NewEnvironmentName { get; set; } = "";
    [ObservableProperty]
    public partial string NewPackageId { get; set; } = "";
    [ObservableProperty]
    public partial string NewPackageVersion { get; set; } = "";
    [ObservableProperty]
    public partial bool NewPackageIsDev { get; set; }
    [ObservableProperty]
    public partial bool ShowDiff { get; set; }
    [ObservableProperty]
    public partial string DiffPreview { get; set; } = "";
    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "";

    partial void OnProjectNameChanged(string value) => ApplyString(["projectName"], value);
    partial void OnVersionChanged(string value) => ApplyString(["version"], value);
    partial void OnDescriptionChanged(string value) => ApplyString(["description"], value);
    partial void OnAuthorChanged(string value) => ApplyString(["author"], value);
    partial void OnLicenseChanged(string value) => ApplyString(["license"], value);
    partial void OnProjectUrlChanged(string value) => ApplyString(["projectUrl"], value);
    partial void OnMainChanged(string value) => ApplyString(["main"], value);
    partial void OnFrameworkChanged(string value) => ApplyString(["framework"], value);
    partial void OnRegistryChanged(string value) => ApplyString(["registry"], value);
    partial void OnRuntimeChanged(string value) => ApplyString(["old8lang", "runtime"], value);

    partial void OnEnvRuntimeChanged(string value)
    {
        if (!HasSelectedEnvironment) return;
        ApplyOptionalString(["old8lang", "environments", SelectedEnvironment!, "runtime"], value);
    }

    partial void OnEnvLogLevelChanged(string value)
    {
        if (!HasSelectedEnvironment) return;
        ApplyOptionalString(["old8lang", "environments", SelectedEnvironment!, "logLevel"], value);
    }

    partial void OnEnvDebugChanged(bool value)
    {
        if (!HasSelectedEnvironment) return;
        ApplyOptionalRaw(["old8lang", "environments", SelectedEnvironment!, "debug"], value ? "true" : "false");
    }

    partial void OnSelectedEnvironmentChanged(string? value)
    {
        OnPropertyChanged(nameof(HasSelectedEnvironment));
        if (_suppress || value is null) return;
        LoadEnvironmentSection(value);
    }

    /// <summary>选中了具体环境时才允许编辑环境级字段，避免写入空路径。</summary>
    public bool HasSelectedEnvironment => !string.IsNullOrEmpty(SelectedEnvironment);

    /// <summary>把表单里已揭示的环境变量值重新遮罩（切换标签、窗口失焦、保存时调用）。</summary>
    public void MaskAllRevealed()
    {
        foreach (var variable in EnvironmentVariables)
        {
            variable.IsRevealed = false;
        }
    }

    public void UpdateScriptCommand(ProjectScriptFormRow row, string command)
    {
        if (_suppress || !IsWritable) return;
        ApplyEdit(editor =>
        {
            var segments = ScriptPath(row).Append(row.OriginalName).ToArray();
            return SetOrAddString(editor, segments, command);
        });
    }

    public void RenameScript(ProjectScriptFormRow row, string newName)
    {
        if (_suppress || !IsWritable) return;
        newName = newName.Trim();
        if (newName.Length == 0)
        {
            StatusMessage = "脚本名不能为空，已保留原名。";
            row.Name = row.OriginalName;
            return;
        }

        if (Scripts.Any(s => !ReferenceEquals(s, row) &&
                             string.Equals(s.Name, newName, StringComparison.Ordinal) &&
                             s.IsEnvironment == row.IsEnvironment &&
                             string.Equals(s.EnvironmentName, row.EnvironmentName, StringComparison.Ordinal)))
        {
            StatusMessage = $"脚本名 “{newName}” 已存在，已保留原名。";
            row.Name = row.OriginalName;
            return;
        }

        if (string.Equals(newName, row.OriginalName, StringComparison.Ordinal)) return;

        if (!ApplyEdit(editor =>
            {
                var parent = ScriptPath(row).ToArray();
                if (!editor.TryRemoveProperty(parent, row.OriginalName, out var removed, out var error))
                {
                    return (false, editor.Text, error);
                }

                if (!ProjectJsonTextEditor.TryCreate(removed, out var second, out error))
                {
                    return (false, editor.Text, error);
                }

                if (!second.TryAddProperty(parent, newName, JsonSerializer.Serialize(row.Command), out var added, out error))
                {
                    return (false, editor.Text, error);
                }

                return (true, added, null);
            }))
        {
            row.Name = row.OriginalName;
            return;
        }

        row.OriginalName = newName;
        StatusMessage = $"已重命名脚本为 “{newName}”。";
    }

    public void RemoveScript(ProjectScriptFormRow row)
    {
        if (_suppress || !IsWritable) return;
        ApplyEdit(editor => editor.TryRemoveProperty([.. ScriptPath(row)], row.OriginalName, out var updated, out var error)
            ? (true, updated, null)
            : (false, editor.Text, error));
        ReloadFromText();
    }

    public void UpdateEnvironmentVariable(ProjectEnvVariableRow row, string value)
    {
        if (_suppress || !IsWritable || SelectedEnvironment is null) return;
        ApplyEdit(editor => SetOrAddString(
            editor,
            ["old8lang", "environments", row.EnvironmentName, "env", row.OriginalKey],
            value));
    }

    public void RenameEnvironmentVariable(ProjectEnvVariableRow row, string newKey)
    {
        if (_suppress || !IsWritable || SelectedEnvironment is null) return;
        newKey = newKey.Trim();
        if (newKey.Length == 0 || newKey.Contains('=', StringComparison.Ordinal))
        {
            StatusMessage = "变量名不能为空且不能包含等号，已保留原名。";
            row.Key = row.OriginalKey;
            return;
        }

        if (string.Equals(newKey, row.OriginalKey, StringComparison.Ordinal)) return;
        if (EnvironmentVariables.Any(v => !ReferenceEquals(v, row) && v.Key == newKey))
        {
            StatusMessage = $"变量名 “{newKey}” 已存在，已保留原名。";
            row.Key = row.OriginalKey;
            return;
        }

        var renamed = ApplyEdit(editor =>
        {
            var parent = new[] { "old8lang", "environments", row.EnvironmentName, "env" };
            if (!editor.TryRemoveProperty(parent, row.OriginalKey, out var removed, out var error))
            {
                return (false, editor.Text, error);
            }

            if (!ProjectJsonTextEditor.TryCreate(removed, out var second, out error))
            {
                return (false, editor.Text, error);
            }

            return second.TryAddProperty(parent, newKey, JsonSerializer.Serialize(row.Value), out var added, out error)
                ? (true, added, null)
                : (false, editor.Text, error);
        });

        if (renamed)
        {
            row.OriginalKey = newKey;
            StatusMessage = $"已重命名变量为 “{newKey}”。";
        }
        else
        {
            row.Key = row.OriginalKey;
        }
    }

    public void ReloadFromText() => ProjectFormReloader.Reload(this);

    private void LoadEnvironmentSection(string environment) =>
        ProjectFormReloader.LoadEnvironmentSection(this, environment);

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
