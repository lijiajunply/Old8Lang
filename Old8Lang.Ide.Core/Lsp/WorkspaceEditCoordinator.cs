namespace Old8Lang.Ide.Core.Lsp;

/// <summary>打开标签或磁盘文件在提交前的一致性快照。</summary>
public sealed record WorkspaceEditTargetSnapshot(
    string Uri,
    string FilePath,
    bool IsOpen,
    bool Exists,
    bool IsReadOnly,
    bool IsDirty,
    string Text,
    int? DocumentVersion,
    bool HasExternalConflict);

/// <summary>工作区编辑的宿主适配：读取快照、应用打开文档/磁盘文件、失败回滚与冲突刷新。</summary>
public interface IWorkspaceEditBackend
{
    Task<WorkspaceEditTargetSnapshot> CaptureAsync(string uri, CancellationToken cancellationToken);
    Task ApplyOpenDocumentAsync(string uri, string updatedText, CancellationToken cancellationToken);
    Task WriteDiskAsync(string filePath, string updatedText, CancellationToken cancellationToken);
    Task RestoreOpenDocumentAsync(string uri, string originalText, bool originalIsDirty, CancellationToken cancellationToken);
    Task RestoreDiskAsync(string filePath, string originalText, CancellationToken cancellationToken);
    Task RefreshAsync(string uri, CancellationToken cancellationToken);
}

/// <summary>多文件编辑确认对话框使用的预览条目。</summary>
public sealed record WorkspaceEditPreviewItem(
    string FilePath,
    int EditCount,
    string Summary,
    string? OriginalText = null,
    string? UpdatedText = null,
    bool IsOpen = false,
    bool IsDirty = false,
    string? Conflict = null)
{
    public string DiffText => OriginalText is null || UpdatedText is null
        ? Summary
        : WorkspaceEditDiff.Build(OriginalText, UpdatedText);
}

/// <summary>按行生成可读的修改前后差异；用于多文件编辑预览的完整滚动审阅。</summary>
public static class WorkspaceEditDiff
{
    public static string Build(string original, string updated)
    {
        if (string.Equals(original, updated, StringComparison.Ordinal)) return "（无文本变化）";
        var oldLines = SplitLines(original);
        var newLines = SplitLines(updated);
        var prefix = 0;
        while (prefix < oldLines.Length && prefix < newLines.Length &&
               string.Equals(oldLines[prefix], newLines[prefix], StringComparison.Ordinal))
        {
            prefix++;
        }

        var oldEnd = oldLines.Length - 1;
        var newEnd = newLines.Length - 1;
        while (oldEnd >= prefix && newEnd >= prefix &&
               string.Equals(oldLines[oldEnd], newLines[newEnd], StringComparison.Ordinal))
        {
            oldEnd--;
            newEnd--;
        }

        var builder = new System.Text.StringBuilder();
        var contextStart = Math.Max(0, prefix - 2);
        for (var i = contextStart; i < prefix; i++)
        {
            builder.Append("  ").Append(oldLines[i]).Append('\n');
        }

        for (var i = prefix; i <= oldEnd; i++)
        {
            builder.Append("- ").Append(oldLines[i]).Append('\n');
        }

        for (var i = prefix; i <= newEnd; i++)
        {
            builder.Append("+ ").Append(newLines[i]).Append('\n');
        }

        var tailEnd = Math.Min(oldLines.Length - 1, oldEnd + 2);
        for (var i = Math.Max(oldEnd + 1, prefix); i <= tailEnd; i++)
        {
            builder.Append("  ").Append(oldLines[i]).Append('\n');
        }

        return builder.ToString().TrimEnd('\n');
    }

    private static string[] SplitLines(string text)
        => text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');
}

public sealed record WorkspaceEditFailure(
    string FilePath,
    string Reason);

public sealed record WorkspaceEditApplyResult(
    bool Success,
    bool Cancelled,
    bool Conflict,
    string Message,
    IReadOnlyList<string> AffectedFiles,
    IReadOnlyList<string> WrittenFiles,
    IReadOnlyList<WorkspaceEditFailure> FailedFiles,
    IReadOnlyList<string> RestoredFiles,
    IReadOnlyList<WorkspaceEditFailure> UnrestoredFiles)
{
    public static WorkspaceEditApplyResult Rejected(
        string message,
        bool conflict = false,
        IReadOnlyList<string>? affectedFiles = null,
        IReadOnlyList<string>? writtenFiles = null,
        IReadOnlyList<WorkspaceEditFailure>? failedFiles = null,
        IReadOnlyList<string>? restoredFiles = null,
        IReadOnlyList<WorkspaceEditFailure>? unrestoredFiles = null)
        => new(
            false,
            false,
            conflict,
            message,
            affectedFiles ?? [],
            writtenFiles ?? [],
            failedFiles ?? [],
            restoredFiles ?? [],
            unrestoredFiles ?? []);
}

