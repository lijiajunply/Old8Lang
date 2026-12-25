using System.Text.Json;
using System.Text.Json.Serialization;

namespace Old8Lang.Tooling.Protocol;

/// <summary>
/// Old8Lang 工具链协议常量与共享 JSON 序列化选项。
/// </summary>
public static class ToolingProtocolConstants
{
    public const string ProtocolVersion = "1.0";

    public const string LspAstMethod = "old8lang/ast";
    public const string LspUpdateDebugSnapshotMethod = "old8lang/updateDebugSnapshot";
    public const string LspWorkspaceTrustMethod = "old8lang/workspaceTrust";

    public const string WorkerPingMethod = "worker/ping";
    public const string WorkerBuildMethod = "worker/build";
    public const string WorkerCancelMethod = "worker/cancel";
    public const string WorkerShutdownMethod = "worker/shutdown";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}

/// <summary>
/// IDE 与工具链支持的执行/构建模式。
/// </summary>
public enum ExecutionMode
{
    Interpreter,
    Vm,
    Il
}

/// <summary>
/// 与 LSP 对齐的 UTF-16 零起始坐标。
/// </summary>
public sealed record SourcePointDto(int Line, int Character);

/// <summary>
/// 与 LSP 对齐的 UTF-16 零起始范围。
/// </summary>
public sealed record SourceRangeDto(SourcePointDto Start, SourcePointDto End);

/// <summary>
/// 统一源码位置表示：保留 1 起始行与 0 起始列用于展示，同时提供 0 起始 UTF-16 起点/可选范围用于编辑器跳转。
/// </summary>
public sealed record SourceLocationDto(
    string? FilePath,
    int Line,
    int Column,
    SourcePointDto Utf16Start,
    bool HasEndRange = false,
    SourceRangeDto? Utf16Range = null);

/// <summary>
/// 工具链统一诊断模型。
/// </summary>
public sealed record ToolingDiagnosticDto(
    string Severity,
    string Message,
    string? FilePath = null,
    int Line = 0,
    int Column = 0,
    int? EndLine = null,
    int? EndColumn = null,
    string? Source = null,
    string? Code = null);
