using System.Globalization;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Error.Enhanced;

public sealed record ErrorTypeDescriptor(
    string Name,
    Type? ClrType,
    string DefaultCode,
    bool Constructible,
    string? Parent = null,
    bool HasHttpStatus = false,
    bool HasAggregateErrors = false,
    bool Subclassable = true);

public static class LangErrorTypes
{
    public const string ExceptionName = "Exception";
    public const string RuntimeErrorName = "RuntimeError";
    public const string AggregateErrorName = "AggregateError";
    public const string HttpErrorName = "HttpError";

    private static readonly ErrorTypeDescriptor[] Descriptors =
    [
        new(ExceptionName, typeof(Old8Exception), "EXCEPTION_ERROR", false),
        new("SemanticError", typeof(SemanticError), "SEMANTIC_ERROR", false, ExceptionName),
        new(RuntimeErrorName, typeof(RuntimeError), "RUNTIME_ERROR", true, ExceptionName),
        new("ValueError", typeof(ValueError), "VALUE_ERROR", true, RuntimeErrorName),
        new("TypeError", typeof(TypeError), "TYPE_ERROR", true, RuntimeErrorName),
        new("IndexError", typeof(IndexError), "INDEX_ERROR", true, RuntimeErrorName),
        new("KeyError", typeof(KeyError), "KEY_ERROR", true, RuntimeErrorName),
        new("ZeroDivisionError", typeof(ZeroDivisionError), "ZERO_DIVISION_ERROR", true, RuntimeErrorName),
        new("OverflowError", typeof(OverflowError), "OVERFLOW_ERROR", true, RuntimeErrorName),
        new("ArgumentError", typeof(ArgumentError), "ARGUMENT_ERROR", true, "SemanticError"),
        new("NameError", typeof(NameError), "NAME_ERROR", true, RuntimeErrorName),
        new("AttributeError", typeof(AttributeError), "ATTRIBUTE_ERROR", true, RuntimeErrorName),
        new("NullReferenceError", typeof(NullReferenceError), "NULL_REFERENCE_ERROR", true, RuntimeErrorName),
        new("InvalidOperationError", typeof(InvalidOperationError), "INVALID_OPERATION_ERROR", true, RuntimeErrorName),
        new("NotImplementedError", typeof(NotImplementedError), "NOT_IMPLEMENTED_ERROR", true, RuntimeErrorName),
        new("AssertionError", typeof(AssertionError), "ASSERTION_ERROR", true, RuntimeErrorName),
        new("ImportError", typeof(ImportError), "IMPORT_ERROR", true, RuntimeErrorName),
        new("DuplicateNameError", typeof(DuplicateNameError), "DUPLICATE_NAME_ERROR", false, RuntimeErrorName),
        new("VmUnsupportedError", typeof(VmUnsupportedError), "VM_UNSUPPORTED_ERROR", false, RuntimeErrorName),
        new("ModeUnsupportedError", typeof(ModeUnsupportedError), "MODE_UNSUPPORTED_ERROR", false, RuntimeErrorName),
        new("IOError", typeof(IOError), "IO_ERROR", true, RuntimeErrorName),
        new("FileNotFoundError", typeof(FileNotFoundError), "FILE_NOT_FOUND_ERROR", true, RuntimeErrorName),
        new("PermissionError", typeof(PermissionError), "PERMISSION_ERROR", true, RuntimeErrorName),
        new("NetworkError", typeof(NetworkError), "NETWORK_ERROR", true, "IOError"),
        new("ConnectionError", typeof(ConnectionError), "CONNECTION_ERROR", true, "NetworkError"),
        new(HttpErrorName, typeof(HttpError), "HTTP_ERROR", true, "NetworkError", HasHttpStatus: true),
        new("TimeoutError", typeof(TimeoutError), "TIMEOUT_ERROR", true, RuntimeErrorName),
        new("ConfigurationError", typeof(ConfigurationError), "CONFIGURATION_ERROR", true, RuntimeErrorName),
        new("StateError", typeof(StateError), "STATE_ERROR", true, RuntimeErrorName),
        new("OperationCancelledError", typeof(OperationCancelledError), "OPERATION_CANCELLED_ERROR", true, RuntimeErrorName),
        new(AggregateErrorName, typeof(LangErrorException), "AGGREGATE_ERROR", true, ExceptionName, HasAggregateErrors: true, Subclassable: false),
        new("FileReadError", typeof(FileReadError), "FILE_READ_ERROR", false, "IOError"),
        new("FileWriteError", typeof(FileWriteError), "FILE_WRITE_ERROR", false, "IOError"),
        new("ConnectionTimeoutError", typeof(ConnectionTimeoutError), "CONNECTION_TIMEOUT_ERROR", false, "NetworkError"),
        new("DnsResolutionError", typeof(DnsResolutionError), "DNS_RESOLUTION_ERROR", false, "NetworkError"),
        new("SocketError", typeof(SocketError), "SOCKET_ERROR", false, "NetworkError"),
        new("RecursionError", typeof(RecursionError), "RECURSION_ERROR", false, RuntimeErrorName),
        new("OutOfMemoryError", typeof(OutOfMemoryError), "OUT_OF_MEMORY_ERROR", false, RuntimeErrorName),
        new("FieldNotDeclaredError", typeof(FieldNotDeclaredError), "FIELD_NOT_DECLARED_ERROR", false, RuntimeErrorName),
        new("VariableDeletedError", typeof(VariableDeletedError), "VARIABLE_DELETED_ERROR", false, RuntimeErrorName),
        new("CastError", typeof(CastError), "CAST_ERROR", false, RuntimeErrorName),
        new("UnsupportedOperationError", typeof(UnsupportedOperationError), "UNSUPPORTED_OPERATION_ERROR", false, RuntimeErrorName),
        new("ContractViolationError", typeof(ContractViolationError), "RUNTIME_ERROR", false, RuntimeErrorName),
        new("PreconditionError", typeof(PreconditionError), "PRECONDITION_ERROR", false, "ContractViolationError"),
        new("PostconditionError", typeof(PostconditionError), "POSTCONDITION_ERROR", false, "ContractViolationError"),
        new("InvariantError", typeof(InvariantError), "INVARIANT_ERROR", false, "ContractViolationError"),
        new("TypeInferenceError", typeof(TypeInferenceError), "TYPE_INFERENCE_ERROR", false, RuntimeErrorName),
        new("TypeConstraintError", typeof(TypeConstraintError), "TYPE_CONSTRAINT_ERROR", false, RuntimeErrorName),
        new("RangeError", typeof(RangeError), "RANGE_ERROR", false, RuntimeErrorName),
        new("ValidationError", typeof(ValidationError), "VALIDATION_ERROR", false, RuntimeErrorName),
        new("EnvironmentError", typeof(EnvironmentError), "ENVIRONMENT_ERROR", false, RuntimeErrorName),
        new("FormatError", typeof(FormatError), "FORMAT_ERROR", false, "SemanticError"),
        new("ClassNotFoundError", typeof(ClassNotFoundError), "CLASS_NOT_FOUND_ERROR", false, RuntimeErrorName),
        new("MethodNotFoundError", typeof(MethodNotFoundError), "METHOD_NOT_FOUND_ERROR", false, RuntimeErrorName),
        new("ConstructorError", typeof(ConstructorError), "CONSTRUCTOR_ERROR", false, RuntimeErrorName),
        new("AccessViolationError", typeof(AccessViolationError), "ACCESS_VIOLATION_ERROR", false, RuntimeErrorName),
        new("StaticMemberError", typeof(StaticMemberError), "STATIC_MEMBER_ERROR", false, RuntimeErrorName),
        new("InstanceMemberError", typeof(InstanceMemberError), "INSTANCE_MEMBER_ERROR", false, RuntimeErrorName),
        new("ConcurrencyError", typeof(ConcurrencyError), "CONCURRENCY_ERROR", false, RuntimeErrorName),
        new("DeadlockError", typeof(DeadlockError), "DEADLOCK_ERROR", false, "ConcurrencyError"),
        new("ChannelClosedError", typeof(ChannelClosedError), "CHANNEL_CLOSED_ERROR", false, "ConcurrencyError"),
        new("ChannelFullError", typeof(ChannelFullError), "CHANNEL_FULL_ERROR", false, "ConcurrencyError"),
        new("LockAcquisitionError", typeof(LockAcquisitionError), "LOCK_ACQUISITION_ERROR", false, "ConcurrencyError"),
        new("ResourceDisposedError", typeof(ResourceDisposedError), "RESOURCE_DISPOSED_ERROR", false, "ConcurrencyError"),
        new("TaskFaultError", typeof(TaskFaultError), "RUNTIME_ERROR", false, RuntimeErrorName),
        new("StopIterationError", typeof(StopIterationError), "STOP_ITERATION_ERROR", false, RuntimeErrorName),
        new("EncodingError", typeof(EncodingError), "ENCODING_ERROR", false, RuntimeErrorName),
        new("DecodeError", typeof(DecodeError), "DECODE_ERROR", false, RuntimeErrorName),
        new("JsonParseError", typeof(JsonParseError), "JSON_PARSE_ERROR", false, RuntimeErrorName),
        new("RegexError", typeof(RegexError), "REGEX_ERROR", false, RuntimeErrorName),
        new("SerializationError", typeof(SerializationError), "SERIALIZATION_ERROR", false, RuntimeErrorName),
        new("DeserializationError", typeof(DeserializationError), "DESERIALIZATION_ERROR", false, RuntimeErrorName),
        new("CustomError", typeof(CustomError), "RUNTIME_ERROR", false, RuntimeErrorName),
    ];

