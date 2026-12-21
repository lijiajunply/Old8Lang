using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Error.Enhanced;

public static class LangErrorFactory
{
    public static LangErrorBody Create(
        string typeName,
        IReadOnlyList<object?> positional,
        IReadOnlyList<KeyValuePair<string, object?>> named,
        SourcePosition position)
    {
        if (!LangErrorTypes.TryGet(typeName, out var descriptor) || !descriptor.Constructible)
            throw new NameError(position, typeName);

        var slots = BuildArguments(typeName, descriptor, positional, named, position);

        if (typeName == LangErrorTypes.HttpErrorName)
        {
            var message = RequireString(slots.Message, "message", position);
            var statusCode = RequireInt(slots.StatusCode, "statusCode", position);
            if (statusCode is < 100 or > 599)
                throw new ValueError(position, $"HttpError 状态码必须在 100 到 599 之间，实际为 {statusCode}");
            var code = ValidateCode(slots.ErrorCode, slots.HasErrorCode, descriptor.DefaultCode, position);
            return new LangErrorBody(typeName, message, code, httpStatusCode: statusCode,
                hasRawValue: false);
        }

        if (typeName == LangErrorTypes.AggregateErrorName)
        {
            var message = RequireString(slots.Message, "message", position);
            var members = RequireErrorList(slots.Errors, position);
            var body = new LangErrorBody(typeName, message, descriptor.DefaultCode, hasRawValue: false);
            foreach (var member in members)
                body.AddError(member.Body, member.Record);
            return body;
        }

        var text = RequireString(slots.Message, "message", position);
        var errorCode = ValidateCode(slots.ErrorCode, slots.HasErrorCode, descriptor.DefaultCode, position);
        return new LangErrorBody(typeName, text, errorCode, hasRawValue: false);
    }

    private sealed class ArgumentSlots
    {
        public object? Message;
        public object? ErrorCode;
        public object? StatusCode;
        public object? Errors;
        public bool HasMessage;
        public bool HasErrorCode;
        public bool HasStatusCode;
        public bool HasErrors;
    }

