using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// 异常包装类,用于在 IL 模式下存储异常对象
/// 重写ToString()方法,只返回异常消息而不包含完整的堆栈跟踪
/// </summary>
public class ExceptionWrapper
{
    /// <summary>
    /// 被包装的异常对象
    /// </summary>
    public Exception Exception { get; }

    /// <summary>
    /// 共享错误模型中的捕获对象（主体 + 传播记录）。
    /// </summary>
    public CapturedLangError Capture => field ??= LangErrorRuntime.FromException(Exception);

    /// <summary>
    /// 语言层可观察的错误文本。
    /// </summary>
    /// <remarks>
    /// 与解释器的 <c>ErrorLangValue.Message</c> 和虚拟机的错误值一致：只返回原始消息，
    /// 不包含 ANSI 格式、源码位置与调用栈（格式化文本由打印异常对象时提供）。
    /// </remarks>
    public string Message => Capture.Body.Message;

    /// <summary>
    /// 语言层可观察的错误码；非语言异常按 <c>RUNTIME_ERROR</c> 归类。
    /// </summary>
    public string ErrorCode => Capture.Body.ErrorCode;

    /// <summary>
    /// 创建异常包装对象
    /// </summary>
    /// <param name="exception">要包装的异常</param>
    public ExceptionWrapper(Exception exception)
    {
        Exception = exception;
    }

    /// <summary>
    /// 语言类型名（如 <c>ZeroDivisionError</c>），供 <c>typeof(e)</c> 判断错误种类。
    /// </summary>
    public string TypeName => Capture.Body.TypeName;

    /// <summary>
    /// 重写ToString(),只返回异常消息
    /// </summary>
    /// <returns>异常消息</returns>
    public override string ToString()
    {
        return Message;
    }

    /// <summary>
    /// 把捕获到的异常绑定成 catch 变量应持有的值。
    /// </summary>
    /// <remarks>
    /// <see cref="LangThrownException"/> 携带的是语言层 <c>throw</c> 的原始值
    /// （字符串、字典、类实例等），这里解包回原生值；
    /// 其余异常（运行期错误等）先按 <see cref="ToLanguageError"/> 归一成语言错误，
    /// 再包装成 <see cref="ExceptionWrapper"/>，让 catch 变量拿到
    /// <c>.Message</c> / <c>.ErrorCode</c> / <c>typeof(e)</c> 三件套。
    /// </remarks>
    public static object? Bind(Exception exception)
    {
        // 反射/委托调用会把语言异常再包一层 TargetInvocationException，
        // 逐层剥掉，否则 catch 变量拿到的是通用 reflection 消息。
        while (exception is System.Reflection.TargetInvocationException { InnerException: { } innerException })
        {
            exception = innerException;
        }

        if (exception is LangThrownException thrown)
        {
            return thrown.HasNativePayload
                ? thrown.NativePayload
                : InstanceMethods.Core.IlValueBridge.Unwrap(thrown.Value);
        }

        var languageError = ToLanguageError(exception);
        if (languageError is Old8Exception old8)
        {
            var captured = LangErrorRuntime.FromException(old8);
            return new ErrorLangValue(captured.Body, captured.Record, old8);
        }

        return new ExceptionWrapper(languageError);
    }

    /// <summary>
    /// 把核心操作抛出的 CLR 异常映射到语言错误，使其错误码/消息与解释器、虚拟机一致。
    /// </summary>
    /// <remarks>
    /// 只覆盖「CLR 直接抛出、但语言层已有对应错误类型」的少数场景；
    /// 不追求把每个 CLR 异常都重写成语义近似的语言错误，未命中的异常保持原样。
    /// </remarks>
    public static Exception ToLanguageError(Exception exception)
    {
        var position = IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
        return exception switch
        {
            Old8Exception => exception,
            OperationCanceledException canceled => new OperationCancelledError(position,
                string.IsNullOrWhiteSpace(canceled.Message) ? "操作已取消" : canceled.Message, canceled),
            DivideByZeroException divideByZero => ToZeroDivisionError(divideByZero, position),
            HostArgumentException argumentException
                => new ArgumentError(position, argumentException.Message),
            HostInvalidOperationException invalidOperationException
                => new InvalidOperationError(position, invalidOperationException.Message),
            _ => exception
        };
    }

    private static ZeroDivisionError ToZeroDivisionError(DivideByZeroException exception, SourcePosition position)
    {
        var error = new ZeroDivisionError(position);
        if (exception.Data[IlExecutionLocationTracker.CallStackDataKey] is List<CallStackFrame> frames &&
            frames.Count > 0)
            error.CallStack = [.. frames];
        return error;
    }
}
