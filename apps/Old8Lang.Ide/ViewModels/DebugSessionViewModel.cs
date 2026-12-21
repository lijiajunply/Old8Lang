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
}