    private static ArgumentSlots BuildArguments(
        string typeName,
        ErrorTypeDescriptor descriptor,
        IReadOnlyList<object?> positional,
        IReadOnlyList<KeyValuePair<string, object?>> named,
        SourcePosition position)
    {
        var slotOrder = descriptor.HasHttpStatus
            ? new[] { "message", "statusCode", "errorCode" }
            : descriptor.HasAggregateErrors
                ? ["message", "errors"]
                : ["message", "errorCode"];

        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (positional.Count > slotOrder.Length)
        {
            throw new ArgumentError(position,
                $"{typeName} 构造函数最多接受 {slotOrder.Length} 个位置参数，实际提供 {positional.Count} 个");
        }

        for (var i = 0; i < positional.Count; i++)
            values[slotOrder[i]] = positional[i];

        var seenNamed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, value) in named)
        {
            if (!slotOrder.Contains(name, StringComparer.Ordinal))
                throw new ArgumentError(position, $"{typeName} 构造函数不存在参数 '{name}'");
            if (!seenNamed.Add(name))
                throw new ArgumentError(position, $"{typeName} 构造函数的参数 '{name}' 重复");
            if (values.ContainsKey(name))
                throw new ArgumentError(position, $"{typeName} 构造函数的参数 '{name}' 同时按位置和命名提供");
            values[name] = value;
        }

        if (!values.TryGetValue("message", out var message))
            throw new ArgumentError(position, $"{typeName} 构造函数缺少必需参数 'message'");

        var slots = new ArgumentSlots { Message = message, HasMessage = true };
        if (values.TryGetValue("errorCode", out var code) && values.ContainsKey("errorCode"))
        {
            slots.ErrorCode = code;
            slots.HasErrorCode = true;
        }

        if (descriptor.HasHttpStatus)
        {
            if (!values.TryGetValue("statusCode", out var status))
                throw new ArgumentError(position, $"{typeName} 构造函数缺少必需参数 'statusCode'");
            slots.StatusCode = status;
            slots.HasStatusCode = true;
        }

        if (descriptor.HasAggregateErrors)
        {
            if (!values.TryGetValue("errors", out var errors))
                throw new ArgumentError(position, $"{typeName} 构造函数缺少必需参数 'errors'");
            slots.Errors = errors;
            slots.HasErrors = true;
        }

        return slots;
    }

    public static string RequireString(object? value, string parameterName, SourcePosition position)
    {
        if (value is string text)
            return text;
        if (value is StringLangValue langString)
            return langString.Value;
        throw new TypeError(position, "string", LangErrorRuntime.DescribeValueType(value));
    }

    private static int RequireInt(object? value, string parameterName, SourcePosition position)
    {
        if (value is int integer)
            return integer;
        if (value is IntLangValue langInt)
            return langInt.Value;
        if (value is long longValue && longValue is >= int.MinValue and <= int.MaxValue)
            return (int)longValue;
        throw new TypeError(position, "int", LangErrorRuntime.DescribeValueType(value));
    }

    private static string ValidateCode(object? explicitCode, bool hasExplicitCode, string defaultCode,
        SourcePosition position)
    {
        if (!hasExplicitCode)
            return defaultCode;
        if (explicitCode is not (string or StringLangValue))
            throw new TypeError(position, "string", LangErrorRuntime.DescribeValueType(explicitCode));
        var code = explicitCode is StringLangValue stringValue ? stringValue.Value : (string)explicitCode;
        if (string.IsNullOrWhiteSpace(code))
            throw new ValueError(position, "errorCode 必须是非空白字符串");
        return code;
    }

    private static List<CapturedLangError> RequireErrorList(object? value, SourcePosition position)
    {
        var members = new List<CapturedLangError>();
        IEnumerable<object?>? items = value switch
        {
            ListLangValue list => list.Values.Cast<object?>(),
            ArrayLangValue array => array.RunResult.Cast<object?>(),
            List<LangValueType> langList => langList.Cast<object?>(),
            List<object?> objectList => objectList,
            object?[] objectArray => objectArray,
            IList nonGeneric => nonGeneric.Cast<object?>(),
            _ => null
        };

        // 设计 §7.1：只接受非空、可索引的列表或数组，不枚举任意序列或惰性序列。
        if (items is null)
            throw new TypeError(position, "list", LangErrorRuntime.DescribeValueType(value));

        foreach (var item in items)
        {
            var capture = item switch
            {
                ErrorLangValue error => error.Capture,
                CapturedLangError captured => captured,
                Old8Exception old8 => LangErrorRuntime.FromException(old8),
                Old8Lang.Runtime.IlSupport.ExceptionWrapper wrapper => wrapper.Capture,
                LangErrorBody body => new CapturedLangError(body),
                _ => null
            };
            if (capture is null)
                throw new TypeError(position, "error", LangErrorRuntime.DescribeValueType(item));
            members.Add(capture);
        }

        if (members.Count == 0)
            throw new ValueError(position, "AggregateError 的 errors 不能为空");
        return members;
    }

    public static object? WrapResultForLanguage(CapturedLangError capture)
    {
        return new ErrorLangValue(capture.Body, capture.Record, exception: null);
    }
}

public enum LangErrorMemberKind
{
    None,
    String,
    Int,
    Bool,
    Null,
    Capture,
    Data,
    Notes,
    Frames,
    Errors,
    CaptureList,
    Value,
}

public readonly record struct LangErrorMember(LangErrorMemberKind Kind, object? Value = null,
    object? Auxiliary = null);

