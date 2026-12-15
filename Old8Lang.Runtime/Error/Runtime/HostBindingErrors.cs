namespace Old8Lang.Error;

/// <summary>
/// 宿主 API 的绑定校验失败（参数无效），由各执行后端在调用边界转换为带调用位置的语言错误。
/// </summary>
public sealed class HostArgumentException : ArgumentException
{
    public HostArgumentException(string message, string? paramName = null) : base(message, paramName)
    {
    }
}

/// <summary>
/// 宿主 API 的绑定校验失败（操作非法），由各执行后端在调用边界转换为带调用位置的语言错误。
/// </summary>
public sealed class HostInvalidOperationException : InvalidOperationException
{
    public HostInvalidOperationException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
