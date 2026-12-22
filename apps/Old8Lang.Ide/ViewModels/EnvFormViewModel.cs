using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Documents;

namespace Old8Lang.Ide.ViewModels;

/// <summary>
/// 环境文件表单：与源码共用缓冲区，按行局部替换值/键、整行删除、末尾追加；
/// 默认遮盖全部值，搜索只匹配键名，值不写入日志或会话。
/// </summary>
public partial class EnvFormViewModel : ViewModelBase
{
    private readonly DocumentTabViewModel _tab;
    private readonly string? _workspaceRoot;
    private readonly HashSet<string> _revealedKeys = new(StringComparer.Ordinal);
    private List<EnvFormRow> _allRows = [];
    private bool _suppress;

    public EnvFormViewModel(DocumentTabViewModel tab, string? workspaceRoot)
    {
        _tab = tab;
        _workspaceRoot = workspaceRoot;
        ReloadFromText();
    }

    public bool IsApplyingEdit => _suppress;
    public bool IsOld8EnvFormat
    {
        get
        {
            var name = Path.GetFileName(TabPath);
            return name.Equals(".old8env", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith(".old8env.", StringComparison.OrdinalIgnoreCase);
        }
    }

    private string TabPath => _tab.FilePath;

    [ObservableProperty]
    public partial string ScopeNotice { get; set; } = "";
    [ObservableProperty]
    public partial string SearchText { get; set; } = "";
    [ObservableProperty]
    public partial string NewKey { get; set; } = "";
    [ObservableProperty]
    public partial string NewValue { get; set; } = "";
    [ObservableProperty]
    public partial string DiagnosticsText { get; set; } = "";
    [ObservableProperty]
    public partial string DiffPreview { get; set; } = "";
    [ObservableProperty]
    public partial bool ShowDiff { get; set; }
    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "";

    public ObservableCollection<EnvFormRow> Rows { get; } = [];

    public ObservableCollection<string> AvailableKeys { get; } = [];

    public event Action<int>? LocateLineRequested;

    partial void OnSearchTextChanged(string value)
    {
        _ = value;
        ApplyFilter();
    }

    public void ReloadFromText()
    {
        var document = EnvDocument.Parse(_tab.Document.Text, IsOld8EnvFormat);
        _suppress = true;
        try
        {
            _allRows = [];
            foreach (var entry in document.Entries)
            {
                var duplicates = document.GetDuplicateLines(entry.Key);
                var row = new EnvFormRow(this, entry, _revealedKeys.Contains(entry.Key), duplicates);
                _allRows.Add(row);
            }

            ScopeNotice = BuildScopeNotice();
            DiagnosticsText = document.Diagnostics.Count == 0
                ? ""
                : string.Join("\n", document.Diagnostics.Select(d =>
                    $"L{d.LineNumber}: {d.Message}"));

            RefreshAvailableKeys(document);
            ApplyFilter();
            if (_allRows.Count == 0)
            {
                StatusMessage = "文件为空，可新增变量或切到源码编辑。";
            }
        }
        finally
        {
            _suppress = false;
        }
    }

    private void RefreshAvailableKeys(EnvDocument document)
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entry in document.Entries)
        {
            if (entry.Key.Length > 0)
            {
                keys.Add(entry.Key);
            }
        }

        foreach (var key in EnvDocument.CollectAvailableKeys(TabPath, _workspaceRoot))
        {
            keys.Add(key);
        }