public static class LangErrorAccess
{
    public static LangErrorMember ReadProperty(CapturedLangError capture, string name)
    {
        var body = capture.Body;
        var record = capture.Record;
        switch (name)
        {
            case "Message":
            case "FriendlyMessage":
                return new LangErrorMember(LangErrorMemberKind.String, body.Message);
            case "ToStr":
                return new LangErrorMember(LangErrorMemberKind.String, body.Message);
            case "Type":
                return new LangErrorMember(LangErrorMemberKind.String, body.TypeName);
            case "ErrorCode":
                return new LangErrorMember(LangErrorMemberKind.String, body.ErrorCode);
            case "Cause":
                return new LangErrorMember(LangErrorMemberKind.Capture,
                    LangErrorRuntime.GetExplicitCause(capture));
            case "Context":
                return new LangErrorMember(LangErrorMemberKind.Capture,
                    LangErrorRuntime.GetContextCause(capture));
            case "Value":
                return new LangErrorMember(LangErrorMemberKind.Value, body.RawValue);
            case "Data":
                return new LangErrorMember(LangErrorMemberKind.Data, body);
            case "Notes":
                return new LangErrorMember(LangErrorMemberKind.Notes, body.Notes.ToList());
            case "Frames":
                return new LangErrorMember(LangErrorMemberKind.Frames, BuildFrames(capture));
            case "Errors" when body.IsAggregate:
                return new LangErrorMember(LangErrorMemberKind.Errors, body.Errors.ToList(),
                    body.GetMemberCaptures());
            case "Position":
                return new LangErrorMember(LangErrorMemberKind.String, PositionText(record));
            case "StackTrace":
                return new LangErrorMember(LangErrorMemberKind.String, StackTraceText(capture));
            case "FileName":
                return record?.Position.FileName is { } fileName
                    ? new LangErrorMember(LangErrorMemberKind.String, fileName)
                    : new LangErrorMember(LangErrorMemberKind.Null);
            case "Line":
                return new LangErrorMember(LangErrorMemberKind.Int, record?.Position.Line ?? 0);
            case "Column":
                return new LangErrorMember(LangErrorMemberKind.Int,
                    record is { Position.Line: > 0 } ? record.Position.Column + 1 : record?.Position.Column ?? 0);
            case "Suggestion":
                return body.Suggestion is { } suggestion
                    ? new LangErrorMember(LangErrorMemberKind.String, suggestion)
                    : new LangErrorMember(LangErrorMemberKind.Null);
            case "Timestamp":
                return new LangErrorMember(LangErrorMemberKind.String,
                    record is null ? string.Empty : record.Timestamp.ToString(CultureInfo.InvariantCulture));
            case "RequestId":
                return new LangErrorMember(LangErrorMemberKind.String, record?.RequestId ?? string.Empty);
            case "StatusCode" when body.HttpStatusCode.HasValue || body.TypeName == LangErrorTypes.HttpErrorName:
                return new LangErrorMember(LangErrorMemberKind.Int, body.HttpStatusCode ?? 0);
            case "Exception":
                return new LangErrorMember(LangErrorMemberKind.Capture, capture);
            case "Count" when body.IsAggregate:
                return new LangErrorMember(LangErrorMemberKind.Int, body.Errors.Count);
            case "ContractOwner" when body.ContractOwner is not null:
                return new LangErrorMember(LangErrorMemberKind.String, body.ContractOwner);
            case "ClauseIndex" when body.ClauseIndex.HasValue:
                return new LangErrorMember(LangErrorMemberKind.Int, body.ClauseIndex.Value);
            case "ClauseText" when body.ClauseText is not null:
                return new LangErrorMember(LangErrorMemberKind.String, body.ClauseText);
            case "CallPosition" when body.ContractOwner is not null || body.ClauseIndex.HasValue:
                return body.CallPosition is { Line: > 0 } callPosition
                    ? new LangErrorMember(LangErrorMemberKind.String, callPosition.ToString())
                    : new LangErrorMember(LangErrorMemberKind.Null);
            default:
                return new LangErrorMember(LangErrorMemberKind.None);
        }
    }

    public static string PositionText(LangThrowRecord? record)
    {
        // 设计 §5.1：未知位置对用户暴露为空串，不显示 "0:0"。
        if (record is null || record.Position.Line <= 0)
            return string.Empty;
        return record.Position.ToString();
    }

