using MediatR;
using Newtonsoft.Json;
using OmniSharp.Extensions.JsonRpc;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharpTextEdit = OmniSharp.Extensions.LanguageServer.Protocol.Models.TextEdit;
using OmniSharpRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;
using OmniSharpPosition = OmniSharp.Extensions.LanguageServer.Protocol.Models.Position;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>Partial implementation split from ChangeSignatureImpactHandler.</summary>
public sealed partial class ChangeSignatureImpactHandler
{

    private List<ChangeSignatureFileImpact> BuildPreviewFiles(
        ParameterRenamePlan plan,
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex,
        string? parameterName)
    {
        var files = new List<ChangeSignatureFileImpact>();
        if (!plan.IsAllowed || plan.Locations.Count == 0)
        {
            return files;
        }

        foreach (var group in plan.Locations.GroupBy(location => location.Uri, StringComparer.Ordinal))
        {
            var fileUri = group.Key;
            var edits = group
                .OrderBy(location => location.Line)
                .ThenBy(location => location.Column)
                .Select(location => new ChangeSignaturePreviewEdit
                {
                    Range = ToRange(location),
                    NewText = plan.NewName ?? ""
                })
                .ToList();

            string? diff = null;
            var fileText = GetText(fileUri, document, workspaceIndex);
            if (fileText != null)
            {
                var lspEdits = edits.Select(edit => new OmniSharpTextEdit
                {
                    Range = ToOmniSharpRange(edit.Range),
                    NewText = edit.NewText
                }).ToList();
                var updated = SafeEditText.ApplyEdits(fileText, lspEdits);
                diff = BuildFileDiff(fileUri, fileText, updated);
            }

            files.Add(new ChangeSignatureFileImpact
            {
                Uri = fileUri,
                DocumentVersion = GetDocumentVersion(fileUri, document, workspaceIndex),
                IsOpen = IsOpenFile(fileUri, document, workspaceIndex),
                Edits = edits,
                Diff = diff,
                DirectCalls = [],
                Declarations = [],
                UncertainCandidates = [],
                UnwritableTargets = []
            });
        }

        _ = parameterName;
        return files;
    }

    private static List<ChangeSignatureFileImpact> MergeFiles(
        List<ChangeSignatureFileImpact> impactFiles,
        List<ChangeSignatureFileImpact> previewFiles)
    {
        var merged = impactFiles.ToDictionary(file => file.Uri, StringComparer.Ordinal);
        foreach (var preview in previewFiles)
        {
            if (merged.TryGetValue(preview.Uri, out var existing))
            {
                existing.Edits = preview.Edits;
                existing.Diff = preview.Diff;
            }
            else
            {
                merged[preview.Uri] = preview;
            }
        }

        return [.. merged.Values.OrderBy(file => file.Uri, StringComparer.Ordinal)];
    }

    private static ChangeSignatureImpactItem ToItem(SignatureLocation entry)
    {
        return new ChangeSignatureImpactItem
        {
            Uri = entry.Uri,
            Range = ToRange(entry.Location),
            Kind = entry.Kind,
            Reason = entry.Reason,
            Snippet = entry.Snippet,
            Name = entry.Name,
            CallTarget = entry.CallTarget
        };
    }

    private static ChangeSignatureRange ToRange(SourceLocation location)
    {
        return new ChangeSignatureRange
        {
            Start = new ChangeSignaturePosition
            {
                Line = Math.Max(0, location.Line),
                Character = Math.Max(0, location.Column)
            },
            End = new ChangeSignaturePosition
            {
                Line = Math.Max(0, location.EndLine),
                Character = Math.Max(0, location.EndColumn)
            }
        };
    }

    private static OmniSharpRange ToOmniSharpRange(ChangeSignatureRange range)
    {
        return new OmniSharpRange(
            new OmniSharpPosition(range.Start.Line, range.Start.Character),
            new OmniSharpPosition(range.End.Line, range.End.Character));
    }

    private static string? GetText(string uri, DocumentParseResult document, WorkspaceIndex? workspaceIndex)
    {
        if (string.Equals(uri, document.Uri, StringComparison.Ordinal))
        {
            return document.Text;
        }

        return workspaceIndex?.GetFiles()
            .FirstOrDefault(file => string.Equals(file.Uri, uri, StringComparison.Ordinal))
            ?.Text;
    }

    private int? GetDocumentVersion(string uri, DocumentParseResult document, WorkspaceIndex? workspaceIndex)
    {
        if (string.Equals(uri, document.Uri, StringComparison.Ordinal))
        {
            return document.DocumentVersion;
        }

        var indexed = workspaceIndex?.GetFiles()
            .FirstOrDefault(file => string.Equals(file.Uri, uri, StringComparison.Ordinal));
        if (indexed != null)
        {
            return indexed.DocumentVersion ?? documentManager.GetLatestDocumentVersion(uri);
        }

        return documentManager.GetLatestDocumentVersion(uri);
    }

    private static bool IsOpenFile(string uri, DocumentParseResult document, WorkspaceIndex? workspaceIndex)
    {
        if (string.Equals(uri, document.Uri, StringComparison.Ordinal))
        {
            return true;
        }

        return workspaceIndex?.GetFiles()
            .Any(file => string.Equals(file.Uri, uri, StringComparison.Ordinal) && file.IsOpen) ?? false;
    }

    private static string BuildFileDiff(string uri, string before, string after)
    {
        var beforeLines = SafeEditText.SplitLinesWithoutCr(before);
        var afterLines = SafeEditText.SplitLinesWithoutCr(after);
        var builder = new System.Text.StringBuilder();
        builder.Append("--- ").Append(uri).Append('\n');
        builder.Append("+++ ").Append(uri).Append('\n');

        var max = Math.Max(beforeLines.Length, afterLines.Length);
        for (var i = 0; i < max; i++)
        {
            var oldLine = i < beforeLines.Length ? beforeLines[i] : null;
            var newLine = i < afterLines.Length ? afterLines[i] : null;
            if (string.Equals(oldLine, newLine, StringComparison.Ordinal))
            {
                continue;
            }

            builder.Append("@@ -").Append(i + 1).Append(" +").Append(i + 1).Append(" @@\n");
            if (oldLine != null)
            {
                builder.Append('-').Append(oldLine).Append('\n');
            }

            if (newLine != null)
            {
                builder.Append('+').Append(newLine).Append('\n');
            }
        }

        return builder.ToString();
    }
}
