namespace Old8Lang.Tooling.Protocol;

/// <summary>
/// Worker 控制信封（单行 JSON / NDJSON）。
/// </summary>
public sealed record WorkerRequestEnvelope(
    string ProtocolVersion,
    string RequestId,
    string Method,
    string? PayloadJson = null);

/// <summary>
/// Worker 响应信封（单行 JSON / NDJSON）。
/// </summary>
public sealed record WorkerResponseEnvelope(
    string ProtocolVersion,
    string RequestId,
    bool Success,
    string? Error = null,
    string? PayloadJson = null);

/// <summary>
/// Worker Ping 响应。
/// </summary>
public sealed record WorkerPingResponseDto(
    string ProtocolVersion,
    int ProcessId,
    IReadOnlyList<string> Capabilities);

/// <summary>
/// Worker 取消请求。
/// </summary>
public sealed record WorkerCancelRequestDto(string TargetRequestId);

/// <summary>
/// 纯构建请求（只编译，绝不执行用户程序入口）。
/// </summary>
public sealed record BuildRequestDto(
    string RequestId,
    string EntryFilePath,
    string? RootDirectory,
    ExecutionMode Mode,
    IReadOnlyList<string> PreprocessorSymbols,
    string? EnvironmentName = null,
    IReadOnlyDictionary<string, string>? EnvironmentVariables = null,
    bool EnableTypeChecking = true,
    bool EnableTypeInference = true,
    string? ExportO8cPath = null,
    string? InputFingerprint = null);

/// <summary>
/// 纯构建结果与产物快照。
/// </summary>
public sealed record BuildResultDto(
    string ProtocolVersion,
    string BuildId,
    string RequestId,
    string InputFingerprint,
    ExecutionMode Mode,
    bool Success,
    string Status,
    string? Message,
    double ParseTimeMs,
    double CompileTimeMs,
    IReadOnlyList<ToolingDiagnosticDto> Diagnostics,
    IReadOnlyDictionary<string, string> SourceSnapshots,
    VmArtifactSnapshotDto? VmArtifact = null,
    IlArtifactSnapshotDto? IlArtifact = null,
    IReadOnlyList<string>? Capabilities = null);

/// <summary>
/// VM 字节码结构化快照。
/// </summary>
public sealed record VmArtifactSnapshotDto(
    string EntryFilePath,
    string? ExportedO8cPath,
    IReadOnlyList<VmFunctionDto> Functions,
    IReadOnlyList<VmConstantDto> Constants,
    IReadOnlyList<string> GlobalVariables,
    IReadOnlyList<string> Classes,
    int TotalInstructionCount);

/// <summary>
/// VM 函数字节码元数据与指令列表。
/// </summary>
public sealed record VmFunctionDto(
    string Name,
    IReadOnlyList<string> Parameters,
    int LocalCount,
    int MaxStackSize,
    bool IsAsync,
    bool IsGenerator,
    IReadOnlyList<VmInstructionDto> Instructions);

/// <summary>
/// VM 单条指令 DTO。
/// </summary>
public sealed record VmInstructionDto(
    int Index,
    string OpCode,
    string OperandDisplay,
    int? BranchTargetIndex,
    string? SourceFile,
    int SourceLine,
    int SourceColumn,
    bool HasSourceMapping);

/// <summary>
/// VM 常量池条目 DTO。
/// </summary>
public sealed record VmConstantDto(
    int Index,
    string TypeName,
    string ValueDisplay);

/// <summary>
/// .NET IL 结构化分析快照。
/// </summary>
public sealed record IlArtifactSnapshotDto(
    string EntryFilePath,
    string? EntryMethodName,
    IReadOnlyList<IlMethodDto> Methods,
    bool HasUnreadableMethods,
    IReadOnlyList<string> Notes);

/// <summary>
/// 单个已生成方法的 IL 快照。
/// </summary>
public sealed record IlMethodDto(
    string Name,
    string? DeclaringType,
    string Signature,
    bool IsEntryMethod,
    bool IsDynamicMethod,
    string IlReadStatus,
    string? DiagnosticMessage,
    int IlByteLength,
    IReadOnlyList<IlInstructionDto> Instructions);

/// <summary>
/// 单条 .NET IL 指令 DTO。
/// </summary>
public sealed record IlInstructionDto(
    int Offset,
    string OffsetHex,
    string OpCode,
    string OperandDisplay,
    IReadOnlyList<int> BranchTargets,
    string? SourceFile,
    int SourceLine,
    int SourceColumn,
    bool HasSourceMapping);
