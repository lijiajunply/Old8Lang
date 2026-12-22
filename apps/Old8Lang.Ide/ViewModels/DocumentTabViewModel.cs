using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Ide.ViewModels;

public enum DocumentTabKind
{
    CodeDocument,
    ProfilerReport,
    RefactorPreview
}

/// <summary>
/// 单个打开的文档标签页 ViewModel（支持源码/表单、性能分析工作台 Tab、跨文件重构预览 Tab）。
/// 文档类型决定高亮、补全、诊断来源与是否进入 Old8 LSP。
/// </summary>
public partial class DocumentTabViewModel : ViewModelBase
{
    public DocumentTabViewModel(
        string filePath,
        string content,
        bool isReadOnly = false,
        string? workspaceRoot = null,
        DocumentTabKind tabKind = DocumentTabKind.CodeDocument,
        string? customTitle = null)
    {
        TabKind = tabKind;
        FilePath = filePath;
        Title = customTitle ?? Path.GetFileName(filePath);
        IsReadOnly = isReadOnly || tabKind != DocumentTabKind.CodeDocument;
        Kind = tabKind == DocumentTabKind.CodeDocument
            ? DocumentClassifier.Classify(filePath, workspaceRoot)
            : IdeDocumentKind.Other;
        LineEnding = content.Contains("\r\n", StringComparison.Ordinal) ? "CRLF" : "LF";
        EncodingName = "UTF-8";
        Document = new TextDocument(content);
        if (tabKind == DocumentTabKind.CodeDocument && File.Exists(filePath))
        {
            try
            {
                LastSavedContentHash = ComputeContentHash(File.ReadAllText(filePath, Encoding.UTF8));
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                LastSavedContentHash = null;
            }
        }
    }

    public DocumentTabKind TabKind { get; }

    public string FilePath { get; }

    public IdeDocumentKind Kind { get; }

    public bool IsOld8File => Kind == IdeDocumentKind.Old8Source;
    public bool IsProjectConfig => Kind == IdeDocumentKind.ProjectConfig;
    public bool IsJson => Kind is IdeDocumentKind.Json or IdeDocumentKind.ProjectConfig;
    public bool IsEnvFile => Kind == IdeDocumentKind.EnvFile;
    public bool IsStructuredDocument => IsJson || IsEnvFile;
    public bool IsFormAvailable => !IsReadOnly && (IsProjectConfig || IsEnvFile);

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial bool IsDirty { get; set; }

    [ObservableProperty]
    public partial bool IsReadOnly { get; set; }

    [ObservableProperty]
    public partial bool IsFormMode { get; set; }

    [ObservableProperty]
    public partial bool HasExternalConflict { get; set; }

    [ObservableProperty]
    public partial int DocumentVersion { get; set; } = 1;

    [ObservableProperty]
    public partial string EncodingName { get; set; }

    [ObservableProperty]
    public partial string LineEnding { get; set; }

    [ObservableProperty]
    public partial int CaretLine { get; set; } = 1;

    [ObservableProperty]
    public partial int CaretColumn { get; set; } = 1;

    [ObservableProperty]
    public partial string? LocalStatusMessage { get; set; }

    /// <summary>
    /// 最近一次与磁盘同步的内容哈希。用内容而不是时间戳判断外部修改，
    /// 避免同秒覆盖或时间戳回退漏检。
    /// </summary>
    public string? LastSavedContentHash { get; private set; }

    /// <summary>当前文档是否已经向 LSP 发送 didOpen；关闭/重连只处理已登记 URI。</summary>
    public bool IsLspOpened { get; set; }

    public TextDocument Document { get; }

    public ObservableCollection<LspDiagnostic> Diagnostics { get; } = [];

    public ProjectFormViewModel? ProjectForm { get; set; }
    public EnvFormViewModel? EnvForm { get; set; }
    public object? CustomTabContent { get; set; }

    public string DisplayTitle => (IsDirty ? $"{Title} *" : Title) + (HasExternalConflict ? " ⚠" : "");

    public bool ShowCodeEditor => TabKind == DocumentTabKind.CodeDocument && !IsFormMode;
    public bool ShowProjectForm => TabKind == DocumentTabKind.CodeDocument && IsFormMode && IsProjectConfig;
    public bool ShowEnvForm => TabKind == DocumentTabKind.CodeDocument && IsFormMode && IsEnvFile;
    public bool ShowProfilerReport => TabKind == DocumentTabKind.ProfilerReport;
    public bool ShowRefactorPreview => TabKind == DocumentTabKind.RefactorPreview;

    partial void OnIsDirtyChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(DisplayTitle));
    }
    partial void OnTitleChanged(string value)
    {
        _ = value;
        OnPropertyChanged(nameof(DisplayTitle));
    }
    partial void OnHasExternalConflictChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(DisplayTitle));
    }

    partial void OnIsFormModeChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(FormModeLabel));
        OnPropertyChanged(nameof(ShowCodeEditor));
        OnPropertyChanged(nameof(ShowProjectForm));
        OnPropertyChanged(nameof(ShowEnvForm));
    }

    public string FormModeLabel => IsFormMode ? "源码" : "表单";

    public void SaveToDisk()
    {
        if (IsReadOnly) return;
        AtomicFile.Save(FilePath, Document.Text);
        LastSavedContentHash = ComputeContentHash(Document.Text);
        IsDirty = false;
        HasExternalConflict = false;
        LocalStatusMessage = null;
    }

    /// <summary>重载后把缓冲区内容认定为与磁盘一致。</summary>
    public void MarkDiskContent(string text)
    {
        LastSavedContentHash = ComputeContentHash(text);
        IsDirty = false;
        HasExternalConflict = false;
    }

    public static string ComputeContentHash(string text)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public void ApplyLocalDiagnostics(IEnumerable<LspDiagnostic> diagnostics)
    {
        var retained = Diagnostics.Where(d => d.Source is not ("json-local" or "env-local")).ToList();
        Diagnostics.Clear();
        foreach (var d in retained) Diagnostics.Add(d);
        foreach (var d in diagnostics.OrderBy(d => d.Range.Start.Line).ThenBy(d => d.Range.Start.Character))
        {
            Diagnostics.Add(d);
        }

        SortDiagnostics();
    }

    public void ApplyLspDiagnostics(IEnumerable<LspDiagnostic> diagnostics)
    {
        var retained = Diagnostics.Where(d => d.Source is "json-local" or "env-local").ToList();
        Diagnostics.Clear();
        foreach (var d in retained) Diagnostics.Add(d);
        foreach (var d in diagnostics)
        {
            Diagnostics.Add(d);
        }

        SortDiagnostics();
    }

    public void ClearDiagnostics()
    {
        Diagnostics.Clear();
    }

    private void SortDiagnostics()
    {
        var sorted = Diagnostics
            .OrderBy(d => d.Range.Start.Line)
            .ThenBy(d => d.Range.Start.Character)
            .ToArray();
        Diagnostics.Clear();
        foreach (var d in sorted) Diagnostics.Add(d);
    }

    public bool CheckExternalModification()
    {
        if (IsReadOnly || LastSavedContentHash is null || !File.Exists(FilePath))
        {
            return false;
        }

        string diskText;
        try
        {
            diskText = File.ReadAllText(FilePath, Encoding.UTF8);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return false;
        }

        HasExternalConflict = !string.Equals(
            ComputeContentHash(diskText), LastSavedContentHash, StringComparison.Ordinal);
        return HasExternalConflict;
    }
}
