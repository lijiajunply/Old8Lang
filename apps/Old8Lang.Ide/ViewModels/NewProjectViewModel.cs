using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.ProjectManagement.Templates;

namespace Old8Lang.Ide.ViewModels;

/// <summary>
/// 模板动态参数表单项 ViewModel
/// </summary>
public partial class TemplateParameterItemViewModel : ViewModelBase
{
    private readonly Action _onChanged;

    public TemplateParameterDefinition Definition { get; }
    public string Name => Definition.Name;
    public string Description => Definition.Description;
    public TemplateParameterType ParameterType => Definition.Type;
    public bool IsBool => ParameterType == TemplateParameterType.Bool;
    public bool IsInt => ParameterType == TemplateParameterType.Int;
    public bool IsStringChoices => ParameterType == TemplateParameterType.String && Definition.Choices.Count > 0;
    public bool IsStringFreeText => ParameterType == TemplateParameterType.String && Definition.Choices.Count == 0;
    public IReadOnlyList<string> Choices => Definition.Choices;

    public string RangeHint => ParameterType switch
    {
        TemplateParameterType.Int when Definition.Min.HasValue || Definition.Max.HasValue
            => $"范围: {Definition.Min}..{Definition.Max}（默认 {Definition.DefaultValue}）",
        TemplateParameterType.String when Definition.Choices.Count > 0
            => $"可选值（默认 {Definition.DefaultValue}）",
        _ => $"默认: {Definition.DefaultValue}"
    };

    [ObservableProperty]
    private bool _boolValue;

    [ObservableProperty]
    private string _textValue = string.Empty;

    public TemplateParameterItemViewModel(TemplateParameterDefinition definition, Action onChanged)
    {
        Definition = definition;
        _onChanged = onChanged;
        if (definition.Type == TemplateParameterType.Bool)
        {
            _boolValue = definition.DefaultValue is true;
        }
        else if (definition.Type == TemplateParameterType.Int)
        {
            _textValue = Convert.ToInt32(definition.DefaultValue, CultureInfo.InvariantCulture)
                .ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            _textValue = definition.DefaultValue?.ToString() ?? string.Empty;
        }
    }

    partial void OnBoolValueChanged(bool value) => _onChanged();
    partial void OnTextValueChanged(string value) => _onChanged();
}

/// <summary>
/// 桌面 IDE 新建项目模态向导 ViewModel
/// </summary>
public partial class NewProjectViewModel : ViewModelBase
{
    private readonly ProjectCreationService _service;

    public ObservableCollection<TemplateEntry> Templates { get; } = [];
    public ObservableCollection<TemplateParameterItemViewModel> Parameters { get; } = [];

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private TemplateEntry? _selectedTemplate;

    [ObservableProperty]
    private string _projectName = "MyOld8App";

    [ObservableProperty]
    private string _parentDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    [ObservableProperty]
    private string _targetDirectoryPreview = string.Empty;

    [ObservableProperty]
    private bool _openAfterCreate = true;

    [ObservableProperty]
    private string? _validationError;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isCreating;

    public bool CanCreate => !IsCreating && SelectedTemplate is not null && string.IsNullOrEmpty(ValidationError);

    public bool HasParameters => Parameters.Count > 0;

    public bool HasRuntimeRequirement => !string.IsNullOrWhiteSpace(SelectedTemplate?.Descriptor.RuntimeRequirement);

    public string SelectedRuntimeRequirement => SelectedTemplate?.Descriptor.RuntimeRequirement ?? string.Empty;

    public event Action? Opened;
    public event Action? Closed;
    public event Action? BrowseParentDirectoryRequested;
    public event Action<ProjectCreationResult, bool>? ProjectCreated;

    public NewProjectViewModel(ProjectCreationService? service = null)
    {
        _service = service ?? new ProjectCreationService();
        RefreshTemplates();
    }

    public void Open(string? suggestedParentDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(suggestedParentDirectory) && Directory.Exists(suggestedParentDirectory))
        {
            ParentDirectory = suggestedParentDirectory;
        }

        StatusMessage = null;
        RefreshTemplates();
        Revalidate();
        IsOpen = true;
        Opened?.Invoke();
    }

    [RelayCommand]
    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        Closed?.Invoke();
    }

    [RelayCommand]
    public void RefreshTemplates()
    {
        var previousShortName = SelectedTemplate?.Descriptor.ShortName;
        var catalog = _service.LoadCatalog();

        Templates.Clear();
        foreach (var entry in catalog.Entries)
        {
            Templates.Add(entry);
        }

        SelectedTemplate = !string.IsNullOrEmpty(previousShortName)
            ? Templates.FirstOrDefault(t => t.Descriptor.ShortName.Equals(previousShortName, StringComparison.OrdinalIgnoreCase))
              ?? Templates.FirstOrDefault()
            : Templates.FirstOrDefault();

        if (catalog.Warnings.Count > 0)
        {
            StatusMessage = string.Join("；", catalog.Warnings);
        }

        Revalidate();
    }

    [RelayCommand]
    private void BrowseParentDirectory() => BrowseParentDirectoryRequested?.Invoke();

    public void SetParentDirectory(string path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            ParentDirectory = path;
        }
    }

    [RelayCommand]
    public void CreateProject()
    {
        if (SelectedTemplate is null)
        {
            ValidationError = "请选择一个项目模板。";
            return;
        }

        Revalidate();
        if (!string.IsNullOrEmpty(ValidationError))
        {
            return;
        }

        IsCreating = true;
        OnPropertyChanged(nameof(CanCreate));
        try
        {
            var rawParams = BuildRawParameters();
            var result = _service.CreateProject(SelectedTemplate, ProjectName, ParentDirectory, rawParams);
            IsOpen = false;
            Closed?.Invoke();
            ProjectCreated?.Invoke(result, OpenAfterCreate);
        }
        catch (Exception ex)
        {
            ValidationError = ex.Message;
        }
        finally
        {
            IsCreating = false;
            OnPropertyChanged(nameof(CanCreate));
        }
    }

    partial void OnSelectedTemplateChanged(TemplateEntry? value)
    {
        Parameters.Clear();
        if (value is not null)
        {
            foreach (var def in value.Descriptor.Parameters.Values)
            {
                Parameters.Add(new TemplateParameterItemViewModel(def, Revalidate));
            }
        }

        OnPropertyChanged(nameof(HasParameters));
        OnPropertyChanged(nameof(HasRuntimeRequirement));
        OnPropertyChanged(nameof(SelectedRuntimeRequirement));
        Revalidate();
    }

    partial void OnProjectNameChanged(string value) => Revalidate();

    partial void OnParentDirectoryChanged(string value) => Revalidate();

    partial void OnValidationErrorChanged(string? value) => OnPropertyChanged(nameof(CanCreate));

    private void Revalidate()
    {
        TargetDirectoryPreview = ProjectCreationService.ResolvePreviewTargetDirectory(ParentDirectory, ProjectName);
        ValidationError = _service.ValidateRequest(
            SelectedTemplate,
            ProjectName,
            ParentDirectory,
            BuildRawParameters());
        OnPropertyChanged(nameof(CanCreate));
    }

    private Dictionary<string, string?> BuildRawParameters()
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var item in Parameters)
        {
            if (item.IsBool)
            {
                if (item.BoolValue)
                {
                    result[item.Name] = null;
                }
            }
            else
            {
                result[item.Name] = item.TextValue?.Trim() ?? string.Empty;
            }
        }

        return result;
    }
}