/// <summary>
/// 桌面端 WorkspaceEdit 安全应用器：在写入前验证版本、范围/重叠、外部修改与全部目标，
/// 多文件先预览，部分写入失败时回滚已写目标并报告受影响文件。
/// </summary>
public sealed class WorkspaceEditCoordinator(IWorkspaceEditBackend backend)
{
    /// <summary>多文件编辑写入前的确认回调；返回 false 表示取消。null 时视为不启用交互预览。</summary>
    public Func<IReadOnlyList<WorkspaceEditPreviewItem>, Task<bool>>? ConfirmPreviewAsync { get; set; }

    public async Task<WorkspaceEditApplyResult> ApplyAsync(
        LspWorkspaceEdit edit,
        CancellationToken cancellationToken = default)
    {
        var documentChanges = edit.EffectiveDocumentChanges;
        if (documentChanges.Count == 0)
        {
            return WorkspaceEditApplyResult.Rejected("没有可应用的编辑内容，未写入任何文件。");
        }

        var affectedFiles = new List<string>();
        var seenUris = new HashSet<string>(StringComparer.Ordinal);
        var plans = new List<TargetPlan>();

        foreach (var documentEdit in documentChanges)
        {
            if (documentEdit is null || string.IsNullOrWhiteSpace(documentEdit.Uri))
            {
                return WorkspaceEditApplyResult.Rejected("编辑包含缺少目标 URI 的条目，已中止，未写入任何文件。");
            }

            if (!seenUris.Add(documentEdit.Uri))
            {
                return WorkspaceEditApplyResult.Rejected(
                    $"编辑包含重复的目标文档：{DisplayPath(documentEdit.Uri)}，已中止，未写入任何文件。");
            }

            if (documentEdit.Edits is null || documentEdit.Edits.Count == 0)
            {
                return WorkspaceEditApplyResult.Rejected(
                    $"目标文档没有可应用的编辑：{DisplayPath(documentEdit.Uri)}，已中止，未写入任何文件。");
            }

            WorkspaceEditTargetSnapshot snapshot;
            try
            {
                snapshot = await backend.CaptureAsync(documentEdit.Uri, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
                return WorkspaceEditApplyResult.Rejected(
                    $"无法读取编辑目标 {DisplayPath(documentEdit.Uri)}：{ex.Message}。已中止，未写入任何文件。");
            }

            affectedFiles.Add(snapshot.FilePath);

            if (!snapshot.Exists)
            {
                return WorkspaceEditApplyResult.Rejected(
                    $"目标文件不存在：{snapshot.FilePath}。已中止，未写入任何文件。",
                    affectedFiles: affectedFiles);
            }

            if (snapshot.IsReadOnly)
            {
                return WorkspaceEditApplyResult.Rejected(
                    $"目标文档为只读，无法应用编辑：{snapshot.FilePath}。已中止，未写入任何文件。",
                    affectedFiles: affectedFiles);
            }

            if (snapshot.HasExternalConflict)
            {
                await RefreshQuietlyAsync(documentEdit.Uri);
                return WorkspaceEditApplyResult.Rejected(
                    $"{Path.GetFileName(snapshot.FilePath)} 存在外部修改冲突，已中止并刷新状态，未写入任何文件。",
                    conflict: true,
                    affectedFiles: affectedFiles,
                    failedFiles: [new WorkspaceEditFailure(snapshot.FilePath, "外部修改冲突")]);
            }

            if (documentEdit.Version.HasValue)
            {
                if (!snapshot.IsOpen || !snapshot.DocumentVersion.HasValue)
                {
                    await RefreshQuietlyAsync(documentEdit.Uri);
                    return WorkspaceEditApplyResult.Rejected(
                        $"无法验证未打开文件 {snapshot.FilePath} 的版本，已中止并刷新状态，未写入任何文件。",
                        conflict: true,
                        affectedFiles: affectedFiles,
                        failedFiles: [new WorkspaceEditFailure(snapshot.FilePath, "无法验证目标版本")]);
                }

                if (snapshot.DocumentVersion.Value != documentEdit.Version.Value)
                {
                    await RefreshQuietlyAsync(documentEdit.Uri);
                    return WorkspaceEditApplyResult.Rejected(
                        $"版本冲突：{Path.GetFileName(snapshot.FilePath)} 期望版本 {documentEdit.Version.Value}，" +
                        $"当前版本 {snapshot.DocumentVersion.Value}，已中止并刷新状态，未写入任何文件。",
                        conflict: true,
                        affectedFiles: affectedFiles,
                        failedFiles: [new WorkspaceEditFailure(snapshot.FilePath, "文档版本不一致")]);
                }
            }

            if (!TextEditApplier.TryApplyEdits(
                    snapshot.Text,
                    documentEdit.Edits,
                    out var updatedText,
                    out var editError))
            {
                return WorkspaceEditApplyResult.Rejected(
                    $"编辑校验失败（{snapshot.FilePath}）：{editError}已中止，未写入任何文件。",
                    affectedFiles: affectedFiles,
                    failedFiles: [new WorkspaceEditFailure(snapshot.FilePath, editError ?? "编辑无效")]);
            }

            plans.Add(new TargetPlan(
                documentEdit.Uri,
                snapshot.FilePath,
                snapshot.IsOpen,
                snapshot.IsDirty,
                snapshot.Text,
                snapshot.DocumentVersion,
                documentEdit.Edits,
                updatedText));
        }

        if (plans.Count > 1 && ConfirmPreviewAsync is not null)
        {
            var previews = plans
                .Select(plan => new WorkspaceEditPreviewItem(
                    plan.FilePath,
                    plan.Edits.Count,
                    BuildPreviewSummary(plan.OriginalText, plan.Edits),
                    plan.OriginalText,
                    plan.UpdatedText,
                    plan.IsOpen,
                    plan.WasDirty))
                .ToList();

            bool approved;
            try
            {
                approved = await ConfirmPreviewAsync(previews);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                return WorkspaceEditApplyResult.Rejected(
                    $"编辑预览确认失败：{ex.Message}。已中止，未写入任何文件。",
                    affectedFiles: affectedFiles);
            }

            if (!approved)
            {
                return new WorkspaceEditApplyResult(
                    false,
                    true,
                    false,
                    "已取消多文件编辑，未写入任何文件。",
                    affectedFiles,
                    [],
                    [],
                    [],
                    []);
            }
        }

        // 预览/等待确认期间目标可能变化：写入前对全部目标重新取快照。
        foreach (var plan in plans)
        {
            WorkspaceEditTargetSnapshot latest;
            try
            {
                latest = await backend.CaptureAsync(plan.Uri, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
                return WorkspaceEditApplyResult.Rejected(
                    $"提交前复核 {plan.FilePath} 失败：{ex.Message}。已中止，未写入任何文件。",
                    affectedFiles: affectedFiles);
            }

            var changed = latest.IsOpen != plan.IsOpen ||
                          latest.Exists != true ||
                          latest.IsReadOnly ||
                          latest.HasExternalConflict ||
                          latest.Text != plan.OriginalText ||
                          latest.DocumentVersion != plan.OriginalDocumentVersion;
            if (changed)
            {
                await RefreshQuietlyAsync(plan.Uri);
                var reason = latest.HasExternalConflict
                    ? "存在外部修改冲突"
                    : latest.Text != plan.OriginalText || latest.DocumentVersion != plan.OriginalDocumentVersion
                        ? "内容或版本已变化"
                        : latest.IsReadOnly
                            ? "目标已变为只读或不可用"
                            : "目标状态已变化";
                return WorkspaceEditApplyResult.Rejected(
                    $"提交前检测到 {Path.GetFileName(plan.FilePath)} {reason}，已中止并刷新状态，未写入任何文件。",
                    conflict: true,
                    affectedFiles: affectedFiles,
                    failedFiles: [new WorkspaceEditFailure(plan.FilePath, reason)]);
            }
        }

        var written = new List<TargetPlan>();
        foreach (var plan in plans)
        {
            try
            {
                if (plan.IsOpen)
                {
                    await backend.ApplyOpenDocumentAsync(plan.Uri, plan.UpdatedText, cancellationToken);
                }
                else
                {
                    await backend.WriteDiskAsync(plan.FilePath, plan.UpdatedText, cancellationToken);
                }

                written.Add(plan);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
                var reason = ex is OperationCanceledException ? "操作已取消" : ex.Message;
                var restored = new List<string>();
                var unrestored = new List<WorkspaceEditFailure>();

                for (var i = written.Count - 1; i >= 0; i--)
                {
                    var previous = written[i];
                    try
                    {
                        if (previous.IsOpen)
                        {
                            await backend.RestoreOpenDocumentAsync(
                                previous.Uri,
                                previous.OriginalText,
                                previous.WasDirty,
                                CancellationToken.None);
                        }
                        else
                        {
                            await backend.RestoreDiskAsync(
                                previous.FilePath,
                                previous.OriginalText,
                                CancellationToken.None);
                        }

                        restored.Add(previous.FilePath);
                    }
                    catch (Exception restoreEx) when (restoreEx is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
                        unrestored.Add(new WorkspaceEditFailure(previous.FilePath, restoreEx.Message));
                    }
                }

                var allFiles = plans.Select(plan => plan.FilePath).Distinct(StringComparer.Ordinal).ToList();
                var restoredText = restored.Count == 0 ? "无" : string.Join("、", restored);
                var unrestoredText = unrestored.Count == 0
                    ? "无"
                    : string.Join("、", unrestored.Select(item => $"{item.FilePath}（{item.Reason}）"));
                var failureMessage =
                    $"应用编辑失败：{Path.GetFileName(plan.FilePath)} 写入失败（{reason}）。" +
                    $"受影响文件：{string.Join("、", allFiles)}；" +
                    $"已恢复：{restoredText}；" +
                    $"需要手动恢复/检查：{unrestoredText}。" +
                    (unrestored.Count == 0
                        ? "已恢复到编辑前状态，未留下半写入修改。"
                        : "部分文件未能自动恢复，请按原内容手动检查。");

                return new WorkspaceEditApplyResult(
                    false,
                    false,
                    false,
                    failureMessage,
                    allFiles,
                    [.. written.Select(item => item.FilePath)],
                    [new WorkspaceEditFailure(plan.FilePath, reason)],
                    restored,
                    unrestored);
            }
        }

        var totalEdits = plans.Sum(plan => plan.Edits.Count);
        return new WorkspaceEditApplyResult(
            true,
            false,
            false,
            $"已应用工作区编辑（{plans.Count} 个文件，{totalEdits} 处编辑）。",
            affectedFiles,
            [.. plans.Select(plan => plan.FilePath)],
            [],
            [],
            []);
    }

    private async Task RefreshQuietlyAsync(string uri)
    {
        try
        {
            await backend.RefreshAsync(uri, CancellationToken.None);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            // 刷新仅用于更新 UI/冲突标记，不能掩盖中止原因。
        }
    }

    private static string BuildPreviewSummary(string text, IReadOnlyList<LspTextEdit> edits)
    {
        var parts = new List<string>();
        var shown = 0;
        foreach (var edit in edits)
        {
            if (shown >= 4)
            {
                break;
            }

            if (edit is null ||
                !TextEditApplier.TryGetOffsets(text, edit.Range, out var start, out var end, out _))
            {
                parts.Add($"第 {shown + 1} 处编辑");
                shown++;
                continue;
            }

            var oldText = TruncateForPreview(text[start..end]);
            var newText = TruncateForPreview(edit.NewText ?? "");
            parts.Add(
                $"L{edit.Range.Start.Line + 1}:C{edit.Range.Start.Character + 1} " +
                $"\"{oldText}\" → \"{newText}\"");
            shown++;
        }

        if (edits.Count > shown)
        {
            parts.Add($"… 另有 {edits.Count - shown} 处编辑");
        }

        return string.Join("；", parts);
    }

    private static string TruncateForPreview(string value)
    {
        var escaped = value
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);
        return escaped.Length <= 48 ? escaped : escaped[..48] + "…";
    }

    private static string DisplayPath(string uri)
        => string.IsNullOrWhiteSpace(uri) ? "<未知>" : LspClient.FromDocumentUri(uri);

    private sealed record TargetPlan(
        string Uri,
        string FilePath,
        bool IsOpen,
        bool WasDirty,
        string OriginalText,
        int? OriginalDocumentVersion,
        IReadOnlyList<LspTextEdit> Edits,
        string UpdatedText);
}
