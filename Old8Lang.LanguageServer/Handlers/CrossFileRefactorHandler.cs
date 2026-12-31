using MediatR;
using OmniSharp.Extensions.JsonRpc;
using Old8Lang.LanguageServer.Services;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 统一跨文件重构 LSP Handler：暴露 old8lang/refactor/prepare、plan、planMoveFiles 协议簇。
/// </summary>
public sealed class CrossFileRefactorHandler(DocumentManager documentManager)
    : IJsonRpcRequestHandler<RefactorPrepareRequest, RefactorPrepareResponse>,
      IJsonRpcRequestHandler<RefactorPlanMoveFilesRequest, RefactorPlan>,
      IJsonRpcRequestHandler<RefactorPlanRequest, RefactorPlan>
{
    public Task<RefactorPrepareResponse> Handle(RefactorPrepareRequest request, CancellationToken cancellationToken)
    {
        var doc = documentManager.GetDocument(request.Uri);
        if (doc is null)
        {
            return Task.FromResult(new RefactorPrepareResponse(false, [], null, "文档未打开或尚未解析。"));
        }

        return Task.FromResult(new RefactorPrepareResponse(
            CanRefactor: true,
            AvailableKinds: ["rename", "changeSignature", "safeDelete", "moveSymbol", "moveFiles"],
            SymbolName: null,
            Reason: null));
    }

    public Task<RefactorPlan> Handle(RefactorPlanMoveFilesRequest request, CancellationToken cancellationToken)
    {
        var files = CollectWorkspaceFiles(request.WorkspaceRoot);
        var plan = MoveFilesRefactorPlanner.Plan(request.WorkspaceRoot, request.Moves, files);
        return Task.FromResult(plan);
    }

    public Task<RefactorPlan> Handle(RefactorPlanRequest request, CancellationToken cancellationToken)
    {
        var filePath = DocumentUriPaths.ToFilePath(request.Uri);
        var root = Path.GetDirectoryName(filePath) ?? Directory.GetCurrentDirectory();
        var files = CollectWorkspaceFiles(root);
        var symbol = request.NewName ?? "";

        var plan = request.Kind switch
        {
            "safeDelete" => SafeDeleteAndMoveSymbolPlanner.PlanSafeDelete(root, filePath, symbol, files),
            "moveSymbol" when !string.IsNullOrWhiteSpace(request.TargetFilePath) =>
                SafeDeleteAndMoveSymbolPlanner.PlanMoveSymbol(root, filePath, request.TargetFilePath!, symbol, files),
            _ => new RefactorPlan(
                Guid.NewGuid().ToString("N")[..8],
                request.Kind,
                $"重构预览 ({request.Kind})",
                true,
                null,
                [],
                [$"暂未匹配的重构类型：{request.Kind}"])
        };

        return Task.FromResult(plan);
    }

    private Dictionary<string, string> CollectWorkspaceFiles(string root)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(root))
        {
            foreach (var file in Directory.EnumerateFiles(root, "*.old8", SearchOption.AllDirectories))
            {
                try
                {
                    result[Path.GetFullPath(file)] = File.ReadAllText(file);
                }
                catch (IOException)
                {
                    // 文件可能被占用或瞬时不可读，重构索引跳过该文件。
                }
                catch (UnauthorizedAccessException)
                {
                    // 无权限读取的文件不纳入重构索引。
                }
            }
        }

        foreach (var (uri, doc) in documentManager.GetAllDocuments())
        {
            var path = DocumentUriPaths.ToFilePath(uri);
            if (!string.IsNullOrEmpty(path))
            {
                result[Path.GetFullPath(path)] = doc.Text;
            }
        }

        return result;
    }
}
