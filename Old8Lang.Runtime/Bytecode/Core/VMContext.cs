namespace Old8Lang.Bytecode.Core;

/// <summary>
/// 虚拟机上下文 - 用于在全局函数中访问当前虚拟机实例
/// </summary>
public static class VMContext
{
    private static readonly AsyncLocal<IVirtualMachine?> Current = new();

    /// <summary>
    /// 获取或设置当前执行上下文的虚拟机实例（AsyncLocal 以隔离并发的异步任务）。
    /// </summary>
    public static IVirtualMachine? CurrentVM
    {
        get => Current.Value;
        set => Current.Value = value;
    }
}
