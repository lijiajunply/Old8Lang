using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Error.Enhanced;

/// <summary>
/// IL 与虚拟机后端共用的错误构造、抛出、处理器绑定和成员桥接入口。
/// </summary>
public static class LangErrorBridge
{
    private sealed class PendingThrow
    {
        public object? Payload;
        public required CapturedLangError Capture;
    }

    private sealed class PendingThrowPositionSlot
    {
        public object? Payload;
        public SourcePosition Position;
        public bool HasValue;
    }

    private static readonly AsyncLocal<PendingThrow?> PendingVmThrow = new();

    // VM 的 throw→catch 分发与异步任务收尾折叠都在抛出线程上同步完成，用线程静态槽复用，
    // 避免高抛出率下每次写 AsyncLocal（会分配执行上下文，破坏快路径零分配预算）。
    // 槽在消费/清除时释放载荷引用，线程结束后随线程回收。
    [ThreadStatic] private static PendingThrowPositionSlot? _pendingVmThrowPosition;

    /// <summary>记录快路径 throw 的源位置并原样返回载荷，供字节码在 Throw 前调用。</summary>
    public static object? NoteVmThrowPosition(object? payload, int line, int column, string? fileName)
    {
        NoteVmThrowPosition(payload, MakePosition(line, column, fileName));
        return payload;
    }

    /// <summary>记录快路径 throw 的指令位置（VM 分发侧调用，零分配）。</summary>
    public static void NoteVmThrowPosition(object? payload, SourcePosition position)
    {
        var slot = _pendingVmThrowPosition ??= new PendingThrowPositionSlot();
        slot.Payload = payload;
        slot.Position = position;
        slot.HasValue = true;
    }

    private static void ClearNotedPosition()
    {
        var slot = _pendingVmThrowPosition;
        if (slot is null)
            return;
        slot.Payload = null;
        slot.HasValue = false;
    }

    private static SourcePosition? TryConsumeNotedPosition(object? payload)
    {
        var slot = _pendingVmThrowPosition;
        if (slot is null || !slot.HasValue || !LangErrorRuntime.PayloadMatches(slot.Payload, payload))
            return null;
        var position = slot.Position;
        slot.Payload = null;
        slot.HasValue = false;
        return position;
    }

    /// <summary>
    /// 异步任务收尾：把本线程登记的快路径抛出点并入载荷。
    /// 异步函数体在独立线程执行，AsyncLocal 登记不会跟随异常回到等待方线程，
    /// 必须在任务线程退出前消费，否则跨任务捕获到的错误会丢失 throw 行号。
    /// </summary>
    public static void FoldPendingVmThrowPosition(ErrorLangValue error)
    {
        // 裸重抛已在任务线程上留下重抛点登记；已有抛出位置时保持原记录，
        // 不能把原始 throw 行号与帧替换成重抛行。
        if (error.Record is { Position.Line: > 0 })
            return;

        if (TryConsumeNotedPosition(error) is { } position)
        {
            error.AttachRecord(LangErrorRuntime.CreateThrownRecord(error.Body, position,
                captureFrames: false));
        }
    }

    /// <summary>发射进入语言函数处理器作用域并返回保存租约的局部变量。</summary>
    public static LocalBuilder EmitBeginFunctionScope(ILGenerator generator)
    {
        var scopeLocal = generator.DeclareLocal(typeof(IDisposable));
        generator.Emit(OpCodes.Call,
            typeof(LangErrorRuntime).GetMethod(nameof(LangErrorRuntime.BeginFunctionScope),
                Type.EmptyTypes)!);
        generator.Emit(OpCodes.Stloc, scopeLocal);
        return scopeLocal;
    }

    /// <summary>发射带语言调用帧登记的处理器作用域入口。</summary>
    public static LocalBuilder EmitBeginFunctionScope(ILGenerator generator, string functionName,
        SourcePosition position)
    {
        var scopeLocal = generator.DeclareLocal(typeof(IDisposable));
        generator.Emit(OpCodes.Ldstr, functionName);
        generator.Emit(OpCodes.Ldc_I4, position.Line);
        generator.Emit(OpCodes.Ldc_I4, position.Column);
        if (string.IsNullOrEmpty(position.FileName))
            generator.Emit(OpCodes.Ldnull);
        else
            generator.Emit(OpCodes.Ldstr, position.FileName!);
        generator.Emit(OpCodes.Call,
            typeof(LangErrorRuntime).GetMethod(nameof(LangErrorRuntime.BeginFunctionScope),
                [typeof(string), typeof(int), typeof(int), typeof(string)])!);
        generator.Emit(OpCodes.Stloc, scopeLocal);
        return scopeLocal;
    }