        AvailableKeys.Clear();
        foreach (var key in keys)
        {
            AvailableKeys.Add(key);
        }
    }

    /// <summary>切页、失焦或保存后恢复全部遮盖，只保留键名与位置。</summary>
    public void MaskAllRevealed()
    {
        if (_revealedKeys.Count == 0) return;
        _revealedKeys.Clear();
        foreach (var row in _allRows)
        {
            row.IsRevealed = false;
        }
    }

    private void ApplyFilter()
    {
        Rows.Clear();
        var query = SearchText.Trim();
        foreach (var row in _allRows)
        {
            if (query.Length == 0 || row.Key.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                Rows.Add(row);
            }
        }
    }

    private string BuildScopeNotice()
    {
        return DocumentClassifier.ClassifyEnvFile(TabPath, _workspaceRoot) switch
        {
            EnvFileScope.ProjectCommon => "项目根 .old8env · Old8 运行时会自动加载（项目环境段与系统环境变量可能覆盖文件值）",
            EnvFileScope.ProjectEnvironment => $"项目环境文件（{DocumentClassifier.GetEnvScopeEnvironmentName(TabPath)}）· Old8 运行时会自动加载（环境段与系统环境变量可能覆盖文件值）",
            EnvFileScope.GenericNotAutoLoaded => "仅编辑文件 · Old8 不会自动加载此文件",
            _ => ""
        };
    }

    public void CommitValue(EnvFormRow row)
    {
        if (_suppress) return;
        if (!row.IsSupported)
        {
            StatusMessage = "该行包含多行或无法安全解析的内容，请切到源码编辑。";
            return;
        }
        var document = EnvDocument.Parse(_tab.Document.Text, IsOld8EnvFormat);
        var entry = FindEntry(document, row);
        if (entry is null)
        {
            StatusMessage = "该行已变化，请刷新后重试。";
            ReloadFromText();
            return;
        }

        if (string.Equals(entry.Value, row.Value, StringComparison.Ordinal)) return;
        ReplaceDocument(EnvDocument.ReplaceValue(_tab.Document.Text, entry, row.Value));
        StatusMessage = "值已写入缓冲区，保存后生效。";
        ReloadFromText();
    }

    public void CommitKey(EnvFormRow row)
    {
        if (_suppress) return;
        if (!row.IsSupported)
        {
            StatusMessage = "该行包含多行或无法安全解析的内容，请切到源码编辑。";
            return;
        }
        var newKey = row.Key.Trim();
        if (newKey.Length == 0 || newKey.Contains('=', StringComparison.Ordinal))
        {
            StatusMessage = "键名不能为空且不能包含等号，已还原。";
            ReloadFromText();
            return;
        }

        var document = EnvDocument.Parse(_tab.Document.Text, IsOld8EnvFormat);
        var entry = FindEntry(document, row);
        if (entry is null)
        {
            StatusMessage = "该行已变化，请刷新后重试。";
            ReloadFromText();
            return;
        }

        if (string.Equals(entry.Key, newKey, StringComparison.Ordinal)) return;
        ReplaceDocument(EnvDocument.ReplaceKey(_tab.Document.Text, entry, newKey));
        StatusMessage = $"键已重命名为 {newKey}。";
        ReloadFromText();
    }

    public void DeleteRow(EnvFormRow row)
    {
        if (_suppress) return;
        var document = EnvDocument.Parse(_tab.Document.Text, IsOld8EnvFormat);
        var entry = FindEntry(document, row);
        if (entry is null)
        {
            ReloadFromText();
            return;
        }

        ReplaceDocument(EnvDocument.RemoveEntry(_tab.Document.Text, entry));
        StatusMessage = $"已删除 {row.OriginalKey}（保存后生效）。";
        ReloadFromText();
    }

    public void ToggleReveal(EnvFormRow row)
    {
        row.IsRevealed = !row.IsRevealed;
        if (row.IsRevealed) _revealedKeys.Add(row.OriginalKey);
        else _revealedKeys.Remove(row.OriginalKey);
    }

    public void Locate(EnvFormRow row)
        => LocateLineRequested?.Invoke(row.LineNumber);

    [RelayCommand]
    private void AddRow()
    {
        var key = NewKey.Trim();
        if (key.Length == 0 || key.Contains('=', StringComparison.Ordinal))
        {
            StatusMessage = "键名不能为空且不能包含等号。";
            return;
        }

        var document = EnvDocument.Parse(_tab.Document.Text, IsOld8EnvFormat);
        ReplaceDocument(document.AppendEntry(_tab.Document.Text, key, NewValue));
        NewKey = "";
        NewValue = "";
        StatusMessage = $"已追加 {key}（保存后生效）。";
        ReloadFromText();
    }

    [RelayCommand]
    private void RefreshDiff()
    {
        var disk = File.Exists(_tab.FilePath) ? File.ReadAllText(_tab.FilePath) : "";
        var maskedDisk = SensitiveValueMasker.MaskEnvFileValues(disk, IsOld8EnvFormat);
        var maskedBuffer = SensitiveValueMasker.MaskEnvFileValues(_tab.Document.Text, IsOld8EnvFormat);
        DiffPreview = SimpleLineDiff.Build(maskedDisk, maskedBuffer);
        ShowDiff = true;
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

    private static EnvEntry? FindEntry(EnvDocument document, EnvFormRow row)
        => document.Entries.FirstOrDefault(e =>
            e.FirstLineNumber == row.LineNumber &&
            string.Equals(e.Key, row.OriginalKey, StringComparison.Ordinal));
}

public partial class EnvFormRow : ViewModelBase
{
    private readonly EnvFormViewModel _form;

    public EnvFormRow(EnvFormViewModel form, EnvEntry entry, bool isRevealed, IReadOnlyList<int> duplicateLines)
    {
        _form = form;
        LineNumber = entry.FirstLineNumber;
        OriginalKey = entry.Key;
        Key = entry.Key;
        Value = entry.Value;
        IsRevealed = isRevealed;
        IsSupported = entry.IsSupported;
        IsMultiline = entry.IsMultiline;
        DuplicateLines = duplicateLines;
    }

    public int LineNumber { get; }
    public string OriginalKey { get; }
    public bool IsSupported { get; }
    public bool IsMultiline { get; }
    public IReadOnlyList<int> DuplicateLines { get; }

    [ObservableProperty]
    public partial string Key { get; set; }
    [ObservableProperty]
    public partial string Value { get; set; }
    [ObservableProperty]
    public partial bool IsRevealed { get; set; }

    public bool IsDuplicate => DuplicateLines.Count > 1;
    public string DuplicateNotice => IsDuplicate
        ? $"重复键：第 {string.Join("、", DuplicateLines)} 行；后出现的赋值生效"
        : "";
    public string RowNotice => !IsSupported ? "多行或无法安全解析，请使用源码编辑" : "";
    public string DisplayValue => IsRevealed ? Value : "••••••";

    partial void OnValueChanged(string value)
    {
        _ = value;
        OnPropertyChanged(nameof(DisplayValue));
    }
    partial void OnIsRevealedChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(DisplayValue));
    }

    public void CommitValue() => _form.CommitValue(this);
    public void CommitKey() => _form.CommitKey(this);

    [RelayCommand]
    private void ToggleReveal() => _form.ToggleReveal(this);

    [RelayCommand]
    private void Delete() => _form.DeleteRow(this);

    [RelayCommand]
    private void Locate() => _form.Locate(this);
}
