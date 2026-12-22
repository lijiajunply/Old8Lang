namespace Old8Lang.Ide.ViewModels;

/// <summary>调试会话状态：调试面板模型、当前会话标识、暂停代数与内联值提示缓存。</summary>
public sealed class DebugSessionViewModel
{
    public DebugViewModel Debug { get; } = new();
    public long ActiveSessionId { get; set; }
    public int PauseGeneration { get; set; }
    public string SessionToken { get; set; } = "";
    public HashSet<string> SnapshotFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<(int Offset, string Label)>> InlineHintsByFile { get; } =
        new(StringComparer.OrdinalIgnoreCase);

    public void BeginSession(string token)
    {
        SessionToken = token;
        PauseGeneration = 0;
        SnapshotFiles.Clear();
    }

    public void AdvancePauseGeneration() => PauseGeneration++;

    public void RecordSnapshotFile(string filePath) => SnapshotFiles.Add(filePath);

    public IReadOnlyList<(int Offset, string Label)> GetInlineHintsForFile(string? filePath) =>
        filePath is not null && InlineHintsByFile.TryGetValue(filePath, out var hints) ? hints : [];

    public bool InvalidateInlineHintsForFile(string filePath) => InlineHintsByFile.Remove(filePath);

    public void ReplaceInlineHints(string filePath, IReadOnlyList<(int Offset, string Label)> hints)
    {
        if (hints.Count == 0)
        {
            InlineHintsByFile.Remove(filePath);
        }
        else
        {
            InlineHintsByFile[filePath] = [.. hints];
        }
    }

    public string[] ClearSnapshot()
    {
        InlineHintsByFile.Clear();
        var files = SnapshotFiles.ToArray();
        SnapshotFiles.Clear();
        return files;
    }
}
