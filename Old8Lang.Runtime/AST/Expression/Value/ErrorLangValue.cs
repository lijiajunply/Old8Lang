using System.Text;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>
/// 错误类
/// </summary>
public partial class ErrorLangValue : LangValueType
{
    private readonly LangErrorBody _body;
    private LangThrowRecord? _record;
    private Old8Exception? _exception;
    private CapturedLangError? _capture;

    public ErrorLangValue(Old8Exception value) : base(value.Position)
    {
        _exception = value;
        var captured = LangErrorRuntime.FromException(value);
        _body = captured.Body;
        _record = captured.Record;
        _capture = captured;
    }

    public ErrorLangValue(LangErrorBody body, LangThrowRecord? record = null, Old8Exception? exception = null)
        : base(record?.Position ?? exception?.Position ?? default)
    {
        _body = body;
        _record = record;
        _exception = exception;
        _capture = new CapturedLangError(body, record);
    }

    private static void PopulateNativeRecord(Old8Exception value, LangThrowRecord record)
    {
        record.Position = value.Position;
        record.Timestamp = value.Timestamp;
        record.RequestId = value.RequestId.ToString();
        record.SourceException = value;
        foreach (var frame in value.CallStack)
        {
            if (frame.IsInternal)
                continue;
            record.Frames.Add(new LangErrorFrame
            {
                FunctionName = frame.FunctionName,
                ClassName = frame.ClassName,
                ModuleName = frame.ModuleName,
                FileName = frame.Position.FileName,
                Line = frame.Position.Line,
                Column = frame.Position.Column + 1,
                IsAsync = frame.IsAsync,
            });
        }
        record.FramesCaptured = true;
    }

    public LangErrorBody Body => _body;

    public CapturedLangError Capture => _capture!;

    public LangThrowRecord? Record => _record;

    public void AttachRecord(LangThrowRecord record)
    {
        _record = record;
        _exception = null;
        _capture = new CapturedLangError(_body, record);
    }

    public Old8Exception EnsureException(SourcePosition? position = null)
    {
        if (_exception is not null)
            return _exception;
        var exception = new LangErrorException(_body, position ?? _record?.Position ?? _exception?.Position ?? default);
        if (_record is not null)
        {
            exception.ThrowRecord = _record;
            exception.CallStack = [.. _record.Frames.Select(frame =>
                new CallStackFrame(frame.FunctionName ?? "<anonymous>",
                    new SourcePosition(frame.Line, Math.Max(0, frame.Column - 1), frame.FileName))
                {
                    ClassName = frame.ClassName,
                    ModuleName = frame.ModuleName,
                    IsAsync = frame.IsAsync,
                })];
        }

        _exception = exception;
        return exception;
    }

    /// <summary>
    /// 错误异常对象
    /// </summary>
    public Old8Exception Exception => EnsureException();

    /// <summary>
    /// 获取异常的调用栈
    /// </summary>
    public List<CallStackFrame> StackTrace => _exception?.CallStack ?? [];

    /// <summary>
    /// 获取友好的错误信息
    /// </summary>
    public string FriendlyMessage => _body.Message;

    /// <summary>
    /// 类型名用语言层错误类型名（如 <c>ZeroDivisionError</c>），供 <c>TypeOf(e)</c> 判断错误种类。
    /// </summary>
    public override string TypeToString() => _body.TypeName;

    public override string ToDisplayString() => _body.Message;

    public override string ToString()
    {
        const string reset = "\e[0m";
        const string red = "\e[31m";
        const string yellow = "\e[33m";
        const string blue = "\e[34m";
        const string green = "\e[32m";
        const string cyan = "\e[36m";
        StringBuilder sb = new();

        var exception = _exception;
        var position = _record?.Position ?? exception?.Position ?? default;
        var message = exception?.OriginalMessage ?? _body.FullMessage;
        var code = exception?.ErrorCode ?? _body.ErrorCode;

        sb.AppendLine($"{red}[{code}]{reset} {LangErrorRuntime.FirstLine(message)}");
        sb.AppendLine($"{yellow}位置:{reset} {position}");

        if (exception?.SourceContext is { Length: > 0 })
        {
            sb.AppendLine($"{blue}上下文:{reset}");
            foreach (var line in exception.SourceContext)
            {
                sb.AppendLine($"  {line}");
            }
        }

        var stackFrames = _record?.Frames;
        if (exception is { CallStack.Count: > 0 })
        {
            sb.AppendLine($"{cyan}调用栈:{reset}");
            for (int i = 0; i < exception.CallStack.Count; i++)
            {
                var frame = exception.CallStack[i];
                var indent = new string(' ', i * 2);
                sb.AppendLine($"{indent}{frame.FunctionName} at {frame.Position}");
            }
        }
        else if (stackFrames is { Count: > 0 })
        {
            sb.AppendLine($"{cyan}调用栈:{reset}");
            for (int i = 0; i < stackFrames.Count; i++)
            {
                var frame = stackFrames[i];
                var indent = new string(' ', i * 2);
                sb.AppendLine($"{indent}{frame.FunctionName ?? "<anonymous>"} at {frame.FileName ?? string.Empty}:{frame.Line}:{frame.Column}");
            }
        }

        var suggestion = _body.Suggestion ?? exception?.Suggestion;
        if (!string.IsNullOrEmpty(suggestion))
        {
            sb.AppendLine($"{green}建议:{reset} {suggestion}");
        }

        if (sb.Length > 0)
            sb.Length--;

        return sb.ToString();
    }

    public string Type => _body.TypeName;

    public new string Position => LangErrorAccess.PositionText(_record);

    public string? Suggestion => _body.Suggestion;

    public DateTime Timestamp => _record?.Timestamp ?? default;

    public string RequestId => _record?.RequestId ?? string.Empty;

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager) =>
        ErrorLangValueDotAccess.Execute(this, dotExpression, manager);
}