    public static string StackTraceText(CapturedLangError capture)
    {
        var frames = BuildFrames(capture);
        if (frames.Count == 0)
            return string.Empty;
        return string.Join("\n", frames.Select(frame =>
            $"{frame.FunctionName ?? "<anonymous>"} at {(frame.FileName is null ? string.Empty : frame.FileName + "(")}{frame.Line}:{frame.Column}"));
    }

    public static List<LangErrorFrame> BuildFrames(CapturedLangError capture)
    {
        var frames = new List<LangErrorFrame>();
        if (capture.Record is { } record)
            frames.AddRange(record.Frames);
        return frames;
    }

    public static LangErrorMember ReadOrInvoke(CapturedLangError capture, string name,
        IReadOnlyList<object?> arguments, SourcePosition position)
    {
        if (arguments.Count == 0)
        {
            switch (name)
            {
                case "ToStr":
                case "ToString":
                    return new LangErrorMember(LangErrorMemberKind.String, capture.Body.Message);
                case "GetType":
                    return new LangErrorMember(LangErrorMemberKind.String, capture.Body.TypeName);
                case "GetChain":
                    return new LangErrorMember(LangErrorMemberKind.CaptureList, GetChain(capture));
                case "GetRootCause":
                {
                    var chain = GetChain(capture);
                    return new LangErrorMember(LangErrorMemberKind.Capture, chain[^1]);
                }
                case "Format":
                    return new LangErrorMember(LangErrorMemberKind.String, Format(capture));
                case "ToDict":
                    return new LangErrorMember(LangErrorMemberKind.Data, ToDict(capture));
                case "Flatten" when capture.Body.IsAggregate:
                    return new LangErrorMember(LangErrorMemberKind.Capture, FlattenAggregate(capture, position));
            }
        }

        if (arguments.Count == 1 && name == "AddNote")
        {
            var note = arguments[0];
            if (note is StringLangValue langString)
                capture.Body.Notes.Add(langString.Value);
            else if (note is string text)
                capture.Body.Notes.Add(text);
            else
                throw new TypeError(position, "string", LangErrorRuntime.DescribeValueType(note));
            return new LangErrorMember(LangErrorMemberKind.Null);
        }

        return new LangErrorMember(LangErrorMemberKind.None);
    }

    public static List<CapturedLangError> GetChain(CapturedLangError capture)
    {
        return BuildChain(capture, throwOnExplicitCycle: true, out _);
    }

    private static List<CapturedLangError> BuildChain(CapturedLangError capture,
        bool throwOnExplicitCycle, out bool truncated)
    {
        var result = new List<CapturedLangError> { capture };
        var seenRecords = new HashSet<LangThrowRecord>(ReferenceEqualityComparer.Instance);
        var seenBodies = new HashSet<LangErrorBody>(ReferenceEqualityComparer.Instance) { capture.Body };
        if (capture.Record is { } rootRecord)
            seenRecords.Add(rootRecord);
        truncated = false;

        var current = capture;
        while (true)
        {
            var next = LangErrorRuntime.GetNextChainError(current, out var explicitLink, out _);
            if (next is null)
                break;

            var explicitRecordLink = explicitLink;
            if (next.Record is { } nextRecord)
            {
                if (seenRecords.Contains(nextRecord))
                {
                    if (throwOnExplicitCycle && explicitRecordLink)
                        throw new ValueError(new SourcePosition(), "检测到异常因果链中的环");
                    truncated = true;
                    break;
                }
                seenRecords.Add(nextRecord);
            }

            if (seenBodies.Contains(next.Body))
            {
                if (throwOnExplicitCycle && explicitRecordLink)
                    throw new ValueError(new SourcePosition(), "检测到异常因果链中的环");
                truncated = true;
                break;
            }

            seenBodies.Add(next.Body);
            result.Add(next);
            current = next;
        }

        return result;
    }

    public const int FormatMaxChainLayers = 32;
    public const int FormatMaxFramesPerLayer = 128;
    public const int FormatMaxUtf8Bytes = 64 * 1024;
    public const int ToDictMaxNodes = 256;
    public const int ToDictMaxDepth = 32;

    private const string BudgetTruncatedMarker = "... 已截断（显示预算 64 KiB）";

    public static string Format(CapturedLangError capture)
    {
        var chain = BuildChain(capture, throwOnExplicitCycle: false, out var cycleTruncated);
        if (chain.Count == 0)
            chain.Add(capture);

        var depthTruncated = chain.Count > FormatMaxChainLayers;
        var layerCount = Math.Min(chain.Count, FormatMaxChainLayers);
        var writer = new DisplayBudgetWriter(
            FormatMaxUtf8Bytes - System.Text.Encoding.UTF8.GetByteCount(BudgetTruncatedMarker) - 1);

        for (var i = 0; i < layerCount; i++)
        {
            var item = chain[i];
            if (i > 0)
            {
                var prevHasExplicit = chain[i - 1].Record is { } prevRecord
                    ? (prevRecord.ExplicitCause is not null || prevRecord.ExplicitCauseBody is not null)
                    : chain[i - 1].Body.Cause is not null;
                if (!writer.AppendLine(prevHasExplicit ? "原因" : "上下文"))
                    break;
            }

            var indent = i == 0 ? string.Empty : "  ";
            if (!writer.AppendLine($"{indent}{item.Body.TypeName} [{item.Body.ErrorCode}] {item.Body.FullMessage}"))
                break;

            if (item.Record is { Position.Line: > 0 } record)
            {
                var loc = record.Position.FileName is { } file
                    ? $"{file}:{record.Position.Line}:{record.Position.Column + 1}"
                    : $"{record.Position.Line}:{record.Position.Column + 1}";
                if (!writer.AppendLine($"{indent}{loc}"))
                    break;
            }

            if (GetSavedSourceContext(item) is { Length: > 0 } sourceContext)
            {
                var startLine = item.Record?.SourceException?.SourceContextStartLine
                                ?? item.Body.NativeException?.SourceContextStartLine ?? 0;
                var width = (startLine > 0 ? startLine + sourceContext.Length - 1 : sourceContext.Length)
                    .ToString(CultureInfo.InvariantCulture).Length;
                var flooded = false;
                for (var line = 0; line < sourceContext.Length; line++)
                {
                    var label = startLine > 0
                        ? (startLine + line).ToString(CultureInfo.InvariantCulture).PadLeft(width)
                        : (line + 1).ToString(CultureInfo.InvariantCulture).PadLeft(width);
                    if (!writer.AppendLine($"{indent}  源码  {label} | {sourceContext[line]}"))
                    {
                        flooded = true;
                        break;
                    }
                }

                if (flooded)
                    break;
            }

            var frames = BuildFrames(item);
            var frameLimit = Math.Min(frames.Count, FormatMaxFramesPerLayer);
            var framesFlooded = false;
            for (var f = 0; f < frameLimit; f++)
            {
                var frame = frames[f];
                var fn = frame.FunctionName ?? "<anonymous>";
                var loc = frame.Line > 0
                    ? $"{frame.FileName ?? string.Empty}:{frame.Line}:{frame.Column}"
                    : string.Empty;
                if (!writer.AppendLine($"{indent}  {fn}()  {loc}"))
                {
                    framesFlooded = true;
                    break;
                }
            }

            if (framesFlooded)
                break;

            if (frames.Count > frameLimit &&
                !writer.AppendLine($"{indent}  ... 已截断（超过 {FormatMaxFramesPerLayer} 帧）"))
                break;

            if (item.Body.Suggestion is { Length: > 0 } suggestion &&
                !writer.AppendLine($"{indent}  建议  {suggestion}"))
                break;

            var notesFlooded = false;
            foreach (var note in item.Body.Notes)
            {
                if (!writer.AppendLine($"{indent}  备注  {note}"))
                {
                    notesFlooded = true;
                    break;
                }
            }

            if (notesFlooded)
                break;

            if (item.Body.IsAggregate)
            {
                var membersFlooded = false;
                for (var m = 0; m < item.Body.Errors.Count; m++)
                {
                    var member = item.Body.Errors[m];
                    if (!writer.AppendLine($"{indent}  [{m}] {member.TypeName} [{member.ErrorCode}] {member.FullMessage}"))
                    {
                        membersFlooded = true;
                        break;
                    }
                }

                if (membersFlooded)
                    break;
            }
        }

        var text = writer.ToString();
        if (writer.Exhausted)
            text = text.Length == 0 ? BudgetTruncatedMarker : text + "\n" + BudgetTruncatedMarker;
        else if (depthTruncated)
            text += "\n... 已截断（超过 " + FormatMaxChainLayers.ToString(CultureInfo.InvariantCulture) + " 层）";
        else if (cycleTruncated)
            text += "\n... 已截断";

        return text;
    }

    private static string[]? GetSavedSourceContext(CapturedLangError item)
    {
        if (item.Record?.SourceException?.SourceContext is { Length: > 0 } saved)
            return saved;
        return item.Body.NativeException?.SourceContext is { Length: > 0 } native ? native : null;
    }

    /// <summary>
    /// 按 UTF-8 字节预算逐行写入；超出时按字符边界截断当前行并置 <see cref="Exhausted"/>。
    /// </summary>
    private sealed class DisplayBudgetWriter(int budgetBytes)
    {
        private readonly System.Text.StringBuilder _builder = new();
        private int _remaining = Math.Max(0, budgetBytes);

        public bool Exhausted { get; private set; }

        public bool AppendLine(string text)
        {
            if (Exhausted)
                return false;

            var bytes = System.Text.Encoding.UTF8.GetByteCount(text) + 1;
            if (bytes <= _remaining)
            {
                _builder.Append(text).Append('\n');
                _remaining -= bytes;
                return true;
            }

            // 预留 "...\n"（4 字节）后按字符边界截断当前行
            var allowance = Math.Max(0, _remaining - 4);
            var take = 0;
            var used = 0;
            while (take < text.Length)
            {
                var ch = text[take];
                var isPair = char.IsHighSurrogate(ch) && take + 1 < text.Length &&
                             char.IsLowSurrogate(text[take + 1]);
                var size = isPair ? 4
                    : char.IsSurrogate(ch) ? 3
                    : ch < 0x80 ? 1
                    : ch < 0x800 ? 2
                    : 3;
                if (used + size > allowance)
                    break;
                used += size;
                take += isPair ? 2 : 1;
            }

            if (take > 0)
                _builder.Append(text, 0, take);
            if (take < text.Length)
                _builder.Append("...");
            _builder.Append('\n');
            _remaining = 0;
            Exhausted = true;
            return false;
        }

        public override string ToString() => _builder.ToString().TrimEnd('\n');
    }

    public static Dictionary<string, object?> ToDict(CapturedLangError capture)
    {
        var remaining = ToDictMaxNodes;
        return ToDictCore(capture, 0, ref remaining);
    }

    private static Dictionary<string, object?> ToDictCore(CapturedLangError capture, int depth, ref int remaining)
    {
        remaining--;
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["Type"] = capture.Body.TypeName,
            ["ErrorCode"] = capture.Body.ErrorCode,
            ["Message"] = capture.Body.Message,
            ["Line"] = capture.Record?.Position.Line ?? 0,
            ["Column"] = capture.Record is { Position.Line: > 0 } ? capture.Record.Position.Column + 1 : 0,
            ["Cause"] = null,
            ["Context"] = null,
            ["Errors"] = new List<object?>(),
            ["Truncated"] = false,
        };

        var chainLimited = depth + 1 >= ToDictMaxDepth || remaining <= 0;
        if (LangErrorRuntime.GetExplicitCause(capture) is { } cause)
        {
            if (chainLimited)
                dict["Truncated"] = true;
            else
                dict["Cause"] = ToDictCore(cause, depth + 1, ref remaining);
        }
        else if (capture.Record is not { HasSuppressedNullCause: true } &&
                 LangErrorRuntime.GetContextCause(capture) is { } context)
        {
            if (chainLimited)
                dict["Truncated"] = true;
            else
                dict["Context"] = ToDictCore(context, depth + 1, ref remaining);
        }

        if (capture.Body.IsAggregate)
        {
            var errors = new List<object?>();
            foreach (var member in capture.Body.GetMemberCaptures())
            {
                if (depth + 1 >= ToDictMaxDepth || remaining <= 0)
                {
                    dict["Truncated"] = true;
                    break;
                }

                errors.Add(ToDictCore(member, depth + 1, ref remaining));
            }

            dict["Errors"] = errors;
        }

        return dict;
    }

