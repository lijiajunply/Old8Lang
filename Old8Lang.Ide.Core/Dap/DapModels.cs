namespace Old8Lang.Ide.Core.Dap;

public sealed record DapCapabilities(
    bool SupportsConfigurationDoneRequest,
    bool SupportsFunctionBreakpoints,
    bool SupportsConditionalBreakpoints,
    bool SupportsHitConditionalBreakpoints,
    bool SupportsLogPoints,
    bool SupportsEvaluateForHovers,
    bool SupportsExceptionInfoRequest,
    bool SupportsDisassembleRequest,
    bool SupportsTerminateRequest,
    IReadOnlyList<DapExceptionFilter> ExceptionBreakpointFilters);

public sealed record DapExceptionFilter(
    string Filter,
    string Label,
    bool Default);

public sealed record DapSourceBreakpoint(
    int Line,
    string? Condition = null,
    string? HitCondition = null,
    string? LogMessage = null);

public sealed record DapBreakpointResult(
    int? Id,
    bool Verified,
    int? Line,
    string? Message);

public sealed record DapThread(int Id, string Name);

public sealed record DapStackFrame(
    int Id,
    string Name,
    string? SourcePath,
    string? SourceName,
    int SourceReference,
    int Line,
    int Column,
    string? InstructionPointerReference);

public sealed record DapScope(
    string Name,
    int VariablesReference,
    bool Expensive);

public sealed record DapVariable(
    string Name,
    string Value,
    string? Type,
    int VariablesReference);

public sealed record DapEvaluateResult(
    string Result,
    string? Type,
    int VariablesReference);

public sealed record DapExceptionInfo(
    string ExceptionId,
    string? Description,
    string BreakMode);

public sealed record DapDisassembledInstruction(
    string Address,
    string Instruction,
    int? Line,
    string? SourcePath);

public sealed record DapStoppedEvent(
    string Reason,
    int ThreadId,
    string? Description,
    string? Text);

public sealed record DapOutputEvent(
    string Category,
    string Output);

public sealed record DapPathMapping(
    string LocalRoot,
    string RemoteRoot);
