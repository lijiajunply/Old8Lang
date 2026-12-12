using System.Reflection;
using Old8Lang.Error;

namespace Old8Lang.Runtime;

/// <summary>
/// 把原生（宿主 .NET）方法抛出的异常转换成语言层可 catch 的 <see cref="Old8Exception"/>。
/// </summary>
/// <remarks>
/// 标准库模块方法通过 <see cref="MethodInvokerCache"/> 的编译委托调用，宿主异常会原样上抛，
/// 既不是语言错误也不带 ErrorCode，三个后端各自的表现还不一致。这里统一兜底：
/// 参数类异常（含原生方法内部的格式串解析失败）映射为 ARGUMENT_ERROR，
/// 其余映射为 RUNTIME_ERROR，并保留原始异常便于排查。
/// </remarks>
public static class HostExceptionBridge
{
    /// <summary>
    /// 将宿主异常转换为语言异常；已经是语言异常时原样返回。
    /// </summary>
    public static Old8Exception Translate(Exception exception, SourcePosition position)
    {
        // 反射调用会多包一层 TargetInvocationException，先剥掉。
        while (exception is TargetInvocationException { InnerException: { } inner })
        {
            exception = inner;
        }

        if (exception is Old8Exception languageError)
        {
            return languageError;
        }

        var isArgumentError = exception is ArgumentException or FormatException or InvalidCastException;
        var errorCode = isArgumentError ? ArgumentError.ErrorCode : RuntimeError.ErrorCode;
        var message = isArgumentError
            ? $"参数错误：{exception.Message}"
            : exception.Message;

        return new Old8Exception(
            errorCode,
            message,
            position,
            null,
            isArgumentError ? "请检查传入原生方法的参数数量和类型是否正确" : null,
            null,
            null,
            exception);
    }
}