    public static CapturedLangError FlattenAggregate(CapturedLangError capture, SourcePosition position)
    {
        var result = new List<CapturedLangError>();
        var stack = new Stack<(CapturedLangError item, bool exit)>();
        var path = new HashSet<LangErrorBody>(ReferenceEqualityComparer.Instance);
        for (var i = capture.Body.Errors.Count - 1; i >= 0; i--)
            stack.Push((capture.Body.GetMemberCapture(i), false));

        while (stack.Count > 0)
        {
            var (item, exit) = stack.Pop();
            if (exit)
            {
                path.Remove(item.Body);
                continue;
            }

            if (!item.Body.IsAggregate)
            {
                result.Add(item);
                continue;
            }

            if (!path.Add(item.Body))
                throw new ValueError(position, "AggregateError.Flatten 检测到循环引用");
            stack.Push((item, true));
            for (var i = item.Body.Errors.Count - 1; i >= 0; i--)
                stack.Push((item.Body.GetMemberCapture(i), false));
        }

        var flat = new LangErrorBody(LangErrorTypes.AggregateErrorName, capture.Body.FullMessage,
            LangErrorTypes.GetDefaultCode(LangErrorTypes.AggregateErrorName));
        foreach (var item in result)
            flat.AddError(item.Body, item.Record);
        return new CapturedLangError(flat, capture.Record);
    }
}


