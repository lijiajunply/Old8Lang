using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.Services;

/// <summary>
/// 最近文件与最近命令历史：去重前插、限制容量并支持启动会话恢复。
/// </summary>
public sealed class RecentHistoryService
{
    private readonly List<string> _recentFiles = [];
    private readonly List<string> _recentCommands = [];

    public IReadOnlyList<string> RecentFiles => _recentFiles;
    public IReadOnlyList<string> RecentCommandIds => _recentCommands;

    public void RecordRecentFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        _recentFiles.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
        _recentFiles.Insert(0, filePath);
        if (_recentFiles.Count > 20)
        {
            _recentFiles.RemoveRange(20, _recentFiles.Count - 20);
        }
    }

    public void RecordRecentCommand(string commandId)
    {
        if (string.IsNullOrWhiteSpace(commandId) ||
            commandId is IdeCommandRegistry.SearchEverywhere or IdeCommandRegistry.SearchCommands or IdeCommandRegistry.EditContextActions)
        {
            return;
        }

        _recentCommands.RemoveAll(id => string.Equals(id, commandId, StringComparison.Ordinal));
        _recentCommands.Insert(0, commandId);
        if (_recentCommands.Count > 16)
        {
            _recentCommands.RemoveRange(16, _recentCommands.Count - 16);
        }
    }

    public void RestoreRecentFiles(IReadOnlyList<string> recentFiles)
    {
        _recentFiles.Clear();
        _recentFiles.AddRange(recentFiles);
    }
}
