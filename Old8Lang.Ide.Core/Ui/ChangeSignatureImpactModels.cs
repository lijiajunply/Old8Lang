using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Ide.Core.Ui;

public enum SignatureImpactCategory
{
    Declaration,
    DirectCall,
    UncertainCandidate,
    UnwritableTarget
}

public sealed record SignatureImpactEntry(
    SignatureImpactCategory Category,
    string FilePath,
    string Uri,
    int Line,
    int Column,
    string Title,
    string Detail,
    string? Snippet = null)
{
    public string CategoryLabel => Category switch
    {
        SignatureImpactCategory.Declaration => "声明",
        SignatureImpactCategory.DirectCall => "直接调用",
        SignatureImpactCategory.UncertainCandidate => "无法确认",
        _ => "不可写"
    };

    public string LocationText => string.IsNullOrWhiteSpace(FilePath)
        ? $"L{Line}:{Column}"
        : $"{Path.GetFileName(FilePath)}:{Line}:{Column}";

    public string DisplayText => string.IsNullOrWhiteSpace(Detail)
        ? $"{Title} · {LocationText}"
        : $"{Title} · {Detail} · {LocationText}";
}

public sealed record SignatureImpactCounts(
    int Declarations,
    int DirectCalls,
    int UncertainCandidates,
    int UnwritableTargets)
{
    public int Total => Declarations + DirectCalls + UncertainCandidates + UnwritableTargets;
}

public sealed record SignatureImpactFileGroup(
    string FilePath,
    string Uri,
    int? DocumentVersion,
    bool IsOpen,
    IReadOnlyList<SignatureImpactEntry> Entries,
    IReadOnlyList<LspTextEdit> Edits,
    string Diff)
{
    public string FileName => string.IsNullOrWhiteSpace(FilePath) ? Uri : Path.GetFileName(FilePath);
    public string Header => $"{FileName}（{Entries.Count} 处，{Edits.Count} 处拟修改）";
    public bool HasDiff => !string.IsNullOrWhiteSpace(Diff);
    public bool HasEdits => Edits.Count > 0;
}

public sealed record SignatureImpactView(
    LspChangeSignatureImpactResult Result,
    string Title,
    string Subtitle,
    string Parameter,
    string NewName,
    SignatureImpactCounts Counts,
    string Summary,
    IReadOnlyList<SignatureImpactEntry> Entries,
    IReadOnlyList<SignatureImpactFileGroup> Files,
    bool IsIndexComplete,
    string? IndexIncompleteReason,
    string? ApplyDisabledReason)
{
    public bool HasEntries => Entries.Count > 0;
    public bool HasPreview => !string.IsNullOrWhiteSpace(NewName);
    public bool HasDiffs => Files.Any(file => file.HasDiff);
    public bool CanApply => ApplyDisabledReason is null;
}

/// <summary>签名影响与受限参数改名的只读展示模型：先给出四类计数，再按文件列出条目与差异，并生成带版本的 WorkspaceEdit。</summary>
public static class SignatureImpactPresenter
{
    public static string FormatSummary(SignatureImpactCounts counts) =>
        $"{counts.Declarations} 个声明 · {counts.DirectCalls} 个确定调用 · " +
        $"{counts.UncertainCandidates} 个无法确认 · {counts.UnwritableTargets} 个不可写";