public static class LangErrorStaticApi
{
    private static readonly string[] ValueParameter = ["value"];
    private static readonly string[] RangeParameters = ["value", "min", "max"];

    public static bool IsStaticOwner(string name) =>
        name is LangErrorTypes.ExceptionName or "ArgumentError";

    public static bool TryInvoke(string owner, string method,
        IReadOnlyList<object?> positional,
        IReadOnlyList<KeyValuePair<string, object?>> named,
        SourcePosition position,
        out object? result)
    {
        result = null;
        if (owner == LangErrorTypes.ExceptionName && method == "Wrap")
        {
            var value = ResolveSingleArgument(owner, method, "value", positional, named, position);
            result = LangErrorRuntime.WrapForLanguage(value, position);
            return true;
        }

        if (owner == "ArgumentError" && TryInvokeArgumentGuard(method, positional, named, position))
            return true;

        return false;
    }

    private static bool TryInvokeArgumentGuard(string method,
        IReadOnlyList<object?> positional,
        IReadOnlyList<KeyValuePair<string, object?>> named,
        SourcePosition position)
    {
        switch (method)
        {
            case "ThrowIfNull":
            {
                var values = ResolveArguments("ArgumentError", method, ValueParameter, positional, named, position);
                if (LangErrorRuntime.IsNullLike(values[0]))
                    throw new ArgumentError(position, "参数不能为 null");
                return true;
            }
            case "ThrowIfEmpty":
            {
                var values = ResolveArguments("ArgumentError", method, ValueParameter, positional, named, position);
                var value = values[0];
                if (LangErrorRuntime.IsNullLike(value))
                    throw new ArgumentError(position, "参数不能为 null");
                var empty = value switch
                {
                    StringLangValue text => text.Value.Length == 0,
                    string text => text.Length == 0,
                    ListLangValue list => list.GetLength() == 0,
                    ArrayLangValue array => array.GetLength() == 0,
                    DictionaryLangValue dictionary => dictionary.GetLength() == 0,
                    TupleLangValue tuple => tuple.GetLength() == 0,
                    // IL/VM 的集合字面量会以 CLR 集合或 ValueTuple 到达；惰性序列不实现这些接口，不会被枚举。
                    ICollection collection => collection.Count == 0,
                    ITuple tuple => tuple.Length == 0,
                    _ => throw new TypeError(position, "string | array | list | dictionary | tuple",
                        LangErrorRuntime.DescribeValueType(value)),
                };
                if (empty)
                    throw new ArgumentError(position, "参数不能为空");
                return true;
            }
            case "ThrowIfNegative":
            {
                var values = ResolveArguments("ArgumentError", method, ValueParameter, positional, named, position);
                var number = RequireNumber(values[0], position);
                if (number.IsNaN)
                    throw new ArgumentError(position, "参数不能为 NaN");
                if (number.IsInteger ? number.Integer < 0 : number.Real < 0)
                    throw new ArgumentError(position, "参数不能为负数");
                return true;
            }
            case "ThrowIfOutOfRange":
            {
                var values = ResolveArguments("ArgumentError", method, RangeParameters, positional, named, position);
                var value = RequireNumber(values[0], position);
                var min = RequireNumber(values[1], position);
                var max = RequireNumber(values[2], position);
                if (value.IsNaN || min.IsNaN || max.IsNaN)
                    throw new ArgumentError(position, "参数不能为 NaN");
                var reversed = value.IsInteger && min.IsInteger && max.IsInteger
                    ? min.Integer > max.Integer
                    : min.Real > max.Real;
                if (reversed)
                    throw new ArgumentError(position, "最小值不能大于最大值");
                var outside = value.IsInteger && min.IsInteger && max.IsInteger
                    ? value.Integer < min.Integer || value.Integer > max.Integer
                    : value.Real < min.Real || value.Real > max.Real;
                if (outside)
                    throw new ArgumentError(position, "参数超出允许范围");
                return true;
            }
            default:
                return false;
        }
    }

