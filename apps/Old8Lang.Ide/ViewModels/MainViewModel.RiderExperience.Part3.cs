using System.Collections.ObjectModel;
using Old8Lang.Ide.Models;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.ViewModels;

/// <summary>Partial implementation split from MainViewModel.RiderExperience.</summary>
public sealed partial class MainViewModel
{

    private Task<IReadOnlyList<LspHierarchyItem>> RequestSubtypesHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct) =>
        _lspFeatureGateway.RequestSubtypesHierarchyAsync(item, ct);

    private void CancelHierarchyRequests()
    {
        _hierarchyGeneration++;
        if (_hierarchyCts is null) return;
        _hierarchyCts.Cancel();
        _hierarchyCts.Dispose();
        _hierarchyCts = null;
    }

    private void ResetHierarchy(string status)
    {
        CancelHierarchyRequests();
        HierarchyRoots.Clear();
        HierarchyStatusText = status;
    }

    public async Task<LspChangeSignatureImpactResult?> RequestChangeSignatureImpactAsync(
        int line,
        int character,
        string? parameterName = null,
        string? newName = null,
        CancellationToken cancellationToken = default,
        string? filePath = null)
    {
        var tab = string.IsNullOrWhiteSpace(filePath)
            ? ActiveTab
            : FindOpenTabByPath(filePath!) ?? ActiveTab;
        if (tab is not { IsOld8File: true } || !IsLspRequestAvailable)
        {
            return null;
        }

        try
        {
            return await _lspFeatureGateway.RequestChangeSignatureImpactAsync(
                tab.FilePath,
                line,
                character,
                parameterName,
                newName,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            StatusBarMessage = $"获取签名影响失败：{ex.Message}";
            return null;
        }
    }

    public async Task<bool> ApplyChangeSignatureImpactAsync(LspChangeSignatureImpactResult? result)
    {
        var edit = SignatureImpactPresenter.BuildWorkspaceEdit(result);
        if (edit is null)
        {
            var reason = result is null
                ? "缺少签名影响预览，无法应用。"
                : SignatureImpactPresenter.Present(result).ApplyDisabledReason ?? "当前签名变更无法应用。";
            StatusBarMessage = reason;
            return false;
        }

        var ok = await ApplyWorkspaceEditSafelyAsync(edit);
        if (ok)
        {
            StatusBarMessage = $"已应用参数改名（影响 {edit.AffectedFileCount} 个文件）";
        }

        return ok;
    }
}