    public static SignatureImpactView Present(
        LspChangeSignatureImpactResult result,
        string? requestedNewName = null)
    {
        ArgumentNullException.ThrowIfNull(result);

        var declarations = result.Declarations ?? [];
        var directCalls = result.DirectCalls ?? [];
        var uncertain = result.UncertainCandidates ?? [];
        var unwritable = result.UnwritableTargets ?? [];
        var counts = new SignatureImpactCounts(
            result.Counts?.Declarations ?? declarations.Count,
            result.Counts?.DirectCalls ?? directCalls.Count,
            result.Counts?.UncertainCandidates ?? uncertain.Count,
            result.Counts?.UnwritableTargets ?? unwritable.Count);

        var entries = new List<SignatureImpactEntry>();
        entries.AddRange(declarations.Select(item => ToEntry(SignatureImpactCategory.Declaration, item)));
        entries.AddRange(directCalls.Select(item => ToEntry(SignatureImpactCategory.DirectCall, item)));
        entries.AddRange(uncertain.Select(item => ToEntry(SignatureImpactCategory.UncertainCandidate, item)));
        entries.AddRange(unwritable.Select(item => ToEntry(SignatureImpactCategory.UnwritableTarget, item)));

        var previewFiles = result.Preview?.Files ?? [];
        var topFiles = result.Files ?? [];
        var groups = BuildFileGroups(entries, previewFiles, topFiles);

        var newName = !string.IsNullOrWhiteSpace(result.Preview?.NewName)
            ? result.Preview!.NewName!
            : requestedNewName?.Trim() ?? "";
        var parameter = result.Preview?.Parameter
                        ?? result.Parameter
                        ?? "";
        var target = result.Target;
        var title = target is null
            ? "签名影响"
            : string.IsNullOrWhiteSpace(target.Kind)
                ? target.Name
                : $"{target.Name}（{target.Kind}）";
        var parameterText = string.IsNullOrWhiteSpace(parameter) ? "未识别参数" : parameter;
        var subtitle = $"参数：{parameterText}";
        if (!string.IsNullOrWhiteSpace(newName))
        {
            subtitle += $" → {newName}";
        }

        var summary = FormatSummary(counts);
        var disabledReason = ResolveDisabledReason(result, newName, groups);
        return new SignatureImpactView(
            result,
            title,
            subtitle,
            parameter,
            newName,
            counts,
            summary,
            entries,
            groups,
            result.IsIndexComplete,
            result.IndexIncompleteReason,
            disabledReason);
    }

    public static LspWorkspaceEdit? BuildWorkspaceEdit(LspChangeSignatureImpactResult? result)
    {
        if (result is null || !result.CanApply)
        {
            return null;
        }

        if (result.Preview is { IsAllowed: false })
        {
            return null;
        }

        var files = result.Preview?.Files is { Count: > 0 } preview
            ? preview
            : result.Files ?? [];
        var documentChanges = new List<LspTextDocumentEdit>();
        var changes = new Dictionary<string, IReadOnlyList<LspTextEdit>>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            if (string.IsNullOrWhiteSpace(file.Uri) || file.Edits is not { Count: > 0 })
            {
                continue;
            }

            var edits = file.Edits
                .Where(edit => edit.Range is not null)
                .Select(edit => new LspTextEdit(edit.Range!, edit.NewText ?? ""))
                .ToList();
            if (edits.Count == 0)
            {
                continue;
            }

            documentChanges.Add(new LspTextDocumentEdit(file.Uri, file.DocumentVersion, edits));
            changes[file.Uri] = edits;
        }

