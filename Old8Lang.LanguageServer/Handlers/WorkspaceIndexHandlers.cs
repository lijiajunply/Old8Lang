using MediatR;
using Newtonsoft.Json;
using OmniSharp.Extensions.JsonRpc;
using Old8Lang.LanguageServer.Services;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary><c>old8lang/workspaceIndexStatus</c> 请求</summary>
public sealed class WorkspaceIndexStatusRequest : IRequest<WorkspaceIndexStatusResponse>
{
}

/// <summary><c>old8lang/workspaceIndexContinue</c> 请求</summary>
public sealed class WorkspaceIndexContinueRequest : IRequest<WorkspaceIndexStatusResponse>
{
    [JsonProperty("additionalFiles")]
    public int AdditionalFiles { get; set; } = 500;
}

/// <summary><c>old8lang/workspaceIndexRebuild</c> 请求</summary>
public sealed class WorkspaceIndexRebuildRequest : IRequest<WorkspaceIndexStatusResponse>
{
}

/// <summary>索引状态响应（字段名与客户端共享约定一致）</summary>
public sealed class WorkspaceIndexStatusResponse
{
    [JsonProperty("roots")]
    public List<string> Roots { get; set; } = [];

    [JsonProperty("fileBudget")]
    public int FileBudget { get; set; }

    [JsonProperty("diskFileCount")]
    public int DiskFileCount { get; set; }

    [JsonProperty("openDocumentCount")]
    public int OpenDocumentCount { get; set; }

    [JsonProperty("indexedFileCount")]
    public int IndexedFileCount { get; set; }

    [JsonProperty("brokenFileCount")]
    public int BrokenFileCount { get; set; }

    [JsonProperty("installedPackageCount")]
    public int InstalledPackageCount { get; set; }

    [JsonProperty("isTruncated")]
    public bool IsTruncated { get; set; }

    [JsonProperty("hasScanErrors")]
    public bool HasScanErrors { get; set; }

    [JsonProperty("isComplete")]
    public bool IsComplete { get; set; }

    [JsonProperty("lastScanUtc")]
    public DateTime LastScanUtc { get; set; }
}

[Method("old8lang/workspaceIndexStatus")]
public interface IWorkspaceIndexStatusHandler : IJsonRpcRequestHandler<WorkspaceIndexStatusRequest, WorkspaceIndexStatusResponse>
{
}

[Method("old8lang/workspaceIndexContinue")]
public interface IWorkspaceIndexContinueHandler : IJsonRpcRequestHandler<WorkspaceIndexContinueRequest, WorkspaceIndexStatusResponse>
{
}

[Method("old8lang/workspaceIndexRebuild")]
public interface IWorkspaceIndexRebuildHandler : IJsonRpcRequestHandler<WorkspaceIndexRebuildRequest, WorkspaceIndexStatusResponse>
{
}

/// <summary>查询当前索引状态，用于客户端显示已索引数量、未完成与错误状态</summary>
public sealed class WorkspaceIndexStatusHandler(
    WorkspaceIndex workspaceIndex,
    WorkspaceInitializationGate initializationGate) : IWorkspaceIndexStatusHandler
{
    public async Task<WorkspaceIndexStatusResponse> Handle(
        WorkspaceIndexStatusRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await initializationGate.WaitAsync(cancellationToken);
        return ToResponse(workspaceIndex.GetStatus());
    }

    internal static WorkspaceIndexStatusResponse ToResponse(WorkspaceIndexStatus status)
    {
        return new WorkspaceIndexStatusResponse
        {
            Roots = status.Roots.ToList(),
            FileBudget = status.FileBudget,
            DiskFileCount = status.DiskFileCount,
            OpenDocumentCount = status.OpenDocumentCount,
            IndexedFileCount = status.IndexedFileCount,
            BrokenFileCount = status.BrokenFileCount,
            InstalledPackageCount = status.InstalledPackageCount,
            IsTruncated = status.IsTruncated,
            HasScanErrors = status.HasScanErrors,
            IsComplete = status.IsComplete,
            LastScanUtc = status.LastScanUtc
        };
    }
}

/// <summary>预算用尽后追加索引范围</summary>
public sealed class WorkspaceIndexContinueHandler(
    WorkspaceIndex workspaceIndex,
    WorkspaceInitializationGate initializationGate) : IWorkspaceIndexContinueHandler
{
    public async Task<WorkspaceIndexStatusResponse> Handle(
        WorkspaceIndexContinueRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await initializationGate.WaitAsync(cancellationToken);
        var additional = request.AdditionalFiles < 1 ? 500 : request.AdditionalFiles;
        return WorkspaceIndexStatusHandler.ToResponse(workspaceIndex.ContinueIndexing(additional));
    }
}

/// <summary>清空缓存并重建索引</summary>
public sealed class WorkspaceIndexRebuildHandler(
    WorkspaceIndex workspaceIndex,
    WorkspaceInitializationGate initializationGate) : IWorkspaceIndexRebuildHandler
{
    public async Task<WorkspaceIndexStatusResponse> Handle(
        WorkspaceIndexRebuildRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await initializationGate.WaitAsync(cancellationToken);
        return WorkspaceIndexStatusHandler.ToResponse(workspaceIndex.RebuildIndex());
    }
}