    private readonly record struct NumericValue(bool IsInteger, long Integer, double Real)
    {
        public bool IsNaN => !IsInteger && double.IsNaN(Real);
    }

    private static NumericValue RequireNumber(object? value, SourcePosition position)
    {
        return value switch
        {
            IntLangValue integer => new NumericValue(true, integer.Value, integer.Value),
            DoubleLangValue real => new NumericValue(false, 0, real.Value),
            int integer => new NumericValue(true, integer, integer),
            long integer => new NumericValue(true, integer, integer),
            double real => new NumericValue(false, 0, real),
            _ => throw new TypeError(position, "int | double", LangErrorRuntime.DescribeValueType(value)),
        };
    }

    private static object?[] ResolveArguments(string owner, string method, string[] parameterNames,
        IReadOnlyList<object?> positional,
        IReadOnlyList<KeyValuePair<string, object?>> named,
        SourcePosition position)
    {
        if (positional.Count > parameterNames.Length)
            throw new ArgumentError(position,
                $"{owner}.{method} 最多接受 {parameterNames.Length} 个参数，实际提供 {positional.Count} 个");

        var values = new object?[parameterNames.Length];
        var fromPositional = new bool[parameterNames.Length];
        var fromNamed = new bool[parameterNames.Length];
        for (var i = 0; i < positional.Count; i++)
        {
            values[i] = positional[i];
            fromPositional[i] = true;
        }

        foreach (var (name, item) in named)
        {
            var index = Array.IndexOf(parameterNames, name);
            if (index < 0)
                throw new ArgumentError(position, $"{owner}.{method} 不存在参数 '{name}'");
            if (fromPositional[index])
                throw new ArgumentError(position, $"{owner}.{method} 的参数 '{name}' 同时按位置和命名提供");
            if (fromNamed[index])
                throw new ArgumentError(position, $"{owner}.{method} 的参数 '{name}' 重复");
            values[index] = item;
            fromNamed[index] = true;
        }

        for (var i = 0; i < parameterNames.Length; i++)
        {
            if (!fromPositional[i] && !fromNamed[i])
                throw new ArgumentError(position, $"{owner}.{method} 缺少必需参数 '{parameterNames[i]}'");
        }

        return values;
    }

