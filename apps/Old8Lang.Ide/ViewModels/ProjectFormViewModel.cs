using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Documents;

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

    public event Action<ProjectScriptEntry>? RunScriptRequested;

    public event Action<string>? OpenFileRequested;

    [ObservableProperty] private bool _isWritable = true;
    [ObservableProperty] private string _validationMessage = "";
    [ObservableProperty] private string _mainEntryWarning = "";

    [ObservableProperty] private string _projectName = "";
    [ObservableProperty] private string _version = "";
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private string _author = "";
    [ObservableProperty] private string _license = "";
    [ObservableProperty] private string _projectUrl = "";
    [ObservableProperty] private string _main = "";
    [ObservableProperty] private string _framework = "";
    [ObservableProperty] private string _registry = "";
    [ObservableProperty] private string _runtime = "interpreter";

    public IReadOnlyList<string> RuntimeOptions { get; } = ["interpreter", "vm", "il"];
    public IReadOnlyList<string> LogLevelOptions { get; } = ["debug", "info", "warning", "error"];

    public ObservableCollection<ProjectScriptFormRow> Scripts { get; } = [];
    public ObservableCollection<DependencyFormRow> Dependencies { get; } = [];
    public ObservableCollection<string> Environments { get; } = [];
    public ObservableCollection<ProjectEnvVariableRow> EnvironmentVariables { get; } = [];

    [ObservableProperty] private string? _selectedEnvironment;
    [ObservableProperty] private string _envRuntime = "";
    [ObservableProperty] private string _envLogLevel = "";
    [ObservableProperty] private bool _envDebug;
    [ObservableProperty] private string _newScriptName = "";
    [ObservableProperty] private string _newScriptCommand = "";
    [ObservableProperty] private string _newEnvKey = "";
    [ObservableProperty] private string _newEnvValue = "";
    [ObservableProperty] private string _newEnvironmentName = "";
    [ObservableProperty] private string _newPackageId = "";
    [ObservableProperty] private string _newPackageVersion = "";
    [ObservableProperty] private bool _newPackageIsDev;
    [ObservableProperty] private bool _showDiff;
    [ObservableProperty] private string _diffPreview = "";
    [ObservableProperty] private string _statusMessage = "";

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

    public void ReloadFromText()
    {
        var index = JsonSourceIndex.Parse(_tab.Document.Text);
        if (!index.IsValid)
        {
            IsWritable = false;
            var line = index.ErrorOffset >= 0 ? JsonSourceIndex.LineFromOffset(_tab.Document.Text, index.ErrorOffset) + 1 : 0;
            ValidationMessage = line > 0
                ? $"JSON 无效（第 {line} 行）：{index.ErrorMessage}；表单已暂停写入"
                : $"JSON 无效：{index.ErrorMessage}；表单已暂停写入";
            return;
        }

        if (index.DuplicateKeys.Count > 0)
        {
            IsWritable = false;
            var duplicate = index.DuplicateKeys[0];
            var line = JsonSourceIndex.LineFromOffset(_tab.Document.Text, duplicate.SecondKeyStart) + 1;
            ValidationMessage = $"重复的键 “{duplicate.Key}”（第 {line} 行）；表单已暂停写入，请先在源码中合并";
            return;
        }

        IsWritable = true;
        ValidationMessage = "";

        var previousEnvironment = SelectedEnvironment;
        _suppress = true;
        try
        {
            ProjectName = ReadString(index, "projectName");
            Version = ReadString(index, "version");
            Description = ReadString(index, "description");
            Author = ReadString(index, "author");
            License = ReadString(index, "license");
            ProjectUrl = ReadString(index, "projectUrl");
            Main = ReadString(index, "main");
            Framework = ReadString(index, "framework");
            Registry = ReadString(index, "registry");
            Runtime = ReadString(index, "old8lang", "runtime") is { Length: > 0 } rt ? rt : "interpreter";

            RebuildScripts(index);
            RebuildDependencies(index);
            RebuildEnvironments(index, previousEnvironment);
            UpdateMainEntryWarning();
        }
        finally
        {
            _suppress = false;
        }
    }

    private void RebuildScripts(JsonSourceIndex index)
    {
        Scripts.Clear();
        var entries = ProjectScriptIndex.Parse(_tab.Document.Text);
        foreach (var entry in entries)
        {
            Scripts.Add(new ProjectScriptFormRow(this, entry));
        }
    }

    private void RebuildDependencies(JsonSourceIndex index)
    {
        Dependencies.Clear();
        var references = index.FindBySegments("references");
        if (references is not { Kind: JsonValueKind.Array }) return;

        for (var i = 0; i < references.Children.Count; i++)
        {
            var item = references.Children[i];
            if (item.Kind != JsonValueKind.Object) continue;
            var packageId = item.Children.FirstOrDefault(c => c.Key == "packageId")?.StringValue ?? "";
            var version = item.Children.FirstOrDefault(c => c.Key == "version")?.StringValue ?? "";
            var isDev = item.Children.FirstOrDefault(c => c.Key == "isDevDependency")?.Kind == JsonValueKind.True;
            Dependencies.Add(new DependencyFormRow(this, i, packageId, version, isDev));
        }
    }

    private void RebuildEnvironments(JsonSourceIndex index, string? previous)
    {
        Environments.Clear();
        var environments = index.FindBySegments("old8lang", "environments");
        if (environments is { Kind: JsonValueKind.Object })
        {
            foreach (var env in environments.Children.Where(c => c.Kind == JsonValueKind.Object))
            {
                if (env.Key is not null) Environments.Add(env.Key);
            }
        }

        var target = previous is not null && Environments.Contains(previous)
            ? previous
            : Environments.FirstOrDefault();
        SelectedEnvironment = target;
        if (target is not null)
        {
            LoadEnvironmentSection(target);
        }
        else
        {
            EnvironmentVariables.Clear();
            EnvRuntime = "";
            EnvLogLevel = "";
            EnvDebug = false;
        }
    }

    private void LoadEnvironmentSection(string environment)
    {
        var index = JsonSourceIndex.Parse(_tab.Document.Text);
        var prefix = new[] { "old8lang", "environments", environment };
        _suppress = true;
        try
        {
            EnvRuntime = ReadString(index, [.. prefix, "runtime"]);
            EnvLogLevel = ReadString(index, [.. prefix, "logLevel"]);
            EnvDebug = index.FindBySegments([.. prefix, "debug"])?.Kind == JsonValueKind.True;

            EnvironmentVariables.Clear();
            var envValues = index.FindBySegments([.. prefix, "env"]);
            if (envValues is { Kind: JsonValueKind.Object })
            {
                foreach (var item in envValues.Children)
                {
                    if (item.Key is null || item.Kind != JsonValueKind.String) continue;
                    EnvironmentVariables.Add(new ProjectEnvVariableRow(this, environment, item.Key, item.StringValue ?? ""));
                }
            }
        }
        finally
        {
            _suppress = false;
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
}


public partial class ProjectScriptFormRow : ViewModelBase
{
    private readonly ProjectFormViewModel _form;

    public ProjectScriptFormRow(ProjectFormViewModel form, ProjectScriptEntry entry)
    {
        _form = form;
        IsEnvironment = entry.IsEnvironmentScript;
        EnvironmentName = entry.EnvironmentName;
        OriginalName = entry.Name;
        _name = entry.Name;
        _command = entry.Command;
        KeyLine = entry.KeyLine;
    }

    public bool IsEnvironment { get; }
    public string? EnvironmentName { get; }
    public string OriginalName { get; set; }
    public int KeyLine { get; }

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _command;

    public bool CanRun => !IsEnvironment && !string.IsNullOrWhiteSpace(Command);
    public string RunHint => IsEnvironment
        ? "环境内脚本：当前 CLI 不合并执行，仅可查看与编辑"
        : "在项目根目录执行 old8lang run " + OriginalName;

    partial void OnCommandChanged(string value)
    {
        OnPropertyChanged(nameof(CanRun));
        _form.UpdateScriptCommand(this, value);
    }

    public void CommitName()
    {
        if (string.Equals(Name, OriginalName, StringComparison.Ordinal)) return;
        _form.RenameScript(this, Name);
    }

    [RelayCommand]
    private void Run() => _form.RunScriptFromRow(this);

    [RelayCommand]
    private void Delete() => _form.RemoveScript(this);
}

public partial class ProjectEnvVariableRow : ViewModelBase
{
    private readonly ProjectFormViewModel _form;

    public ProjectEnvVariableRow(ProjectFormViewModel form, string environmentName, string key, string value)
    {
        _form = form;
        EnvironmentName = environmentName;
        OriginalKey = key;
        _key = key;
        _value = value;
    }

    public string EnvironmentName { get; }
    public string OriginalKey { get; set; }

    [ObservableProperty] private string _key;
    [ObservableProperty] private string _value;
    [ObservableProperty] private bool _isRevealed;

    partial void OnValueChanged(string value) => _form.UpdateEnvironmentVariable(this, value);

    public void CommitKey()
    {
        if (string.Equals(Key, OriginalKey, StringComparison.Ordinal)) return;
        _form.RenameEnvironmentVariable(this, Key);
    }

    [RelayCommand]
    private void ToggleReveal() => IsRevealed = !IsRevealed;

    [RelayCommand]
    private void Delete() => _form.RemoveEnvironmentVariable(this);
}

public partial class DependencyFormRow : ViewModelBase
{
    private readonly ProjectFormViewModel _form;

    public DependencyFormRow(ProjectFormViewModel form, int index, string packageId, string version, bool isDev)
    {
        _form = form;
        Index = index;
        PackageId = packageId;
        _version = version;
        _isDevDependency = isDev;
    }

    public int Index { get; }
    public string PackageId { get; }

    [ObservableProperty] private string _version;
    [ObservableProperty] private bool _isDevDependency;

    partial void OnVersionChanged(string value) => _form.UpdateDependencyVersion(this, value);
    partial void OnIsDevDependencyChanged(bool value) => _form.UpdateDependencyDev(this, value);

    [RelayCommand]
    private void Delete() => _form.RemoveDependency(this);
}