    private static readonly Dictionary<string, ErrorTypeDescriptor> ByName =
        Descriptors.ToDictionary(d => d.Name, StringComparer.Ordinal);

    private static readonly Dictionary<Type, ErrorTypeDescriptor> ByClrType =
        Descriptors.Where(d => d.ClrType is not null)
            .GroupBy(d => d.ClrType!)
            .ToDictionary(g => g.Key, g => g.First());

    private static readonly HashSet<string> LegacyCatchableEngineOnly = new(StringComparer.Ordinal)
    {
        "Old8Exception", "Exception"
    };

    public static IReadOnlyList<ErrorTypeDescriptor> All => Descriptors;

    public static bool TryGet(string name, out ErrorTypeDescriptor descriptor)
    {
        if (ByName.TryGetValue(name, out var found))
        {
            descriptor = found;
            return true;
        }

        descriptor = null!;
        return false;
    }

    public static bool IsBuiltinTypeName(string name) => ByName.ContainsKey(name);

    public static bool IsConstructible(string name) =>
        TryGet(name, out var descriptor) && descriptor.Constructible;

    /// <summary>是否可作为业务异常声明的内置错误父类。AggregateError 只构造、不可被继承。</summary>
    public static bool IsSubclassable(string name) =>
        TryGet(name, out var descriptor) && descriptor.Constructible && descriptor.Subclassable;

    public static string GetDefaultCode(string name) =>
        TryGet(name, out var descriptor) ? descriptor.DefaultCode : "RUNTIME_ERROR";

    public static ErrorTypeDescriptor DescribeException(Old8Exception exception)
    {
        if (exception is LangErrorException language)
        {
            return GetOrCreateDynamic(language.TypeName, "RUNTIME_ERROR");
        }

        if (ByClrType.TryGetValue(exception.GetType(), out var descriptor))
            return descriptor;

        for (var type = exception.GetType().BaseType; type is not null; type = type.BaseType)
        {
            if (ByClrType.TryGetValue(type, out descriptor))
            {
                return new ErrorTypeDescriptor(exception.GetType().Name, exception.GetType(),
                    exception.ErrorCode, false, descriptor.Name);
            }
        }

        return new ErrorTypeDescriptor(exception.GetType().Name, exception.GetType(),
            exception.ErrorCode, false, ExceptionName);
    }

    private static readonly Dictionary<string, ErrorTypeDescriptor> DynamicDescriptors = new(StringComparer.Ordinal);

    public static ErrorTypeDescriptor GetOrCreateDynamic(string name, string defaultCode, string parent = "Exception")
    {
        lock (DynamicDescriptors)
        {
            if (ByName.TryGetValue(name, out var builtin))
                return builtin;
            if (DynamicDescriptors.TryGetValue(name, out var existing))
                return existing;
            var created = new ErrorTypeDescriptor(name, null, defaultCode, true, parent);
            DynamicDescriptors[name] = created;
            return created;
        }
    }