    /// <summary>在函数 finally 中释放处理器作用域租约。</summary>
    public static void EmitDisposeFunctionScope(ILGenerator generator, LocalBuilder scopeLocal)
    {
        generator.Emit(OpCodes.Ldloc, scopeLocal);
        generator.Emit(OpCodes.Callvirt, typeof(IDisposable).GetMethod(nameof(IDisposable.Dispose))!);
    }

    public static bool IsUserShadowed(LocalManager local, string name)
    {
        if (local.DelegateVar.ContainsKey(name) ||
            local.LocalDelegateTypes.ContainsKey(name) ||
            local.FuncParameters.ContainsKey(name) ||
            local.HasLocalBinding(name) ||
            local.ClassVar.ContainsKey(name) ||
            local.GenericFunctions.ContainsKey(name))
            return true;

        var prefix = $"{name}$";
        foreach (var key in local.DelegateVar.Keys)
            if (key.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        foreach (var key in local.FuncParameters.Keys)
            if (key.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        return false;
    }

    public static SourcePosition MakePosition(int line, int column, string? fileName) =>
        new(line, column, string.IsNullOrEmpty(fileName) ? null : fileName);

    public static object ConstructFromArgs(string typeName, object?[]? positional,
        string?[]? namedNames, object?[]? namedValues, int line, int column, string? fileName)
    {
        return ConstructFromArgs(typeName, positional, namedNames, namedValues,
            MakePosition(line, column, fileName));
    }

    public static object ConstructFromArgs(string typeName, object?[]? positional,
        string?[]? namedNames, object?[]? namedValues, SourcePosition position)
    {
        var values = positional ?? [];
        var names = namedNames ?? [];
        var named = new List<KeyValuePair<string, object?>>(names.Length);
        for (var i = 0; i < names.Length; i++)
        {
            var value = namedValues is not null && i < namedValues.Length ? namedValues[i] : null;
            named.Add(new KeyValuePair<string, object?>(names[i] ?? string.Empty, value));
        }

        var body = LangErrorFactory.Create(typeName, values, named, position);
        return new ErrorLangValue(body);
    }

    public static object? InvokeStaticFromArgs(string owner, string method, object?[]? positional,
        string?[]? namedNames, object?[]? namedValues, int line, int column, string? fileName)
    {
        return InvokeStaticFromArgs(owner, method, positional, namedNames, namedValues,
            MakePosition(line, column, fileName));
    }

    public static object? InvokeStaticFromArgs(string owner, string method, object?[]? positional,
        string?[]? namedNames, object?[]? namedValues, SourcePosition position)
    {
        var values = positional ?? [];
        var names = namedNames ?? [];
        var named = new List<KeyValuePair<string, object?>>(names.Length);
        for (var i = 0; i < names.Length; i++)
        {
            var value = namedValues is not null && i < namedValues.Length ? namedValues[i] : null;
            named.Add(new KeyValuePair<string, object?>(names[i] ?? string.Empty, value));
        }

        return LangErrorStaticApi.Invoke(owner, method, values, named, position);
    }

    public static Exception CreateThrowException(object? value, int line, int column, string? fileName)
    {
        return CreateThrowException(value, MakePosition(line, column, fileName));
    }

    public static Exception CreateThrowException(object? value, SourcePosition position)
    {
        return CreateThrowException(value, null, false, position);
    }

    public static Exception CreateThrowException(object? value, object? cause, bool hasFrom,
        int line, int column, string? fileName)
    {
        return CreateThrowException(value, cause, hasFrom, MakePosition(line, column, fileName));
    }

    public static Exception CreateThrowException(object? value, object? cause, bool hasFrom,
        SourcePosition position)
    {
        var causeIsNull = hasFrom && LangErrorRuntime.IsNullLike(cause);
        var causeCapture = hasFrom && !causeIsNull
            ? LangErrorRuntime.ResolveThrowCause(cause, position)
            : null;

        Exception exception;
        LangThrowRecord? record = null;
        LangThrowRecord? previousRecord = null;
        object? thrownPayload = value;
        switch (value)
        {
            case ErrorLangValue error:
            {
                previousRecord = error.Capture.Record;
                var languageException = LangErrorRuntime.ThrowLanguageError(error.Body, position);
                record = languageException.ThrowRecord;
                exception = languageException;
                break;
            }
            case LangErrorException languageError:
            {
                previousRecord = languageError.ThrowRecord;
                var languageException = LangErrorRuntime.ThrowLanguageError(languageError.Body, position);
                record = languageException.ThrowRecord;
                exception = languageException;
                break;
            }
            case Old8Exception old8:
            {
                previousRecord = LangErrorRuntime.FromException(old8).Record;
                var languageException = LangErrorRuntime.ThrowLanguageError(
                    LangErrorRuntime.GetOrCreateBody(old8), position);
                record = languageException.ThrowRecord;
                exception = languageException;
                break;
            }
            case ExceptionWrapper wrapper:
                return wrapper.Exception;
            case LangThrownException thrown:
                return thrown;
            case Exception hostException:
                return hostException;
            case { } business when BusinessErrorRuntime.GetState(business) is not null:
            {
                previousRecord = BusinessErrorRuntime.TryGetCapture(business)?.Record;
                var capture = BusinessErrorRuntime.CaptureForThrow(business, position);
                record = capture.Record;
                exception = new LangThrownException(business,
                    new ErrorLangValue(capture.Body, capture.Record), capture);
                break;
            }
            case LangValueType languageValue:
            {
                if (languageValue is ErrorLangValue typedError)
                {
                    previousRecord = typedError.Capture.Record;
                    var languageException = LangErrorRuntime.ThrowLanguageError(typedError.Body, position);
                    record = languageException.ThrowRecord;
                    exception = languageException;
                    break;
                }

                var diagnostic = LangErrorRuntime.CreateRawThrowCapture(
                    value is NullLangValue ? null : languageValue, languageValue, position);
                record = diagnostic.Record;
                exception = new LangThrownException(value, languageValue, diagnostic);
                break;
            }
            default:
            {
                var display = value is null ? new NullLangValue(position) : IlValueBridge.Wrap(value);
                if (display is ErrorLangValue typedError)
                {
                    previousRecord = typedError.Capture.Record;
                    var languageException = LangErrorRuntime.ThrowLanguageError(typedError.Body, position);
                    record = languageException.ThrowRecord;
                    exception = languageException;
                    break;
                }
                var diagnostic = LangErrorRuntime.CreateRawThrowCapture(value, display, position);
                record = diagnostic.Record;
                exception = new LangThrownException(value, display, diagnostic);
                break;
            }
        }

        if (record is not null)
            LangErrorRuntime.ApplyThrowLinks(record, thrownPayload, causeCapture, hasFrom, causeIsNull,
                previousRecord);
        return exception;
    }

    public static Exception CreateRethrowException(int line, int column, string? fileName)
    {
        return LangErrorRuntime.CreateRethrowException(MakePosition(line, column, fileName));
    }

    public static object? PrepareVmThrowWithCause(object? value, object? cause, bool hasFrom,
        int line, int column, string? fileName)
    {
        var position = MakePosition(line, column, fileName);
        ClearNotedPosition();
        var causeIsNull = hasFrom && LangErrorRuntime.IsNullLike(cause);
        var causeCapture = hasFrom && !causeIsNull
            ? LangErrorRuntime.ResolveThrowCause(cause, position)
            : null;

        if (value is ExceptionWrapper wrapper)
        {
            var wrapperCapture = wrapper.Capture;
            PendingVmThrow.Value = new PendingThrow { Payload = value, Capture = wrapperCapture };
            return value;
        }

        if (value is LangThrownException existingThrow)
        {
            var capture = existingThrow.Diagnostic
                ?? throw new InvalidOperationException("LangThrownException 缺少诊断记录");
            PendingVmThrow.Value = new PendingThrow { Payload = value, Capture = capture };
            return value;
        }

        if (value is Old8Exception old8 && value is not LangErrorException)
        {
            var previous = LangErrorRuntime.FromException(old8).Record;
            var languageException = LangErrorRuntime.ThrowLanguageError(
                LangErrorRuntime.GetOrCreateBody(old8), position);
            ApplyVmThrowLinks(languageException, old8, causeCapture, hasFrom, causeIsNull, previous);
            PendingVmThrow.Value = new PendingThrow
            {
                Payload = languageException,
                Capture = new CapturedLangError(languageException.Body, languageException.ThrowRecord),
            };
            return languageException;
        }

        if (value is LangErrorException existingLanguage)
        {
            var previous = existingLanguage.ThrowRecord;
            var languageException = LangErrorRuntime.ThrowLanguageError(existingLanguage.Body, position);
            ApplyVmThrowLinks(languageException, existingLanguage, causeCapture, hasFrom, causeIsNull,
                previous);
            PendingVmThrow.Value = new PendingThrow
            {
                Payload = languageException,
                Capture = new CapturedLangError(languageException.Body, languageException.ThrowRecord),
            };
            return languageException;
        }

        if (value is ErrorLangValue error)
        {
            var previous = error.Capture.Record;
            var languageException = LangErrorRuntime.ThrowLanguageError(error.Body, position);
            ApplyVmThrowLinks(languageException, error, causeCapture, hasFrom, causeIsNull, previous);
            var wrapped = new ErrorLangValue(error.Body, languageException.ThrowRecord, languageException);
            PendingVmThrow.Value = new PendingThrow
            {
                Payload = wrapped,
                Capture = new CapturedLangError(wrapped.Body, wrapped.Record),
            };
            return wrapped;
        }

        if (value is { } business && BusinessErrorRuntime.GetState(business) is not null)
        {
            var previous = BusinessErrorRuntime.TryGetCapture(business)?.Record;
            var capture = BusinessErrorRuntime.CaptureForThrow(business, position);
            if (capture.Record is not null)
                LangErrorRuntime.ApplyThrowLinks(capture.Record, business, causeCapture, hasFrom,
                    causeIsNull, previous);
            PendingVmThrow.Value = new PendingThrow { Payload = value, Capture = capture };
            return value;
        }

        var rawCapture = LangErrorRuntime.CreateRawThrowCapture(value,
            value as LangValueType, position);
        if (rawCapture.Record is not null)
            LangErrorRuntime.ApplyThrowLinks(rawCapture.Record, value, causeCapture, hasFrom,
                causeIsNull);
        PendingVmThrow.Value = new PendingThrow { Payload = value, Capture = rawCapture };
        return value;
    }

    private static void ApplyVmThrowLinks(LangErrorException exception, object? thrownPayload,
        CapturedLangError? causeCapture, bool hasFrom, bool causeIsNull,
        LangThrowRecord? previousRecord = null)
    {
        if (exception.ThrowRecord is not null)
            LangErrorRuntime.ApplyThrowLinks(exception.ThrowRecord, thrownPayload,
                causeCapture, hasFrom, causeIsNull, previousRecord);
    }

    public static object? PrepareVmBareThrow()
    {
        ClearNotedPosition();
        var active = LangErrorRuntime.GetActiveHandlerNode();
        if (active is null)
            throw new InvalidOperationError(new SourcePosition(), "当前没有可重抛的活跃异常处理器");
        var node = active.Value;
        PendingVmThrow.Value = new PendingThrow
        {
            Payload = node.Payload,
            Capture = node.Capture,
        };
        return node.Payload;
    }

    public static object? PrepareVmThrow(object? value, int line, int column, string? fileName)
    {
        return PrepareVmThrow(value, MakePosition(line, column, fileName));
    }

    public static object? PrepareVmThrow(object? value, SourcePosition position)
    {
        return PrepareVmThrowWithCause(value, null, false, position.Line, position.Column,
            position.FileName);
    }

    public static object? PrepareVmRethrow(object? payload, CapturedLangError? capture)
    {
        ClearNotedPosition();
        if (capture is not null)
            PendingVmThrow.Value = new PendingThrow { Payload = payload, Capture = capture };
        return payload;
    }

    public static CapturedLangError CaptureVmException(object? payload, int line, int column, string? fileName)
    {
        return CaptureVmException(payload, MakePosition(line, column, fileName));
    }

    public static CapturedLangError CaptureVmException(object? payload, SourcePosition position)
    {
        var pending = PendingVmThrow.Value;
        if (pending is not null && LangErrorRuntime.PayloadMatches(pending.Payload, payload))
        {
            PendingVmThrow.Value = null;
            ClearNotedPosition();
            return pending.Capture;
        }

        var notedPosition = TryConsumeNotedPosition(payload);

        if (BusinessErrorRuntime.TryGetCapture(payload) is { } businessCapture)
            return businessCapture;
        if (payload is ErrorLangValue error)
        {
            if (notedPosition is { } languagePosition)
            {
                // 快路径抛出：按实际抛出点建立新记录（帧仍受捕获门控约束）。
                error.AttachRecord(LangErrorRuntime.CreateThrownRecord(error.Body, languagePosition,
                    captureFrames: false));
            }

            return error.Capture;
        }
        if (payload is ExceptionWrapper wrapper)
            return wrapper.Capture;
        if (payload is Old8Exception old8)
            return LangErrorRuntime.FromException(old8);

        return LangErrorRuntime.CreateRawThrowCapture(payload, payload as LangValueType,
            notedPosition ?? position);
    }

    public static int GetHandlerDepth() => LangErrorRuntime.GetHandlerDepth();

    public static void PushHandler(object? payload, CapturedLangError capture, int depth)
    {
        LangErrorRuntime.PushHandlerAtDepth(payload, capture, depth);
    }

    public static void PopHandler() => LangErrorRuntime.PopHandler();

    public static void TrimHandlers(int depth) => LangErrorRuntime.TrimHandlers(depth);

    public static CapturedLangError CaptureExceptionForHandler(Exception exception, int line, int column,
        string? fileName)
    {
        return LangErrorRuntime.CaptureException(exception, MakePosition(line, column, fileName));
    }

    public static CapturedLangError? GetErrorCapture(object? receiver)
    {
        if (BusinessErrorRuntime.TryGetCapture(receiver) is { } businessCapture)
            return businessCapture;
        return receiver switch
        {
            ErrorLangValue error => error.Capture,
            CapturedLangError captured => captured,
            ExceptionWrapper wrapper => wrapper.Capture,
            Old8Exception old8 => LangErrorRuntime.FromException(old8),
            LangErrorBody body => new CapturedLangError(body),
            LangThrowRecord record => new CapturedLangError(record.Body, record),
            _ => null
        };
    }

    public static string DescribeReceiverType(object? receiver)
    {
        var capture = GetErrorCapture(receiver);
        return capture?.Body.TypeName ?? LangErrorRuntime.DescribeValueType(receiver);
    }

    public static bool TryReadMember(object? receiver, string name, SourcePosition position,
        out object? result)
    {
        result = null;
        var capture = GetErrorCapture(receiver);
        if (capture is null)
            return false;

        var member = LangErrorAccess.ReadProperty(capture, name);
        if (member.Kind == LangErrorMemberKind.None)
            return false;
        result = ConvertMember(member, position);
        return true;
    }

    public static object? ReadMember(object? receiver, string name, int line, int column, string? fileName)
    {
        return ReadMember(receiver, name, MakePosition(line, column, fileName));
    }

    public static object? ReadMember(object? receiver, string name, SourcePosition position)
    {
        var capture = GetErrorCapture(receiver);
        if (capture is not null && TryReadMember(receiver, name, position, out var result))
            return result;
        throw new AttributeError(position, name, DescribeReceiverType(receiver));
    }

    public static bool TryInvokeMember(object? receiver, string method, object?[]? positional,
        string?[]? namedNames, object?[]? namedValues, SourcePosition position, out object? result)
    {
        result = null;
        var capture = GetErrorCapture(receiver);
        if (capture is null)
            return false;

        var args = new List<object?>(positional ?? []);
        var names = namedNames ?? [];
        if (names.Length > 0)
        {
            for (var i = 0; i < names.Length; i++)
            {
                if (method != "AddNote" || args.Count > 0 || names.Length != 1 || names[i] != "note")
                    throw new ArgumentError(position, $"错误对象方法 '{method}' 不存在参数 '{names[i]}'");
                args.Add(namedValues is not null && i < namedValues.Length ? namedValues[i] : null);
            }
        }

        var member = LangErrorAccess.ReadOrInvoke(capture, method, args, position);
        if (member.Kind == LangErrorMemberKind.None)
            return false;
        result = ConvertMember(member, position);
        return true;
    }

    public static bool TryInvokeMember(object? receiver, string method, object?[]? positional,
        string?[]? namedNames, object?[]? namedValues, int line, int column, string? fileName,
        out object? result)
    {
        return TryInvokeMember(receiver, method, positional, namedNames, namedValues,
            MakePosition(line, column, fileName), out result);
    }

    public static object? InvokeMemberOrThrow(object? receiver, string method, object?[]? positional,
        string?[]? namedNames, object?[]? namedValues, SourcePosition position)
    {
        if (TryInvokeMember(receiver, method, positional, namedNames, namedValues, position, out var result))
            return result;

        var capture = GetErrorCapture(receiver);
        throw new AttributeError(position, method, capture!.Body.TypeName, isMethod: true);
    }

    public static object? ConvertMember(LangErrorMember member, SourcePosition position)
    {
        switch (member.Kind)
        {
            case LangErrorMemberKind.String:
                return member.Value as string ?? string.Empty;
            case LangErrorMemberKind.Int:
                return member.Value is int integer ? integer : 0;
            case LangErrorMemberKind.Bool:
                return member.Value is bool boolean && boolean;
            case LangErrorMemberKind.Null:
                return null;
            case LangErrorMemberKind.Capture:
                return member.Value is CapturedLangError capture
                    ? new ErrorLangValue(capture.Body, capture.Record)
                    : null;
            case LangErrorMemberKind.CaptureList:
            {
                var captures = (List<CapturedLangError>)member.Value!;
                return new ListLangValue(captures
                    .Select(c => (LangValueType)new ErrorLangValue(c.Body, c.Record))
                    .ToList(), position: position);
            }
            case LangErrorMemberKind.Value:
                return member.Value is NullLangValue ? null : member.Value;
            case LangErrorMemberKind.Data:
                if (member.Value is LangErrorBody body)
                    return body.GetOrCreateDataView(static () => new DictionaryLangValue());
                if (member.Value is Dictionary<string, object?> dictionary)
                {
                    var view = new DictionaryLangValue();
                    foreach (var (key, value) in dictionary)
                        view.Value.Add((new StringLangValue(key, position),
                            ToLangValue(value, position)));
                    return view;
                }
                return new DictionaryLangValue();
            case LangErrorMemberKind.Notes:
            {
                var notes = (List<string>)member.Value!;
                return new ListLangValue(notes
                    .Select(note => (LangValueType)new StringLangValue(note, position)).ToList(),
                    position: position);
            }
            case LangErrorMemberKind.Frames:
            {
                var frames = (List<LangErrorFrame>)member.Value!;
                var frameValues = frames.Select(frame =>
                {
                    var dict = new DictionaryLangValue();
                    dict.Value.Add((new StringLangValue("FunctionName", position),
                        ToNullableString(frame.FunctionName, position)));
                    dict.Value.Add((new StringLangValue("ClassName", position),
                        ToNullableString(frame.ClassName, position)));
                    dict.Value.Add((new StringLangValue("ModuleName", position),
                        ToNullableString(frame.ModuleName, position)));
                    dict.Value.Add((new StringLangValue("FileName", position),
                        ToNullableString(frame.FileName, position)));
                    dict.Value.Add((new StringLangValue("Line", position), new IntLangValue(frame.Line, position)));
                    dict.Value.Add((new StringLangValue("Column", position),
                        new IntLangValue(frame.Column, position)));
                    dict.Value.Add((new StringLangValue("IsAsync", position),
                        new BoolLangValue(frame.IsAsync, position)));
                    return (LangValueType)dict;
                }).ToList();
                return new ListLangValue(frameValues, position: position);
            }
            case LangErrorMemberKind.Errors:
            {
                var captures = (List<CapturedLangError>)member.Auxiliary!;
                return new ListLangValue(captures
                    .Select(c => (LangValueType)new ErrorLangValue(c.Body, c.Record))
                    .ToList(), position: position);
            }
            default:
                return null;
        }
    }

    private static LangValueType ToNullableString(string? value, SourcePosition position) =>
        value is null ? new NullLangValue(position) : new StringLangValue(value, position);

    private static LangValueType ToLangValue(object? value, SourcePosition position)
    {
        return value switch
        {
            null => new NullLangValue(position),
            NullLangValue => new NullLangValue(position),
            LangValueType langValue => langValue,
            string text => new StringLangValue(text, position),
            int integer => new IntLangValue(integer, position),
            long longValue => new IntLangValue((int)longValue, position),
            double dbl => new DoubleLangValue(dbl, position),
            bool boolean => new BoolLangValue(boolean, position),
            char ch => new CharLangValue(ch, position),
            List<string> strings => new ListLangValue(strings
                .Select(item => (LangValueType)new StringLangValue(item, position)).ToList(),
                position: position),
            Dictionary<string, object?> dictionary => ToDictionaryValue(dictionary, position),
            List<object?> list => new ListLangValue(list
                .Select(item => (LangValueType)ToLangValue(item, position)).ToList(), position: position),
            _ => new StringLangValue(value.ToString() ?? string.Empty, position)
        };
    }

    private static DictionaryLangValue ToDictionaryValue(Dictionary<string, object?> dictionary,
        SourcePosition position)
    {
        var result = new DictionaryLangValue();
        foreach (var (key, value) in dictionary)
            result.Value.Add((new StringLangValue(key, position), ToLangValue(value, position)));
        return result;
    }
}
