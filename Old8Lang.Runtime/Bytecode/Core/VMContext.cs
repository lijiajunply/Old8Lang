namespace Old8Lang.Bytecode.Core;

/// <summary>
/// 虚拟机上下文 - 用于在全局函数中访问当前虚拟机实例
/// </summary>
public static class VMContext
{
    /// <summary>
    /// 获取或设置当前线程的虚拟机实例
    /// </summary>
    [field: ThreadStatic]
    public static IVirtualMachine? CurrentVM
    {
        get => field;
        set => field = value;
    }
}
