using System.Security.Cryptography;
using System.Text;

namespace Old8Lang.Ide.Core.Lsp;

/// <summary>单个文件在跨文件重构事务中的前后快照与内容哈希。</summary>
public sealed record RefactorFileTransactionEntry(
    string Uri,
    string FilePath,
    bool WasOpen,
    bool WasDirty,
    string OriginalText,
    string AppliedText,
    string OriginalHash,
    string AppliedHash);

/// <summary>一次已提交的跨文件重构事务记录。</summary>
public sealed record RefactorTransactionRecord(
    string TransactionId,
    string Title,
    DateTimeOffset AppliedAt,
    IReadOnlyList<RefactorFileTransactionEntry> Entries);

/// <summary>跨文件撤销执行结果。</summary>
public sealed record RefactorUndoResult(
    bool Success,
    bool HasConflict,
    string Message,
    IReadOnlyList<string> RestoredFiles,
    IReadOnlyList<string> ConflictFiles);

/// <summary>
/// 跨文件重构原子撤销历史栈（最多保留最近 10 次）：
/// 撤销前逐文件核对当前内容哈希与重构后期望哈希，任一文件被二次外部改动即中止并报告冲突，确保零数据损毁。
/// </summary>
public sealed class RefactorTransactionHistory(int maxTransactions = 10)
{
    private readonly List<RefactorTransactionRecord> _stack = [];

    public int Count => _stack.Count;
    public RefactorTransactionRecord? PeekLatest => _stack.Count > 0 ? _stack[^1] : null;

    public static string ComputeHash(string text)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public RefactorTransactionRecord Record(
        string title,
        IReadOnlyList<RefactorFileTransactionEntry> entries)
    {
        var record = new RefactorTransactionRecord(
            Guid.NewGuid().ToString("N")[..8],
            title,
            DateTimeOffset.Now,
            entries);
        _stack.Add(record);
        if (_stack.Count > maxTransactions)
        {
            _stack.RemoveAt(0);
        }

        return record;
    }

    public async Task<RefactorUndoResult> UndoLatestAsync(
        IWorkspaceEditBackend backend,
        CancellationToken cancellationToken = default)
    {
        if (_stack.Count == 0)
        {
            return new RefactorUndoResult(false, false, "没有可撤销的跨文件重构记录。", [], []);
        }

        var latest = _stack[^1];
        List<string> conflicts = [];
        Dictionary<string, WorkspaceEditTargetSnapshot> snapshots = new(StringComparer.OrdinalIgnoreCase);

        // 1. 预检阶段：核对全部涉及文件的当前内容哈希与 AppliedHash 一致
        foreach (var entry in latest.Entries)
        {
            var snap = await backend.CaptureAsync(entry.Uri, cancellationToken);
            snapshots[entry.Uri] = snap;
            var currentHash = ComputeHash(snap.Text);
            if (!string.Equals(currentHash, entry.AppliedHash, StringComparison.Ordinal))
            {
                conflicts.Add(entry.FilePath);
            }
        }

        if (conflicts.Count > 0)
        {
            return new RefactorUndoResult(
                Success: false,
                HasConflict: true,
                Message: $"无法撤销「{latest.Title}」：以下 {conflicts.Count} 个文件在重构后已被外部修改，已中止撤销以防数据丢失。",
                RestoredFiles: [],
                ConflictFiles: conflicts);
        }

        // 2. 原子回写阶段
        List<string> restored = [];
        foreach (var entry in latest.Entries)
        {
            var snap = snapshots[entry.Uri];
            if (snap.IsOpen)
            {
                await backend.RestoreOpenDocumentAsync(entry.Uri, entry.OriginalText, entry.WasDirty, cancellationToken);
            }
            else
            {
                await backend.RestoreDiskAsync(entry.FilePath, entry.OriginalText, cancellationToken);
            }

            await backend.RefreshAsync(entry.Uri, cancellationToken);
            restored.Add(entry.FilePath);
        }

        _stack.RemoveAt(_stack.Count - 1);
        return new RefactorUndoResult(
            Success: true,
            HasConflict: false,
            Message: $"已撤销跨文件重构「{latest.Title}」（还原 {restored.Count} 个文件）。",
            RestoredFiles: restored,
            ConflictFiles: []);
    }
}
