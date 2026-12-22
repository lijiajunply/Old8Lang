using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Documents;

namespace Old8Lang.Ide.ViewModels;

public partial class ProjectScriptFormRow : ViewModelBase
{
    private readonly ProjectFormViewModel _form;
    private readonly bool _initializing;

    public ProjectScriptFormRow(ProjectFormViewModel form, ProjectScriptEntry entry)
    {
        _initializing = true;
        _form = form;
        IsEnvironment = entry.IsEnvironmentScript;
        EnvironmentName = entry.EnvironmentName;
        OriginalName = entry.Name;
        Name = entry.Name;
        Command = entry.Command;
        KeyLine = entry.KeyLine;
        _initializing = false;
    }

    public bool IsEnvironment { get; }
    public string? EnvironmentName { get; }
    public string OriginalName { get; set; }
    public int KeyLine { get; }

    [ObservableProperty]
    public partial string Name { get; set; }
    [ObservableProperty]
    public partial string Command { get; set; }

    public bool CanRun => !IsEnvironment && !string.IsNullOrWhiteSpace(Command);
    public string RunHint => IsEnvironment
        ? "环境内脚本：当前 CLI 不合并执行，仅可查看与编辑"
        : "在项目根目录执行 old8lang run " + OriginalName;

    partial void OnCommandChanged(string value)
    {
        if (_initializing) return;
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
    private readonly bool _initializing;

    public ProjectEnvVariableRow(ProjectFormViewModel form, string environmentName, string key, string value)
    {
        _initializing = true;
        _form = form;
        EnvironmentName = environmentName;
        OriginalKey = key;
        Key = key;
        Value = value;
        _initializing = false;
    }

    public string EnvironmentName { get; }
    public string OriginalKey { get; set; }

    [ObservableProperty]
    public partial string Key { get; set; }
    [ObservableProperty]
    public partial string Value { get; set; }
    [ObservableProperty]
    public partial bool IsRevealed { get; set; }

    partial void OnValueChanged(string value)
    {
        if (_initializing) return;
        _form.UpdateEnvironmentVariable(this, value);
    }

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
    private readonly bool _initializing;

    public DependencyFormRow(ProjectFormViewModel form, int index, string packageId, string version, bool isDev)
    {
        _initializing = true;
        _form = form;
        Index = index;
        PackageId = packageId;
        Version = version;
        IsDevDependency = isDev;
        _initializing = false;
    }

    public int Index { get; }
    public string PackageId { get; }

    [ObservableProperty]
    public partial string Version { get; set; }
    [ObservableProperty]
    public partial bool IsDevDependency { get; set; }

    partial void OnVersionChanged(string value)
    {
        if (_initializing) return;
        _form.UpdateDependencyVersion(this, value);
    }

    partial void OnIsDevDependencyChanged(bool value)
    {
        if (_initializing) return;
        _form.UpdateDependencyDev(this, value);
    }

    [RelayCommand]
    private void Delete() => _form.RemoveDependency(this);
}
