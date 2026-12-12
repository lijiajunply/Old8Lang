using Old8Lang.Error;

namespace Old8Lang.Compiler.Helpers;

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
    /// 异常消息（不含堆栈跟踪），与 <see cref="ToString"/> 一致。
    /// </summary>
    public string Message => Exception.Message;

    /// <summary>
    /// 语言错误的错误码；被包装的不是 <see cref="Old8Lang.Error.Old8Exception"/> 时返回空串。
    /// </summary>
    public string ErrorCode =>
        Exception is Old8Lang.Error.Old8Exception languageError ? languageError.ErrorCode : string.Empty;

    /// <summary>
    /// 创建异常包装对象
    /// </summary>
    /// <param name="exception">要包装的异常</param>
    public ExceptionWrapper(Exception exception)
    {
        Exception = exception;
    }

    /// <summary>
    /// 错误消息（裸文本，不含错误码/时间/请求 ID 等装饰）。
    /// 语言错误取构造时传入的原始消息，CLR 异常退回 <see cref="Exception.Message"/>。
    /// </summary>
    public string Message => Exception is Old8Exception error ? error.OriginalMessage : Exception.Message;

    /// <summary>
    /// 错误代码（如 <c>ZERO_DIVISION_ERROR</c>）；非语言异常返回空串。
    /// </summary>
    public string ErrorCode => Exception is Old8Exception error ? error.ErrorCode : string.Empty;

    /// <summary>
    /// 语言类型名（如 <c>ZeroDivisionError</c>），供 <c>typeof(e)</c> 判断错误种类。
    /// </summary>
    public string TypeName => Exception.GetType().Name;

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
            return InstanceMethods.Core.IlValueBridge.Unwrap(thrown.Value);
        }

        return new ExceptionWrapper(ToLanguageError(exception));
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
        return exception switch
        {
            Old8Exception => exception,
            DivideByZeroException => new ZeroDivisionError(new SourcePosition()),
            _ => exception
        };
    }
}
