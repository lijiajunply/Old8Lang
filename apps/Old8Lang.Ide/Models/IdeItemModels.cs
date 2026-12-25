using CommunityToolkit.Mvvm.ComponentModel;

namespace Old8Lang.Ide.Models;

public sealed record ProblemItemViewModel(
    string Severity,
    string FilePath,
    string FileName,
    int Line,
    int Column,
    string Message,
    string? Source);

public sealed record ReferenceItemViewModel(
    string FilePath,
    string FileName,
    int Line,
    int Column,
    string Label,
    bool IsDeclaration = false,
    int EndLine = 0,
    int EndColumn = 0,
    string? ContextSnippet = null);

public sealed partial class TestCaseRowViewModel : ObservableObject
{
    public required string CaseId { get; init; }
    public required string Suite { get; init; }
    public required string Name { get; init; }
    public required string FilePath { get; init; }
    public int Line { get; init; }
    public int Column { get; init; }
    public bool IsRuntimeDiscovered { get; init; }

    /// <summary>参数化声明的用例 ID；仅单组数据的行有值</summary>
    public string? ParentCaseId { get; init; }

    [ObservableProperty]
    public partial string Status { get; set; } = "未运行";

    [ObservableProperty]
    public partial long? DurationMs { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    public string LocationText => Line > 0 ? $"L{Line}:{Column + 1}" : "运行时";
    public string DisplayName => ParentCaseId is not null ? $"    ↳ {Name}" : IsRuntimeDiscovered ? $"{Name}（运行时发现）" : Name;
}

public sealed record TestRunRecordViewModel(
    string RunId,
    string StartedAt,
    string Status,
    int Passed,
    int Total,
    string Detail);
