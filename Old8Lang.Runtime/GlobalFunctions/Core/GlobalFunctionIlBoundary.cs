using Old8Lang.Error;

namespace Old8Lang.GlobalFunctions.Core;

/// <summary>
/// 转译模式与虚拟机共用的全局函数宿主异常边界：非语言异常统一包成语言级错误。
/// </summary>
public static class GlobalFunctionIlBoundary
{
    /// <summary>
    /// 把宿主异常转成语言级错误：<see cref="Old8Exception"/> 原样返回，其余包成
    /// <c>INVALID_OPERATION_ERROR</c>，消息前缀与解释器/虚拟机完全一致。
    /// </summary>
    public static Exception WrapHostException(
        Exception exception,
        string functionName,
        int line,
        int column,
        string? fileName)
    {
        if (exception is Old8Exception)
            return exception;

        return new InvalidOperationError(
            new SourcePosition(line, column, fileName),
            $"调用全局函数 {functionName} 时发生错误: {exception.Message}", exception);
    }
}