    public static string GetParentName(ErrorTypeDescriptor descriptor)
    {
        if (descriptor.Name == ExceptionName)
            return string.Empty;
        if (descriptor.Parent is not null)
            return descriptor.Parent;
        if (descriptor.ClrType is { } clr && clr.BaseType is { } baseType && baseType != typeof(object))
        {
            if (clr == typeof(Old8Exception))
                return ExceptionName;
            if (ByClrType.TryGetValue(baseType, out var baseDescriptor))
                return baseDescriptor.Name;
            if (baseType == typeof(Exception))
                return ExceptionName;
        }

        return descriptor.Name == ExceptionName ? string.Empty : ExceptionName;
    }

    public static bool IsSameOrSubtype(string typeName, string expectedType)
    {
        if (string.Equals(typeName, expectedType, StringComparison.Ordinal))
            return true;
        if (expectedType is ExceptionName or "Old8Exception")
            return true;

        var current = typeName;
        var guard = 0;
        while (!string.IsNullOrEmpty(current) && guard++ < 64)
        {
            if (string.Equals(current, expectedType, StringComparison.Ordinal))
                return true;
            if (!TryGetDescriptor(current, out var descriptor))
                break;
            var parent = GetParentName(descriptor);
            if (string.Equals(parent, current, StringComparison.Ordinal))
                break;
            current = parent;
        }

        return false;
    }

    public static bool TryGetDescriptor(string name, out ErrorTypeDescriptor descriptor)
    {
        if (TryGet(name, out descriptor))
            return true;
        lock (DynamicDescriptors)
        {
            return DynamicDescriptors.TryGetValue(name, out descriptor!);
        }
    }

    public static bool IsLegacyCatchAll(string expectedType) =>
        LegacyCatchableEngineOnly.Contains(expectedType);
}

public sealed class LangErrorBody
{
    public string TypeName { get; }
    public string Message { get; }
    public string FullMessage { get; }
    public string ErrorCode { get; set; }
    public int? HttpStatusCode { get; set; }
    public object? RawValue { get; }
    public bool HasRawValue { get; }
    public bool IsNative { get; }
    public Old8Exception? NativeException { get; }
    public object? BusinessInstance { get; set; }
    public LangErrorBody? Cause { get; set; }
    public LangErrorBody? Context { get; set; }
    public bool SuppressImplicitContext { get; set; }
    public List<LangErrorBody> Errors { get; } = [];

    /// <summary>与 <see cref="Errors"/> 按下标对应的原始抛出记录，保持同一主体多槽位互不覆盖。</summary>
    public List<LangThrowRecord?> MemberRecords { get; } = [];

    public void AddError(LangErrorBody body, LangThrowRecord? record = null)
    {
        Errors.Add(body);
        MemberRecords.Add(record);
    }

    public CapturedLangError GetMemberCapture(int index)
    {
        var body = Errors[index];
        var record = index < MemberRecords.Count ? MemberRecords[index] : null;
        return new CapturedLangError(body, record);
    }

    public List<CapturedLangError> GetMemberCaptures()
    {
        var result = new List<CapturedLangError>(Errors.Count);
        for (var i = 0; i < Errors.Count; i++)
            result.Add(GetMemberCapture(i));
        return result;
    }

    public List<string> Notes { get; } = [];
    private object? _dataView;
    public object GetOrCreateDataView(Func<object> factory)
    {
        lock (this)
        {
            return _dataView ??= factory();
        }
    }
    public bool HasData => _dataView is not null;
    public List<LangErrorFrame>? CapturedFrames { get; set; }
    public string? Suggestion { get; set; }

    /// <summary>契约违例所属函数/类型限定名；非契约错误为 null。</summary>
    public string? ContractOwner { get; init; }

    /// <summary>契约违例失败子句序号（1 起始）；非契约错误为 null。</summary>
    public int? ClauseIndex { get; init; }

    /// <summary>契约违例失败子句谓词文本；非契约错误为 null。</summary>
    public string? ClauseText { get; init; }

    /// <summary>契约违例可获得调用位置；无调用位置或非契约错误为 null。</summary>
    public SourcePosition? CallPosition { get; init; }

    public bool IsAggregate => TypeName == LangErrorTypes.AggregateErrorName;

    public LangErrorBody(string typeName, string message, string errorCode,
        object? rawValue = null, bool hasRawValue = false, Old8Exception? nativeException = null,
        int? httpStatusCode = null, object? businessInstance = null,
        string? contractOwner = null, int? clauseIndex = null, string? clauseText = null,
        SourcePosition? callPosition = null)
    {
        TypeName = typeName;
        FullMessage = message;
        Message = LangErrorRuntime.FirstLine(message);
        ErrorCode = errorCode;
        RawValue = rawValue;
        HasRawValue = hasRawValue;
        NativeException = nativeException;
        IsNative = nativeException is not null;
        HttpStatusCode = httpStatusCode;
        BusinessInstance = businessInstance;
        Suggestion = nativeException?.Suggestion;
        ContractOwner = contractOwner;
        ClauseIndex = clauseIndex;
        ClauseText = clauseText;
        CallPosition = callPosition;
    }
}

public sealed class LangErrorFrame
{
    public string? FunctionName { get; init; }
    public string? ClassName { get; init; }
    public string? ModuleName { get; init; }
    public string? FileName { get; init; }
    public int Line { get; init; }
    public int Column { get; init; }
    public bool IsAsync { get; init; }
}

public sealed class LangThrowRecord
{
    public Guid Id { get; } = Guid.NewGuid();
    public LangErrorBody Body { get; }
    public SourcePosition Position { get; set; }
    public List<LangErrorFrame> Frames { get; } = [];
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string RequestId { get; set; } = Guid.NewGuid().ToString();
    public LangThrowRecord? ExplicitCause { get; set; }
    public LangErrorBody? ExplicitCauseBody { get; set; }
    public LangThrowRecord? SuppressedNullCause { get; set; }
    public bool HasSuppressedNullCause { get; set; }
    public LangThrowRecord? Context { get; set; }
    public LangErrorBody? ContextBody { get; set; }
    public Old8Exception? SourceException { get; set; }
    public bool FramesCaptured { get; set; }

    public LangThrowRecord(LangErrorBody body)
    {
        Body = body;
    }
}