    public static object? Invoke(string owner, string method,
        IReadOnlyList<object?> positional,
        IReadOnlyList<KeyValuePair<string, object?>> named,
        SourcePosition position)
    {
        if (!IsStaticOwner(owner))
            throw new NameError(position, owner);
        if (TryInvoke(owner, method, positional, named, position, out var result))
            return result;
        throw new AttributeError(position, method, owner);
    }

    private static object? ResolveSingleArgument(string owner, string method, string parameterName,
        IReadOnlyList<object?> positional,
        IReadOnlyList<KeyValuePair<string, object?>> named,
        SourcePosition position)
    {
        if (positional.Count > 1)
            throw new ArgumentError(position, $"{owner}.{method} 最多接受 1 个参数，实际提供 {positional.Count} 个");
        object? value = positional.Count == 1 ? positional[0] : null;
        var seenNamed = false;
        foreach (var (name, item) in named)
        {
            if (!string.Equals(name, parameterName, StringComparison.Ordinal))
                throw new ArgumentError(position, $"{owner}.{method} 不存在参数 '{name}'");
            if (seenNamed)
                throw new ArgumentError(position, $"{owner}.{method} 的参数 '{name}' 重复");
            if (positional.Count == 1)
                throw new ArgumentError(position, $"{owner}.{method} 的参数 '{name}' 同时按位置和命名提供");
            seenNamed = true;
            value = item;
        }

        if (positional.Count == 0 && !seenNamed)
            throw new ArgumentError(position, $"{owner}.{method} 缺少必需参数 '{parameterName}'");
        return value;
    }
}
