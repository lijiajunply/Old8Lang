using System.Text.Json.Nodes;
using Old8Lang.ModuleSystem.StandardLibrary;

namespace Old8Lang.Debugging;

/// <summary>
/// DAP 远程调试的双向路径映射：客户端（编辑器）本地根目录 ↔ 服务端（程序运行处）根目录。
/// 空映射时原样返回，因此本地调试无需额外配置。
/// </summary>
public sealed class PathMapper
{
    private readonly (string ClientRoot, string ServerRoot)[] _mappings;

    public PathMapper(IEnumerable<(string ClientRoot, string ServerRoot)> mappings)
    {
        _mappings = [.. mappings
            .Where(m => !string.IsNullOrWhiteSpace(m.ClientRoot) && !string.IsNullOrWhiteSpace(m.ServerRoot))
            .Select(m => (ClientRoot: TrimSeparators(m.ClientRoot), ServerRoot: TrimSeparators(m.ServerRoot)))
            .OrderByDescending(m => m.ClientRoot.Length)];
    }

    public static PathMapper Empty { get; } = new([]);

    public bool IsEmpty => _mappings.Length == 0;

    /// <summary>把客户端路径转换成服务端路径；无匹配时返回原路径。</summary>
    public string MapClientToServer(string path) => Map(path, toServer: true);

    /// <summary>把服务端路径转换成客户端路径；无匹配时返回原路径。</summary>
    public string MapServerToClient(string path) => Map(path, toServer: false);

    private string Map(string path, bool toServer)
    {
        if (string.IsNullOrWhiteSpace(path) || IsEmpty)
        {
            return path;
        }

        var normalized = path.Replace('\\', '/');
        foreach (var (clientRoot, serverRoot) in _mappings)
        {
            var from = toServer ? clientRoot : serverRoot;
            var to = toServer ? serverRoot : clientRoot;
            if (!normalized.StartsWith(from, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // 避免把 /root2 误判为 /root 的子路径
            if (normalized.Length > from.Length && normalized[from.Length] != '/')
            {
                continue;
            }

            var rest = normalized[from.Length..].TrimStart('/');
            var mapped = rest.Length == 0 ? to : to + "/" + rest;
            // 双向都保持正斜杠：客户端与服务端共享同一套路径字面量，Windows 盘符由 TrimSeparators 统一成 C:/。
            return mapped;
        }

        return path;
    }

    private static string TrimSeparators(string value) => value.Replace('\\', '/').TrimEnd('/');
}

/// <summary>DAP 行断点描述。</summary>
public sealed record DapBreakpointSpec(int Line, string? Condition = null, string? HitCondition = null,
    string? LogMessage = null);

/// <summary>DAP 函数入口断点描述。</summary>
public sealed record DapFunctionBreakpointSpec(string Name, string? Condition = null);

/// <summary>DAP 会话启动参数。</summary>
public sealed class DapLaunchOptions
{
    public required string ProgramPath { get; init; }
    public required string WorkingDirectory { get; init; }
    public bool StopOnEntry { get; init; }
    public bool NoDebug { get; init; }
    public string Mode { get; init; } = "vm";
    public PathMapper PathMapper { get; init; } = PathMapper.Empty;
    public StandardLibraryCatalog StandardLibraries { get; init; } = StandardLibraryCatalog.Empty;
    public JsonObject? RawArguments { get; init; }
}

/// <summary>DAP 暂停帧快照。</summary>
public sealed class DapPausedFrameSnapshot
{
    public required int FrameId { get; init; }
    public required string FunctionName { get; init; }
    public required string SourcePath { get; init; }
    public required int Line { get; init; }
    public required int Column { get; init; }
    public required string InstructionPointerReference { get; init; }
    public required Dictionary<string, object?> Locals { get; init; }
}

/// <summary>DAP 暂停状态快照。</summary>
public sealed class DapPausedSnapshot
{
    public required List<DapPausedFrameSnapshot> Frames { get; init; }
    public required Dictionary<string, object?> Globals { get; init; }
    public Dictionary<int, object?> ReferenceValues { get; } = new();
    public int NextReferenceId = 1000;
}

/// <summary>后端向前端输出协议帧的通道。</summary>
public interface IDapProtocolSink
{
    void SendSuccessResponse(int requestSeq, string command, JsonObject body);
    void SendErrorResponse(int requestSeq, string command, string message);
    void SendEvent(string eventName, JsonObject body);
    void SendOutputEvent(string category, string text);
}

/// <summary>单次调试会话的执行/暂停/检查后端。</summary>
public interface IDapSessionBackend : IDisposable
{
    /// <summary>执行模式标识（vm / interpreter）。</summary>
    string ExecutionMode { get; }

    /// <summary>在 launch/attach 阶段初始化会话（编译/解析目标程序，不开始执行）。</summary>
    void Launch(DapLaunchOptions options, IDapProtocolSink protocol);

    /// <summary>处理除 launch/attach/terminate/disconnect 外的 DAP 请求。</summary>
    void HandleRequest(int requestSeq, string command, JsonObject? args);

    /// <summary>中止并等待后台执行线程结束。</summary>
    void Stop();
}

/// <summary>调试会话被中止时在后台线程内抛出的控制流异常。</summary>
public sealed class DapAbortException : Exception;