public sealed class CapturedLangError
{
    public LangErrorBody Body { get; }
    public LangThrowRecord? Record { get; set; }

    public CapturedLangError(LangErrorBody body, LangThrowRecord? record = null)
    {
        Body = body;
        Record = record;
    }
}

public sealed class LangErrorException : Old8Exception
{
    public LangErrorBody Body { get; }
    public string TypeName => Body.TypeName;
    public LangThrowRecord? ThrowRecord { get; set; }

    public LangErrorException(LangErrorBody body, SourcePosition position)
        : base(body.ErrorCode, body.Message, position, suggestion: body.Suggestion)
    {
        Body = body;
        CallStack = [];
    }
}

internal static class LangErrorRuntimeState
{
    public sealed class HandlerNode
    {
        public required object? Payload { get; init; }
        public required CapturedLangError Capture { get; init; }
        public int Depth { get; init; }
        public HandlerNode? Parent { get; init; }
    }

    public static readonly AsyncLocal<HandlerNode?> ActiveHandlers = new();
    public static readonly AsyncLocal<int> HostScopeDepth = new();

    public static readonly ConditionalWeakTable<Old8Exception, LangErrorBody> NativeBodies = new();
    public static readonly ConditionalWeakTable<Old8Exception, LangThrowRecord> NativeRecords = new();

}

public static class LangErrorRuntime
{
    public static LangErrorBody GetOrCreateBody(Old8Exception exception)
    {
        if (exception is LangErrorException language)
            return language.Body;

        var descriptor = LangErrorTypes.DescribeException(exception);
        return LangErrorRuntimeState.NativeBodies.GetValue(exception, ex =>
        {
            var violation = ex as ContractViolationError;
            return new LangErrorBody(
                descriptor.Name,
                FirstLine(ex.OriginalMessage),
                ex.ErrorCode,
                nativeException: ex,
                httpStatusCode: ex is HttpError http ? http.StatusCode : null,
                contractOwner: violation?.ContractOwner,
                clauseIndex: violation?.ClauseIndex,
                clauseText: violation?.ClauseText,
                callPosition: violation?.CallPosition);
        });
    }

    public static string FirstLine(string? message)
    {
        return FirstLineText(message);
    }

    internal static string FirstLineText(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return string.Empty;
        var lineEnd = message.IndexOf('\n');
        var line = lineEnd >= 0 ? message[..lineEnd] : message;
        return line.TrimEnd('\r');
    }

    public static LangThrowRecord CreateThrownRecord(LangErrorBody body, SourcePosition position,
        bool captureFrames = true)
    {
        var record = new LangThrowRecord(body)
        {
            Position = position,
        };
        if (captureFrames)
            PopulateFrames(record, body);
        return record;
    }

    private static void PopulateFrames(LangThrowRecord record, LangErrorBody body)
    {
        record.Frames.Clear();
        if (body.NativeException is { } native)
        {
            record.SourceException = native;
            record.Timestamp = native.Timestamp;
            record.RequestId = native.RequestId.ToString();
            if (record.Position.Line == 0 && record.Position.Column == 0 &&
                record.Position.FileName is null &&
                (native.Position.Line > 0 || native.Position.Column > 0 || native.Position.FileName is not null))
                record.Position = native.Position;
            for (var index = native.CallStack.Count - 1; index >= 0; index--)
            {
                if (native.CallStack[index].IsInternal)
                    continue;
                record.Frames.Add(ToLangFrame(native.CallStack[index]));
            }
        }
        else
        {
            record.Timestamp = DateTime.Now;
            record.RequestId = Guid.NewGuid().ToString();
            var frames = Old8Exception.CurrentCallStack;
            for (var index = frames.Count - 1; index >= 0; index--)
            {
                if (frames[index].IsInternal)
                    continue;
                record.Frames.Add(ToLangFrame(frames[index]));
            }
        }

        record.FramesCaptured = true;
    }

    private static LangErrorFrame ToLangFrame(CallStackFrame frame) => new()
    {
        FunctionName = frame.FunctionName,
        ClassName = frame.ClassName,
        ModuleName = frame.ModuleName,
        FileName = frame.Position.FileName,
        Line = frame.Position.Line,
        Column = frame.Position.Line > 0 ? frame.Position.Column + 1 : frame.Position.Column,
        IsAsync = frame.IsAsync,
    };

    public static CapturedLangError FromException(Old8Exception exception, bool ensureRecord = true)
    {
        if (exception is LangErrorException { ThrowRecord: { } existing } language && ensureRecord)
            return new CapturedLangError(language.Body, existing);

        var body = GetOrCreateBody(exception);
        LangThrowRecord? record = null;
        if (ensureRecord)
        {
            if (exception is LangErrorException { ThrowRecord: { } languageRecord })
                record = languageRecord;
            else
                record = LangErrorRuntimeState.NativeRecords.GetValue(exception, ex =>
                {
                    var created = new LangThrowRecord(GetOrCreateBody(ex));
                    PopulateFrames(created, GetOrCreateBody(ex));
                    return created;
                });
        }

        return new CapturedLangError(body, record);
    }

    /// <summary>
    /// 为一次显式抛出建立独立记录：位置与调用帧取当前 throw 点，不修改错误主体或旧引用。
    /// </summary>
    public static LangErrorException ThrowLanguageError(LangErrorBody body, SourcePosition position)
    {
        var record = new LangThrowRecord(body)
        {
            Position = position,
        };
        PopulateFrames(record, body);
        var exception = new LangErrorException(body, position)
        {
            ThrowRecord = record,
        };
        return exception;
    }

    public static object? CaptureHandlerSnapshot()
    {
        return LangErrorRuntimeState.ActiveHandlers.Value;
    }

    public static void RestoreHandlerSnapshot(object? snapshot)
    {
        LangErrorRuntimeState.ActiveHandlers.Value = snapshot as LangErrorRuntimeState.HandlerNode;
    }

    public static CapturedLangError? GetActiveHandlerCapture() =>
        LangErrorRuntimeState.ActiveHandlers.Value?.Capture;

    public static (object? Payload, CapturedLangError Capture)? GetActiveHandlerNode()
    {
        var node = LangErrorRuntimeState.ActiveHandlers.Value;
        return node is null ? null : (node.Payload, node.Capture);
    }