        return documentChanges.Count > 0
            ? new LspWorkspaceEdit(changes, documentChanges)
            : null;
    }

    private static string? ResolveDisabledReason(
        LspChangeSignatureImpactResult result,
        string newName,
        IReadOnlyList<SignatureImpactFileGroup> groups)
    {
        if (!string.IsNullOrWhiteSpace(result.ApplyDisabledReason))
        {
            return result.ApplyDisabledReason;
        }

        if (!string.IsNullOrWhiteSpace(result.BlockedReason))
        {
            return result.BlockedReason;
        }

        if (!result.CanApply)
        {
            return "当前签名变更无法应用。";
        }

        if (result.Preview is null || string.IsNullOrWhiteSpace(newName))
        {
            return "输入新参数名并预览后才能应用。";
        }

        if (!result.Preview.IsAllowed)
        {
            return string.IsNullOrWhiteSpace(result.Preview.Reason)
                ? "受限参数改名预览不可应用。"
                : result.Preview.Reason;
        }

        if (groups.All(group => group.Edits.Count == 0))
        {
            return "预览没有产生可应用的修改。";
        }

        return null;
    }

    private static SignatureImpactEntry ToEntry(SignatureImpactCategory category, LspChangeSignatureImpactItem item)
    {
        var filePath = LspClient.FromDocumentUri(item.Uri ?? "");
        var start = item.Range?.Start;
        var line = (start?.Line ?? 0) + 1;
        var column = (start?.Character ?? 0) + 1;
        var name = !string.IsNullOrWhiteSpace(item.Name)
            ? item.Name!
            : !string.IsNullOrWhiteSpace(item.CallTarget)
                ? item.CallTarget!
                : !string.IsNullOrWhiteSpace(item.Snippet)
                    ? item.Snippet!
                    : "（未命名）";
        var detail = !string.IsNullOrWhiteSpace(item.Reason)
            ? item.Reason!
            : item.Snippet ?? "";
        return new SignatureImpactEntry(
            category,
            filePath,
            item.Uri ?? "",
            line,
            column,
            name,
            detail,
            item.Snippet);
    }

    private static List<SignatureImpactFileGroup> BuildFileGroups(
        IReadOnlyList<SignatureImpactEntry> entries,
        IReadOnlyList<LspChangeSignatureFileImpact> previewFiles,
        IReadOnlyList<LspChangeSignatureFileImpact> topFiles)
    {
        var byUri = new List<string>();
        foreach (var entry in entries)
        {
            if (!byUri.Contains(entry.Uri, StringComparer.Ordinal))
            {
                byUri.Add(entry.Uri);
            }
        }

        foreach (var file in previewFiles.Concat(topFiles))
        {
            if (!string.IsNullOrWhiteSpace(file.Uri) && !byUri.Contains(file.Uri, StringComparer.Ordinal))
            {
                byUri.Add(file.Uri);
            }
        }

        var groups = new List<SignatureImpactFileGroup>();
        foreach (var uri in byUri)
        {
            var fileEntries = entries.Where(entry => string.Equals(entry.Uri, uri, StringComparison.Ordinal)).ToList();
            var preview = FindFile(previewFiles, uri);
            var top = FindFile(topFiles, uri);
            var source = preview ?? top;
            var edits = MergeEdits(preview?.Edits, top?.Edits);
            var diff = !string.IsNullOrWhiteSpace(preview?.Diff)
                ? preview!.Diff!
                : top?.Diff ?? "";
            var filePath = !string.IsNullOrWhiteSpace(source?.Uri) ? LspClient.FromDocumentUri(source!.Uri) : "";
            if (string.IsNullOrWhiteSpace(filePath) && fileEntries.Count > 0)
            {
                filePath = fileEntries[0].FilePath;
            }

            groups.Add(new SignatureImpactFileGroup(
                filePath,
                uri,
                source?.DocumentVersion,
                source?.IsOpen ?? false,
                fileEntries,
                edits,
                diff));
        }

        return groups;
    }

    private static LspChangeSignatureFileImpact? FindFile(
        IReadOnlyList<LspChangeSignatureFileImpact> files,
        string uri) =>
        files.FirstOrDefault(file => string.Equals(file.Uri, uri, StringComparison.Ordinal));

    private static IReadOnlyList<LspTextEdit> MergeEdits(
        IReadOnlyList<LspChangeSignaturePreviewEdit>? left,
        IReadOnlyList<LspChangeSignaturePreviewEdit>? right)
    {
        var source = left is { Count: > 0 } ? left : right;
        if (source is null)
        {
            return [];
        }

        return source
            .Where(edit => edit.Range is not null)
            .Select(edit => new LspTextEdit(edit.Range!, edit.NewText ?? ""))
            .ToList();
    }
}
