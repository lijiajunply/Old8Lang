using System.Runtime.InteropServices;
using Old8Lang.Error;

namespace Old8Lang.ExternProviders;

/// <summary>
/// 原生 extern 绑定失败的统一诊断。
/// </summary>
/// <remarks>
/// 三模式契约：原生符号在**首次调用**时才解析（解释器的导入只登记函数、IL 的 P/Invoke
/// 由 CLR 在首次调用时解析、VM 的 <c>LoadExtern</c> 只创建包装器）。因此缺符号 / 缺库
/// 都发生在调用点：缺符号统一报可捕获的 <see cref="MethodNotFoundError"/>
/// （<c>METHOD_NOT_FOUND_ERROR</c>），缺库统一报 <see cref="IOError"/>（<c>IO_ERROR</c>）。
/// 本类供解释器解析器与 IL 生成的调用包装共用，避免两端再各写一套映射。
/// </remarks>
public static class NativeExternBindingErrors
{
    /// <summary>
    /// 符号不存在：统一为 <c>METHOD_NOT_FOUND_ERROR</c>。
    /// </summary>
    public static Old8Exception MissingSymbol(string functionName)
    {
        return new MethodNotFoundError(new SourcePosition(), functionName);
    }

    /// <summary>
    /// 库加载失败：统一为 <c>IO_ERROR</c>。
    /// </summary>
    public static Old8Exception LibraryLoadFailure(string libraryName, string? detail = null)
    {
        var message = string.IsNullOrEmpty(detail)
            ? $"无法加载 DLL '{libraryName}'"
            : $"无法加载 DLL '{libraryName}': {detail}";
        return new IOError(new SourcePosition(), message);
    }

    /// <summary>
    /// 把原生绑定过程中抛出的宿主异常翻译成语言错误；其他异常原样返回，交给上层通用兜底。
    /// </summary>
    public static Exception Translate(Exception exception, string libraryName, string functionName)
    {
        return exception switch
        {
            EntryPointNotFoundException => MissingSymbol(functionName),
            DllNotFoundException or BadImageFormatException => LibraryLoadFailure(libraryName, exception.Message),
            _ => exception
        };
    }
}