    public static object? GetActiveHandlerPayload() =>
        LangErrorRuntimeState.ActiveHandlers.Value?.Payload;

    private static bool IsSameHandledError(LangErrorBody body, object? payload)
    {
        var node = LangErrorRuntimeState.ActiveHandlers.Value;
        if (node is null)
            return false;
        if (ReferenceEquals(node.Capture.Body, body))
            return true;
        if (payload is ErrorLangValue error && ReferenceEquals(node.Capture.Body, error.Body))
            return true;
        if (BusinessErrorRuntime.GetState(payload) is not null &&
            ReferenceEquals(node.Payload, payload))
            return true;
        return PayloadMatches(node.Payload, payload);
    }

    /// <summary>为一次显式抛出挂接显式原因、抑制位和隐式处理上下文。</summary>
    public static void ApplyThrowLinks(LangThrowRecord record, object? thrownPayload,
        CapturedLangError? explicitCause, bool hasFrom, bool causeIsNull,
        LangThrowRecord? previousRecord = null)
    {
        if (hasFrom)
        {
            record.ExplicitCause = null;
            record.ExplicitCauseBody = null;
            record.HasSuppressedNullCause = false;
            if (causeIsNull)
                record.HasSuppressedNullCause = true;
            else if (explicitCause is not null)
            {
                record.ExplicitCause = explicitCause.Record;
                record.ExplicitCauseBody = explicitCause.Body;
            }
        }
        else
        {
            var inherited = previousRecord;
            var activeForInherit = LangErrorRuntimeState.ActiveHandlers.Value;
            if (inherited is null && activeForInherit is not null &&
                IsSameHandledError(record.Body, thrownPayload))
                inherited = activeForInherit.Capture.Record;
            if (inherited is not null)
            {
                record.ExplicitCause = inherited.ExplicitCause;
                record.ExplicitCauseBody = inherited.ExplicitCauseBody;
                record.HasSuppressedNullCause = inherited.HasSuppressedNullCause;
            }
        }

        var active = LangErrorRuntimeState.ActiveHandlers.Value;
        if (active is not null && !IsSameHandledError(record.Body, thrownPayload))
        {
            record.Context = active.Capture.Record;
            record.ContextBody = active.Capture.Body;
        }
    }

    public static CapturedLangError ResolveThrowCause(object? causeValue, SourcePosition position)
    {
        return WrapObject(causeValue, position);
    }

    public static CapturedLangError? GetExplicitCause(CapturedLangError capture)
    {
        if (capture.Record is { } record)
        {
            if (record.ExplicitCause is not null || record.ExplicitCauseBody is not null)
                return new CapturedLangError(record.ExplicitCauseBody ?? record.ExplicitCause!.Body,
                    record.ExplicitCause);
            if (record.HasSuppressedNullCause)
                return null;
            return capture.Body.Cause is { } legacyCause
                ? new CapturedLangError(legacyCause)
                : null;
        }

        return capture.Body.Cause is { } bodyCause
            ? new CapturedLangError(bodyCause)
            : null;
    }

    public static CapturedLangError? GetContextCause(CapturedLangError capture)
    {
        if (capture.Record is { } record)
        {
            if (record.Context is not null || record.ContextBody is not null)
                return new CapturedLangError(record.ContextBody ?? record.Context!.Body, record.Context);
            return capture.Body.Context is { } legacyContext
                ? new CapturedLangError(legacyContext)
                : null;
        }

        return capture.Body.Context is { } bodyContext
            ? new CapturedLangError(bodyContext)
            : null;
    }

    public static CapturedLangError? GetNextChainError(CapturedLangError capture, out bool viaExplicitCause,
        out bool truncated)
    {
        viaExplicitCause = false;
        truncated = false;
        if (capture.Record is { } record)
        {
            if (record.ExplicitCause is not null || record.ExplicitCauseBody is not null)
            {
                viaExplicitCause = true;
                return new CapturedLangError(record.ExplicitCauseBody ?? record.ExplicitCause!.Body,
                    record.ExplicitCause);
            }

            if (record.HasSuppressedNullCause)
                return null;

            if (record.Context is not null || record.ContextBody is not null)
                return new CapturedLangError(record.ContextBody ?? record.Context!.Body, record.Context);

            if (capture.Body.Cause is { } legacyCause)
            {
                viaExplicitCause = true;
                return new CapturedLangError(legacyCause);
            }

            if (!capture.Body.SuppressImplicitContext && capture.Body.Context is { } legacyContext)
                return new CapturedLangError(legacyContext);

            return null;
        }

        if (capture.Body.Cause is { } bodyCause)
        {
            viaExplicitCause = true;
            return new CapturedLangError(bodyCause);
        }

        if (!capture.Body.SuppressImplicitContext && capture.Body.Context is { } bodyContext)
            return new CapturedLangError(bodyContext);
        return null;
    }

    public static Exception CreateLanguageThrowException(LangValueType value, SourcePosition position,
        LangValueType? causeValue = null, bool hasFrom = false)
    {
        var causeIsNull = hasFrom && IsNullLike(causeValue);
        CapturedLangError? causeCapture = null;
        if (hasFrom && !causeIsNull)
            causeCapture = ResolveThrowCause(causeValue, position);

        switch (value)
        {
            case ErrorLangValue errorValue:
            {
                var previous = errorValue.Capture.Record;
                var exception = ThrowLanguageError(errorValue.Body, position);
                ApplyThrowLinks(exception.ThrowRecord!, errorValue, causeCapture, hasFrom, causeIsNull,
                    previous);
                return exception;
            }
            case { } business when BusinessErrorRuntime.GetState(business) is not null:
            {
                var previous = BusinessErrorRuntime.TryGetCapture(business)?.Record;
                var capture = BusinessErrorRuntime.CaptureForThrow(business, position);
                ApplyThrowLinks(capture.Record!, business, causeCapture, hasFrom, causeIsNull,
                    previous);
                return new LangThrownException(business, capture);
            }
            default:
            {
                var previous = FindActiveHandler(value)?.Record;
                var diagnostic = CreateRawThrowCapture(value, value, position);
                ApplyThrowLinks(diagnostic.Record!, value, causeCapture, hasFrom, causeIsNull,
                    previous);
                return new LangThrownException(value, diagnostic);
            }
        }
    }

