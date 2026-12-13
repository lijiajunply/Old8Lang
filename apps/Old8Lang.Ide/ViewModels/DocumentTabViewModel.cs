using System.Collections.ObjectModel;
using System.Text;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Ide.ViewModels;

/// <summary>
/// 单个打开的文档标签页 ViewModel（支持脏状态、编码/换行符、版本号、外部修改冲突检测与只读源码）。
/// </summary>
public partial class DocumentTabViewModel : ViewModelBase
{
    public DocumentTabViewModel(string filePath, string content, bool isReadOnly = false)
    {
        FilePath = filePath;
        Title = Path.GetFileName(filePath);
        IsReadOnly = isReadOnly;
        LineEnding = content.Contains("\r\n", StringComparison.Ordinal) ? "CRLF" : "LF";
        EncodingName = "UTF-8";
        Document = new TextDocument(content);
        LastSavedDiskTimestamp = File.Exists(filePath) ? File.GetLastWriteTimeUtc(filePath) : null;
    }

    public string FilePath { get; }

    public bool IsOld8File => string.Equals(Path.GetExtension(FilePath), ".old8", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private bool _isDirty;

    [ObservableProperty]
    private bool _isReadOnly;

    [ObservableProperty]
    private bool _hasExternalConflict;

    [ObservableProperty]
    private int _documentVersion = 1;

    [ObservableProperty]
    private string _encodingName;

    [ObservableProperty]
    private string _lineEnding;

    [ObservableProperty]
    private int _caretLine = 1;

    [ObservableProperty]
    private int _caretColumn = 1;

    public DateTime? LastSavedDiskTimestamp { get; set; }

    public TextDocument Document { get; }

    public ObservableCollection<LspDiagnostic> Diagnostics { get; } = [];

    public string DisplayTitle => IsDirty ? $"{Title} *" : Title;

    partial void OnIsDirtyChanged(bool value) => OnPropertyChanged(nameof(DisplayTitle));
    partial void OnTitleChanged(string value) => OnPropertyChanged(nameof(DisplayTitle));

    public void SaveToDisk()
    {
        if (IsReadOnly) return;
        File.WriteAllText(FilePath, Document.Text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        LastSavedDiskTimestamp = File.GetLastWriteTimeUtc(FilePath);
        IsDirty = false;
        HasExternalConflict = false;
    }

    public bool CheckExternalModification()
    {
        if (IsReadOnly || !File.Exists(FilePath) || LastSavedDiskTimestamp is null)
        {
            return false;
        }

        var currentWrite = File.GetLastWriteTimeUtc(FilePath);
        HasExternalConflict = currentWrite > LastSavedDiskTimestamp.Value.AddSeconds(1);
        return HasExternalConflict;
    }
}