    public static Exception CreateRethrowException(SourcePosition position)
    {
        var node = LangErrorRuntimeState.ActiveHandlers.Value;
        if (node is null)
            throw new InvalidOperationError(position, "当前没有可重抛的活跃异常处理器");
        var capture = node.Capture;
        var record = capture.Record;
        if (record is null)
        {
            record = CreateThrownRecord(capture.Body, position);
            capture = new CapturedLangError(capture.Body, record);
        }

        switch (node.Payload)
        {
            case ErrorLangValue:
            case LangErrorException:
            case Old8Exception:
            {
                var exception = new LangErrorException(capture.Body, record.Position)
                {
                    ThrowRecord = record,
                };
                foreach (var frame in record.Frames)
                {
                    exception.CallStack.Add(new CallStackFrame(frame.FunctionName ?? "<anonymous>",
                        new SourcePosition(frame.Line, Math.Max(0, frame.Column - 1), frame.FileName))
                    {
                        ClassName = frame.ClassName,
                        ModuleName = frame.ModuleName,
                        IsAsync = frame.IsAsync,
                    });
                }

                return exception;
            }
            case LangValueType languageValue:
                return new LangThrownException(languageValue, capture);
            case null:
                return new LangThrownException(new NullLangValue(position), capture);
            case { } payload when BusinessErrorRuntime.GetState(payload) is not null:
            {
                var display = new ErrorLangValue(capture.Body, record);
                return new LangThrownException(payload, display, capture);
            }
            default:
            {
                var display = IlValueBridge.Wrap(node.Payload);
                return new LangThrownException(node.Payload, display, capture);
            }
        }
    }

    public static CapturedLangError CreateRawThrowDiagnostic(LangValueType value, SourcePosition position)
    {
        return CreateRawThrowCapture(value, value, position);
    }

    public static CapturedLangError CreateRawThrowCapture(object? nativePayload, LangValueType? langPayload,
        SourcePosition position)
    {
        var body = CreateRawBody(langPayload, nativePayload);
        var record = new LangThrowRecord(body) { Position = position };
        PopulateFrames(record, body);
        return new CapturedLangError(body, record);
    }

    public static CapturedLangError CreateStandaloneCapture(object? payload, SourcePosition? position = null)
    {
        return CreateStandaloneWrap(payload, payload as LangValueType, position);
    }

    private static LangErrorBody CreateRawBody(LangValueType? value, object? nativeOverride = null)
    {
        var nativePayload = nativeOverride ?? (value is null ? null : ToNativePayload(value));
        var message = DescribeWrappedPayload(nativePayload, value);
        var rawValue = nativeOverride is not null ? nativeOverride : value;
        return new LangErrorBody(LangErrorTypes.RuntimeErrorName, message, "RUNTIME_ERROR",
            rawValue: rawValue, hasRawValue: true);
    }

    public static object? WrapForLanguage(object? value, SourcePosition position)
    {
        if (BusinessErrorRuntime.IsBusinessException(value))
            return value;
        switch (value)
        {
            case ErrorLangValue error:
                return error;
            case ExceptionWrapper wrapper:
                return wrapper;
            case Old8Exception old8:
                // 宿主/VM 错误对象本身就是语言可见错误，保持引用身份。
                return old8;
            case CapturedLangError captured:
                return new ErrorLangValue(captured.Body, captured.Record);
        }

        var result = WrapObject(value, position);
        return new ErrorLangValue(result.Body, result.Record);
    }

    public static bool IsInternalControlSignal(Exception exception)
    {
        while (exception is System.Reflection.TargetInvocationException { InnerException: { } inner })
            exception = inner;
        return exception is Old8Lang.AsyncGeneration.GeneratorAbortException;
    }

    public static bool IsInternalControlSignal(object? value) =>
        value is Exception exception && IsInternalControlSignal(exception);

    public static CapturedLangError FromException(Exception exception)
    {
        if (IsInternalControlSignal(exception))
        {
            while (exception is System.Reflection.TargetInvocationException { InnerException: { } signalInner })
                exception = signalInner;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception).Throw();
        }
        while (exception is System.Reflection.TargetInvocationException { InnerException: { } inner })
            exception = inner;
        if (exception is Old8Exception old8)
            return FromException(old8);
        var mapped = ExceptionWrapper.ToLanguageError(exception);
        if (mapped is Old8Exception mappedOld8)
            return FromException(mappedOld8);
        // 未映射的宿主异常保持宿主边界：沿用 CLR 类型名与原始消息，不冒充语言 RuntimeError。
        var hostBody = new LangErrorBody(exception.GetType().Name, exception.Message, "RUNTIME_ERROR",
            nativeException: null);
        return new CapturedLangError(hostBody, null);
    }

    public static CapturedLangError CaptureValue(LangValueType value)
    {
        return value switch
        {
            ErrorLangValue error => error.Capture,
            _ => WrapValue(value, null)
        };
    }

    public static CapturedLangError WrapObject(object? value, SourcePosition? position = null)
    {
        if (BusinessErrorRuntime.TryGetCapture(value) is { } businessCapture)
            return businessCapture;
        switch (value)
        {
            case CapturedLangError captured:
                return captured;
            case ErrorLangValue errorValue:
                return errorValue.Capture;
            case ExceptionWrapper wrapper:
                return wrapper.Capture;
            case Old8Exception old8:
                return FromException(old8);
            case LangErrorBody body:
                return new CapturedLangError(body);
            case LangThrowRecord record:
                return new CapturedLangError(record.Body, record);
            case NullLangValue nullValue:
                return WrapValue(nullValue, position);
        }

        if (FindActiveHandler(value) is { } active)
            return active;

        if (value is LangValueType langValue)
            return WrapValue(langValue, position);

        return AddHostValue(value, position);
    }

    public static CapturedLangError WrapValue(LangValueType value, SourcePosition? position)
    {
        if (value is ErrorLangValue error)
            return error.Capture;

        if (FindActiveHandler(value) is { } active)
            return active;

        return CreateStandaloneWrap(ToNativePayload(value), value, position);
    }

    public static CapturedLangError AddHostValue(object? value, SourcePosition? position)
    {
        if (FindActiveHandler(value) is { } active)
            return active;

        return CreateStandaloneWrap(value, value as LangValueType, position);
    }

    private static CapturedLangError? FindActiveHandler(object? payload)
    {
        var node = LangErrorRuntimeState.ActiveHandlers.Value;
        while (node is not null)
        {
            if (PayloadMatches(node.Payload, payload))
                return node.Capture;
            node = node.Parent;
        }

        return null;
    }

    public static bool PayloadMatches(object? stored, object? value)
    {
        if (IsNullLike(stored))
            return IsNullLike(value);
        if (IsNullLike(value))
            return false;

        if (stored is LangValueType storedLang && value is LangValueType valueLang)
            return LangValuePayloadEquals(storedLang, valueLang);
        if (stored is string storedString && value is StringLangValue valueString)
            return storedString == valueString.Value;
        if (stored is StringLangValue storedStringValue && value is string valueString2)
            return storedStringValue.Value == valueString2;

        if (stored is string or ValueType && value is string or ValueType)
        {
            if (stored.GetType() != value.GetType())
                return false;
            return Equals(stored, value);
        }

        return ReferenceEquals(stored, value);
    }

    public static bool IsNullLike(object? value) => value is null or NullLangValue;

    private static bool LangValuePayloadEquals(LangValueType left, LangValueType right)
    {
        if (ReferenceEquals(left, right))
            return true;
        if (left is ErrorLangValue)
            return false;

        return left.GetType() == right.GetType() && left.GetValue() is IComparable comparable
            ? left.GetValue() is var lv && right.GetValue() is var rv && Equals(lv, rv)
            : left.GetType() == right.GetType() && Equals(left.GetValue(), right.GetValue());
    }

    private static object? ToNativePayload(LangValueType value)
    {
        if (value is NullLangValue)
            return null;
        if (value is StringLangValue text)
            return text.Value;
        if (value is IntLangValue integer)
            return integer.Value;
        if (value is DoubleLangValue dbl)
            return dbl.Value;
        if (value is BoolLangValue boolean)
            return boolean.Value;
        if (value is CharLangValue character)
            return character.Value;
        return value;
    }

    private static CapturedLangError CreateStandaloneWrap(object? nativePayload, LangValueType? langPayload = null,
        SourcePosition? position = null)
    {
        var message = DescribeWrappedPayload(nativePayload, langPayload);
        var body = new LangErrorBody("RuntimeError", message, "RUNTIME_ERROR",
            rawValue: langPayload ?? nativePayload, hasRawValue: true);
        return new CapturedLangError(body, null);
    }

    private static string DescribeWrappedPayload(object? payload, LangValueType? langPayload)
    {
        if (payload is null && langPayload is null)
            return "null";
        if (payload is string text)
            return FirstLine(text);
        if (payload is bool boolean)
            return boolean ? "true" : "false";
        if (payload is int i)
            return i.ToString(CultureInfo.InvariantCulture);
        if (payload is long l)
            return l.ToString(CultureInfo.InvariantCulture);
        if (payload is double d)
            return d.ToString("R", CultureInfo.InvariantCulture);
        if (payload is char c)
            return c.ToString();

        if (langPayload is not null)
        {
            return langPayload switch
            {
                NullLangValue => "null",
                StringLangValue s => FirstLine(s.Value),
                BoolLangValue b => b.Value ? "true" : "false",
                IntLangValue iv => iv.Value.ToString(CultureInfo.InvariantCulture),
                DoubleLangValue dv => dv.Value.ToString("R", CultureInfo.InvariantCulture),
                CharLangValue cv => cv.Value.ToString(),
                _ => "<" + DescribeLanguageType(langPayload) + ">"
            };
        }

        if (payload is null)
            return "null";
        return "<" + Old8Lang.Runtime.VMReflectionHelper.DescribeValueType(payload) + ">";
    }

    private static string DescribeLanguageType(LangValueType value)
    {
        var name = value.TypeToString();
        const string nativeObjectPrefix = "NativeObject<";
        const string nativeTypePrefix = "NativeType<";
        if (name.StartsWith(nativeObjectPrefix, StringComparison.Ordinal) &&
            name.EndsWith('>') && name.Length > nativeObjectPrefix.Length + 1)
            return name[nativeObjectPrefix.Length..^1];
        if (name.StartsWith(nativeTypePrefix, StringComparison.Ordinal) &&
            name.EndsWith('>') && name.Length > nativeTypePrefix.Length + 1)
            return name[nativeTypePrefix.Length..^1];
        return name;
    }

    public static int GetHandlerDepth()
    {
        var depth = 0;
        var node = LangErrorRuntimeState.ActiveHandlers.Value;
        while (node is not null)
        {
            depth++;
            node = node.Parent;
        }

        return depth;
    }

    public static void PushHandler(object? payload, CapturedLangError capture)
    {
        var current = LangErrorRuntimeState.ActiveHandlers.Value;
        LangErrorRuntimeState.ActiveHandlers.Value = new LangErrorRuntimeState.HandlerNode
        {
            Payload = payload,
            Capture = capture,
            Depth = (current?.Depth ?? 0) + 1,
            Parent = current,
        };
    }

    public static void PushHandlerAtDepth(object? payload, CapturedLangError capture, int depth)
    {
        TrimHandlers(depth);
        var current = LangErrorRuntimeState.ActiveHandlers.Value;
        LangErrorRuntimeState.ActiveHandlers.Value = new LangErrorRuntimeState.HandlerNode
        {
            Payload = payload,
            Capture = capture,
            Depth = (current?.Depth ?? 0) + 1,
            Parent = current,
        };
    }

    public static void PopHandler()
    {
        var current = LangErrorRuntimeState.ActiveHandlers.Value;
        if (current is not null)
            LangErrorRuntimeState.ActiveHandlers.Value = current.Parent;
    }

    public static void TrimHandlers(int depth)
    {
        var current = LangErrorRuntimeState.ActiveHandlers.Value;
        while (current is not null && current.Depth > depth)
            current = current.Parent;
        LangErrorRuntimeState.ActiveHandlers.Value = current;
    }

    public static void ClearHandlers()
    {
        LangErrorRuntimeState.ActiveHandlers.Value = null;
    }

    /// <summary>
    /// 进入独立任务作用域：任务开始时看不到调用者的活跃处理器，退出时恢复当前上下文。
    /// </summary>
    public static IDisposable BeginTaskScope()
    {
        var previousHandlers = LangErrorRuntimeState.ActiveHandlers.Value;
        var previousHostDepth = LangErrorRuntimeState.HostScopeDepth.Value;
        if (previousHandlers is not null)
            LangErrorRuntimeState.ActiveHandlers.Value = null;
        if (previousHostDepth != 0)
            LangErrorRuntimeState.HostScopeDepth.Value = 0;
        return new TaskScopeLease(previousHandlers, previousHostDepth);
    }

    /// <summary>
    /// 进入语言函数作用域：Wrap 只在本次逻辑调用帧内由内向外查找活跃处理器，
    /// 不继承调用者的处理器；退出时恢复调用者上下文。
    /// </summary>
    public static IDisposable BeginFunctionScope()
    {
        var previous = LangErrorRuntimeState.ActiveHandlers.Value;
        if (previous is null)
            return NoopScope.Instance;
        LangErrorRuntimeState.ActiveHandlers.Value = null;
        return new HandlerScopeLease(previous);
    }

    /// <summary>
    /// 进入带语言调用帧的函数作用域：同时隔离处理器上下文并登记调用帧。
    /// </summary>
    public static IDisposable BeginFunctionScope(string functionName, SourcePosition position)
    {
        var previous = LangErrorRuntimeState.ActiveHandlers.Value;
        if (previous is not null)
            LangErrorRuntimeState.ActiveHandlers.Value = null;
        Old8Exception.PushCallStack(functionName, position);
        return new FunctionCallScopeLease(previous);
    }

    /// <summary>供 IL 发射使用的调用帧作用域入口。</summary>
    public static IDisposable BeginFunctionScope(string functionName, int line, int column, string? fileName)
    {
        return BeginFunctionScope(functionName, new SourcePosition(line, column,
            string.IsNullOrEmpty(fileName) ? null : fileName));
    }

    /// <summary>IL 异步状态机 MoveNext 进入时登记调用帧（不清理活跃处理器）。</summary>
    public static void PushAsyncFrame(string functionName, int line, int column, string? fileName)
    {
        Old8Exception.PushCallStack(functionName, new SourcePosition(line, column,
            string.IsNullOrEmpty(fileName) ? null : fileName), isAsync: true);
    }

    public static void PopAsyncFrame() => Old8Exception.PopCallStack();

    private sealed class HandlerScopeLease(LangErrorRuntimeState.HandlerNode? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            LangErrorRuntimeState.ActiveHandlers.Value = previous;
        }
    }

    /// <summary>无可恢复处理器上下文时复用的空作用域，避免逐次调用分配。</summary>
    private sealed class NoopScope : IDisposable
    {
        public static readonly NoopScope Instance = new();

        private NoopScope()
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class FunctionCallScopeLease(LangErrorRuntimeState.HandlerNode? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                LangErrorRuntimeState.ActiveHandlers.Value = previous;
            }
            finally
            {
                Old8Exception.PopCallStack();
            }
        }
    }

    private sealed class TaskScopeLease(
        LangErrorRuntimeState.HandlerNode? previousHandlers,
        int previousHostDepth) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            LangErrorRuntimeState.ActiveHandlers.Value = previousHandlers;
            LangErrorRuntimeState.HostScopeDepth.Value = previousHostDepth;
        }
    }

    public static void StartIsolatedStateMachine<TStateMachine>(
        ref System.Runtime.CompilerServices.AsyncTaskMethodBuilder<object> builder,
        ref TStateMachine stateMachine)
        where TStateMachine : System.Runtime.CompilerServices.IAsyncStateMachine
    {
        using (BeginTaskScope())
        {
            builder.Start(ref stateMachine);
        }
    }

    public static IDisposable BeginHostScope()
    {
        var depth = LangErrorRuntimeState.HostScopeDepth.Value;
        LangErrorRuntimeState.HostScopeDepth.Value = depth + 1;
        if (depth == 0)
            ClearHandlers();
        return new HostScopeLease(depth);
    }

    private sealed class HostScopeLease(int previousDepth) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            var current = LangErrorRuntimeState.HostScopeDepth.Value;
            if (current <= 1)
            {
                LangErrorRuntimeState.HostScopeDepth.Value = previousDepth;
                ClearHandlers();
            }
            else
            {
                LangErrorRuntimeState.HostScopeDepth.Value = current - 1;
            }
        }
    }

    public static CapturedLangError CaptureException(Exception exception, SourcePosition position)
    {
        if (IsInternalControlSignal(exception))
        {
            while (exception is System.Reflection.TargetInvocationException { InnerException: { } signalInner })
                exception = signalInner;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception).Throw();
        }
        while (exception is System.Reflection.TargetInvocationException { InnerException: { } inner })
            exception = inner;

        if (exception is LangThrownException thrown)
            return thrown.GetOrCreateDiagnostic(position);

        if (exception is Old8Exception old8)
            return FromException(old8);

        var mapped = ExceptionWrapper.ToLanguageError(exception);
        if (mapped is Old8Exception mappedOld8)
            return FromException(mappedOld8);

        // 未映射的宿主异常保持宿主边界：沿用 CLR 类型名与原始消息，不冒充语言 RuntimeError。
        var body = new LangErrorBody(exception.GetType().Name, FirstLine(exception.Message), "RUNTIME_ERROR");
        var record = new LangThrowRecord(body) { Position = position };
        PopulateFrames(record, body);
        return new CapturedLangError(body, record);
    }

    public static string DescribeValueType(object? value)
    {
        return value switch
        {
            null => "Null",
            NullLangValue => "Null",
            ErrorLangValue error => error.Type,
            ExceptionWrapper wrapper => wrapper.TypeName,
            Old8Exception old8 => LangErrorTypes.DescribeException(old8).Name,
            LangErrorBody body => body.TypeName,
            CapturedLangError captured => captured.Body.TypeName,
            LangValueType langValue => langValue.TypeToString(),
            _ when BusinessErrorRuntime.GetTypeName(value) is { } businessType => businessType,
            string => "String",
            int => "Int",
            long => "Int",
            double => "Double",
            bool => "Bool",
            char => "Char",
            _ => Old8Lang.Runtime.VMReflectionHelper.DescribeValueType(value),
        };
    }
}
